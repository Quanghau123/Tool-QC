using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Safely manages workspace .env keys for zero-effort AI/CLI onboarding without exposing secret values.
/// Logic: Supports `keys` (status only), `set` (upsert key/value), and `unset` on the workspace .env file.
/// Warning: Never prints secret values to stdout/stderr; only key names and boolean set status are returned.
/// </summary>
internal static partial class EnvCommandHandler
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ValidEnvKeyRegex();

    public static int Execute(CliOptions options)
    {
        ResolvedProjectWorkspace workspace;
        try
        {
            workspace = WorkspaceProjectResolver.Resolve(new(
                ProjectDirectory: options.ProjectDirectory,
                ProjectsRoot: options.ProjectsRoot,
                ProjectName: options.ProjectName,
                CurrentDirectory: Directory.GetCurrentDirectory()));
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or InvalidDataException)
        {
            ProbeWorkspaceSession.WriteError(options.JsonOutput, 2, exception.Message);
            return 2;
        }

        string action = string.IsNullOrWhiteSpace(options.SubAction) ? "keys" : options.SubAction;
        string envPath = Path.Combine(workspace.ProjectDirectory, ".env");
        string examplePath = Path.Combine(workspace.ProjectDirectory, ".env.example");

        try
        {
            return action switch
            {
                "keys" => ExecuteKeys(options, workspace, envPath, examplePath),
                "set" => ExecuteSet(options, workspace, envPath),
                "unset" => ExecuteUnset(options, workspace, envPath),
                _ => throw new InvalidDataException($"Hành động env không hỗ trợ: '{action}'. Dùng: keys | set | unset."),
            };
        }
        catch (InvalidDataException exception)
        {
            ProbeWorkspaceSession.WriteError(options.JsonOutput, 2, exception.Message);
            return 2;
        }
    }

    internal static void UpsertEnvKey(string envPath, string key, string value)
    {
        if (!ValidEnvKeyRegex().IsMatch(key))
            throw new InvalidDataException($"Tên biến môi trường không hợp lệ: '{key}'.");

        string formattedValue = NeedsQuotes(value) ? $"\"{value.Replace("\"", "\\\"", StringComparison.Ordinal)}\"" : value;
        List<string> lines = File.Exists(envPath)
            ? File.ReadAllLines(envPath, Utf8NoBom).ToList()
            : [];

        bool updated = false;
        for (int i = 0; i < lines.Count; i++)
        {
            string trimmed = lines[i].TrimStart();
            if (trimmed.StartsWith('#') || !trimmed.Contains('=', StringComparison.Ordinal))
                continue;

            int eq = trimmed.IndexOf('=', StringComparison.Ordinal);
            string existingKey = trimmed[..eq].Trim();
            if (existingKey.Equals(key, StringComparison.Ordinal))
            {
                lines[i] = $"{key}={formattedValue}";
                updated = true;
                break;
            }
        }

        if (!updated)
            lines.Add($"{key}={formattedValue}");

        File.WriteAllLines(envPath, lines, Utf8NoBom);
    }

    private static int ExecuteKeys(CliOptions options, ResolvedProjectWorkspace workspace, string envPath, string examplePath)
    {
        Dictionary<string, bool> keyStates = new(StringComparer.Ordinal);
        ReadKeyStates(examplePath, keyStates, overwriteSetState: false);
        ReadKeyStates(envPath, keyStates, overwriteSetState: true);

        var items = keyStates
            .OrderBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => new { key = pair.Key, isSet = pair.Value })
            .ToArray();

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                project = workspace.ProjectName,
                envFileExists = File.Exists(envPath),
                keys = items,
            }, JsonOptions));
            return 0;
        }

        Console.WriteLine($"Trạng thái biến .env của '{workspace.ProjectName}' (không hiển thị giá trị bí mật):");
        foreach (var item in items)
            Console.WriteLine($"- {item.key}: {(item.isSet ? "[SET]" : "[EMPTY]")}");
        return 0;
    }

    private static int ExecuteSet(CliOptions options, ResolvedProjectWorkspace workspace, string envPath)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigKey))
            throw new InvalidDataException("Thiếu key cho `toolqc env set <KEY> <VALUE>` hoặc `toolqc env set KEY=VALUE`.");

        string key;
        string value;
        if (options.ConfigValue is null && options.ConfigKey.Contains('=', StringComparison.Ordinal))
        {
            int eq = options.ConfigKey.IndexOf('=', StringComparison.Ordinal);
            key = options.ConfigKey[..eq].Trim();
            value = options.ConfigKey[(eq + 1)..];
        }
        else if (options.ConfigValue is not null)
        {
            key = options.ConfigKey.Trim();
            value = options.ConfigValue;
        }
        else
        {
            throw new InvalidDataException("Thiếu value cho `toolqc env set <KEY> <VALUE>`.");
        }

        UpsertEnvKey(envPath, key, value);

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                project = workspace.ProjectName,
                updatedKey = key,
                isSet = !string.IsNullOrWhiteSpace(value),
            }, JsonOptions));
            return 0;
        }

        Console.WriteLine($"Đã cập nhật biến '{key}' vào .env của '{workspace.ProjectName}'.");
        return 0;
    }

    private static int ExecuteUnset(CliOptions options, ResolvedProjectWorkspace workspace, string envPath)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigKey))
            throw new InvalidDataException("Thiếu key cho `toolqc env unset <KEY>`.");

        string key = options.ConfigKey.Trim();
        if (!ValidEnvKeyRegex().IsMatch(key))
            throw new InvalidDataException($"Tên biến môi trường không hợp lệ: '{key}'.");

        bool removed = false;
        if (File.Exists(envPath))
        {
            List<string> kept = [];
            foreach (string line in File.ReadAllLines(envPath, Utf8NoBom))
            {
                string trimmed = line.TrimStart();
                if (!trimmed.StartsWith('#') && trimmed.Contains('=', StringComparison.Ordinal))
                {
                    int eq = trimmed.IndexOf('=', StringComparison.Ordinal);
                    string existingKey = trimmed[..eq].Trim();
                    if (existingKey.Equals(key, StringComparison.Ordinal))
                    {
                        removed = true;
                        continue;
                    }
                }
                kept.Add(line);
            }
            if (removed)
                File.WriteAllLines(envPath, kept, Utf8NoBom);
        }

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                project = workspace.ProjectName,
                removedKey = key,
                removed,
            }, JsonOptions));
            return 0;
        }

        Console.WriteLine(removed
            ? $"Đã xóa biến '{key}' khỏi .env của '{workspace.ProjectName}'."
            : $"Biến '{key}' không có trong .env của '{workspace.ProjectName}'.");
        return 0;
    }

    private static void ReadKeyStates(string path, Dictionary<string, bool> states, bool overwriteSetState)
    {
        if (!File.Exists(path)) return;
        foreach (string rawLine in File.ReadAllLines(path, Utf8NoBom))
        {
            string line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#') || !line.Contains('=', StringComparison.Ordinal))
                continue;

            int eq = line.IndexOf('=', StringComparison.Ordinal);
            string key = line[..eq].Trim();
            if (!ValidEnvKeyRegex().IsMatch(key)) continue;

            string rawVal = line[(eq + 1)..].Trim().Trim('"');
            bool isSet = !string.IsNullOrWhiteSpace(rawVal);
            if (overwriteSetState || !states.ContainsKey(key))
                states[key] = isSet;
        }
    }

    private static bool NeedsQuotes(string value)
        => value.Contains(' ', StringComparison.Ordinal) || value.Contains('#', StringComparison.Ordinal);
}
