using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AutoTest.Core;

public sealed record UserToolQcConfigData(
    string? ToolQcHome = null,
    string? DefaultEnv = null,
    bool? AllowDestructiveTests = null,
    int? DefaultTimeoutSeconds = null,
    Dictionary<string, string>? Workspaces = null,
    Dictionary<string, string>? Settings = null);

/// <summary>
/// Manages user-level global configuration and repo-to-workspace mappings under ~/.toolqc/config.json.
/// Logic: Keeps personal preferences and external workspace mappings outside target Git repositories.
/// Warning: Never store raw production secrets in config.json; mask sensitive keys before display.
/// </summary>
public static class UserToolQcConfig
{
    public const string ConfigDirectoryEnvVar = "TOOLQC_USER_CONFIG_DIR";
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static string GetConfigDirectory()
    {
        string? overrideDir = Environment.GetEnvironmentVariable(ConfigDirectoryEnvVar);
        if (!string.IsNullOrWhiteSpace(overrideDir))
            return Path.GetFullPath(overrideDir);

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(string.IsNullOrWhiteSpace(userProfile) ? AppContext.BaseDirectory : userProfile, ".toolqc");
    }

    public static string GetConfigFilePath() => Path.Combine(GetConfigDirectory(), "config.json");

    public static string GetWorkspacesRoot() => Path.Combine(GetConfigDirectory(), "workspaces");

    public static UserToolQcConfigData Load()
    {
        string path = GetConfigFilePath();
        if (!File.Exists(path))
            return new();

        try
        {
            return JsonSerializer.Deserialize<UserToolQcConfigData>(File.ReadAllText(path), JsonOptions) ?? new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public static void Save(UserToolQcConfigData data)
    {
        string dir = GetConfigDirectory();
        Directory.CreateDirectory(dir);
        UserToolQcConfigData normalized = data with
        {
            Workspaces = data.Workspaces ?? new(StringComparer.OrdinalIgnoreCase),
            Settings = data.Settings ?? new(StringComparer.OrdinalIgnoreCase),
        };
        File.WriteAllText(GetConfigFilePath(), JsonSerializer.Serialize(normalized, JsonOptions), Utf8NoBom);
    }

    public static void RegisterWorkspace(string repoOrTargetDirectory, string workspaceDirectory)
    {
        UserToolQcConfigData current = Load();
        Dictionary<string, string> workspaces = new(current.Workspaces ?? new(), StringComparer.OrdinalIgnoreCase)
        {
            [NormalizePathKey(repoOrTargetDirectory)] = Path.GetFullPath(workspaceDirectory),
        };
        Save(current with { Workspaces = workspaces });
    }

    public static string? TryResolveMappedWorkspace(string startDirectory)
    {
        if (string.IsNullOrWhiteSpace(startDirectory) || !Directory.Exists(startDirectory))
            return null;

        UserToolQcConfigData config = Load();
        if (config.Workspaces is not { Count: > 0 })
            return null;

        Dictionary<string, string> map = new(config.Workspaces, StringComparer.OrdinalIgnoreCase);
        DirectoryInfo? cursor = new(Path.GetFullPath(startDirectory));
        while (cursor is not null)
        {
            string key = NormalizePathKey(cursor.FullName);
            if (map.TryGetValue(key, out string? mappedDir)
                && !string.IsNullOrWhiteSpace(mappedDir)
                && File.Exists(Path.Combine(mappedDir, "project.json")))
                return Path.GetFullPath(mappedDir);

            // INVARIANT: Stop at .git boundary so an outer repo mapping never hijacks a child repo.
            if (Directory.Exists(Path.Combine(cursor.FullName, ".git")) || File.Exists(Path.Combine(cursor.FullName, ".git")))
                return null;

            cursor = cursor.Parent;
        }

        return null;
    }

    public static Dictionary<string, string> ToEnvironmentDefaults(UserToolQcConfigData config)
    {
        Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(config.DefaultEnv))
            values["TEST_ENV"] = config.DefaultEnv;
        if (config.AllowDestructiveTests is { } destructive)
            values["ALLOW_DESTRUCTIVE_TESTS"] = destructive ? "true" : "false";
        if (config.DefaultTimeoutSeconds is > 0)
            values["API_TIMEOUT_SECONDS"] = config.DefaultTimeoutSeconds.Value.ToString();
        if (config.Settings is not null)
        {
            foreach ((string key, string value) in config.Settings)
                if (!string.IsNullOrWhiteSpace(key) && value is not null)
                    values[key] = value;
        }
        return values;
    }

    public static string? GetValue(string key)
    {
        UserToolQcConfigData config = Load();
        return key.ToLowerInvariant() switch
        {
            "toolqc_home" or "toolqchome" => config.ToolQcHome,
            "default_env" or "defaultenv" or "test_env" => config.DefaultEnv,
            "allow_destructive_tests" or "allowdestructivetests" => config.AllowDestructiveTests?.ToString().ToLowerInvariant(),
            "default_timeout_seconds" or "defaulttimeoutseconds" or "api_timeout_seconds" => config.DefaultTimeoutSeconds?.ToString(),
            _ => config.Settings?.GetValueOrDefault(key),
        };
    }

    public static void SetValue(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new InvalidDataException("Tên khóa cấu hình không được để trống.");

        UserToolQcConfigData current = Load();
        UserToolQcConfigData updated = key.ToLowerInvariant() switch
        {
            "toolqc_home" or "toolqchome" => current with { ToolQcHome = Path.GetFullPath(value) },
            "default_env" or "defaultenv" or "test_env" => current with { DefaultEnv = value.Trim() },
            "allow_destructive_tests" or "allowdestructivetests" => bool.TryParse(value, out bool flag)
                ? current with { AllowDestructiveTests = flag }
                : throw new InvalidDataException("Giá trị phải là 'true' hoặc 'false'."),
            "default_timeout_seconds" or "defaulttimeoutseconds" or "api_timeout_seconds" => int.TryParse(value, out int seconds) && seconds > 0
                ? current with { DefaultTimeoutSeconds = seconds }
                : throw new InvalidDataException("Timeout phải là số nguyên dương (giây)."),
            _ => SetCustomSetting(current, key.Trim(), value),
        };
        Save(updated);
    }

    public static bool UnsetValue(string key)
    {
        UserToolQcConfigData current = Load();
        switch (key.ToLowerInvariant())
        {
            case "toolqc_home" or "toolqchome":
                Save(current with { ToolQcHome = null });
                return true;
            case "default_env" or "defaultenv" or "test_env":
                Save(current with { DefaultEnv = null });
                return true;
            case "allow_destructive_tests" or "allowdestructivetests":
                Save(current with { AllowDestructiveTests = null });
                return true;
            case "default_timeout_seconds" or "defaulttimeoutseconds" or "api_timeout_seconds":
                Save(current with { DefaultTimeoutSeconds = null });
                return true;
            default:
                if (current.Settings is null || !current.Settings.ContainsKey(key))
                    return false;
                Dictionary<string, string> next = new(current.Settings, StringComparer.OrdinalIgnoreCase);
                next.Remove(key);
                Save(current with { Settings = next });
                return true;
        }
    }

    private static UserToolQcConfigData SetCustomSetting(UserToolQcConfigData current, string key, string value)
    {
        Dictionary<string, string> settings = new(current.Settings ?? new(), StringComparer.OrdinalIgnoreCase)
        {
            [key] = value,
        };
        return current with { Settings = settings };
    }

    private static string NormalizePathKey(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
}
