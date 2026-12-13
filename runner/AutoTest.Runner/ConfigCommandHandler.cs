using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Manages user-level global configuration (~/.toolqc/config.json) via toolqc config subcommands.
/// Logic: Supports list, get, set, and unset while masking sensitive keys on output.
/// Warning: Never print unmasked secret values in list or JSON output.
/// </summary>
public static class ConfigCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static int Execute(CliOptions options)
    {
        string action = string.IsNullOrWhiteSpace(options.SubAction) ? "list" : options.SubAction;
        try
        {
            return action switch
            {
                "list" => ListConfig(options),
                "get" => GetConfig(options),
                "set" => SetConfig(options),
                "unset" => UnsetConfig(options),
                _ => InvalidAction(options, action),
            };
        }
        catch (InvalidDataException exception)
        {
            WriteError(options.JsonOutput, 2, exception.Message);
            return 2;
        }
    }

    private static int ListConfig(CliOptions options)
    {
        UserToolQcConfigData data = UserToolQcConfig.Load();
        string configFile = UserToolQcConfig.GetConfigFilePath();
        Dictionary<string, string> maskedSettings = new(StringComparer.OrdinalIgnoreCase);
        foreach ((string key, string value) in data.Settings ?? [])
            maskedSettings[key] = SecretRedactor.IsSensitiveKey(key) ? "***" : value;

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                configFile,
                toolqcHome = data.ToolQcHome,
                defaultEnv = data.DefaultEnv,
                allowDestructiveTests = data.AllowDestructiveTests,
                defaultTimeoutSeconds = data.DefaultTimeoutSeconds,
                workspaces = data.Workspaces ?? [],
                settings = maskedSettings,
            }, JsonOptions));
            return 0;
        }

        Console.WriteLine($"File cấu hình: {configFile}");
        Console.WriteLine($"  toolqcHome            = {data.ToolQcHome ?? "(chưa đặt)"}");
        Console.WriteLine($"  defaultEnv            = {data.DefaultEnv ?? "(chưa đặt)"}");
        Console.WriteLine($"  allowDestructiveTests = {data.AllowDestructiveTests?.ToString().ToLowerInvariant() ?? "(chưa đặt)"}");
        Console.WriteLine($"  defaultTimeoutSeconds = {data.DefaultTimeoutSeconds?.ToString() ?? "(mặc định 30s)"}");
        Console.WriteLine($"  workspaces            = {data.Workspaces?.Count ?? 0} dự án đã ánh xạ");
        foreach ((string repo, string ws) in data.Workspaces ?? [])
            Console.WriteLine($"    - {repo} -> {ws}");
        if (maskedSettings.Count > 0)
        {
            Console.WriteLine("  settings:");
            foreach ((string key, string value) in maskedSettings.OrderBy(item => item.Key, StringComparer.OrdinalIgnoreCase))
                Console.WriteLine($"    - {key} = {value}");
        }
        return 0;
    }

    private static int GetConfig(CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigKey))
            throw new InvalidDataException("Thiếu tên khóa. Dùng: toolqc config get <key>");

        string? raw = UserToolQcConfig.GetValue(options.ConfigKey);
        string? display = raw is not null && SecretRedactor.IsSensitiveKey(options.ConfigKey) ? "***" : raw;
        if (options.JsonOutput)
            Console.WriteLine(JsonSerializer.Serialize(new { key = options.ConfigKey, value = display }, JsonOptions));
        else
            Console.WriteLine(display ?? "(chưa đặt)");
        return 0;
    }

    private static int SetConfig(CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigKey) || options.ConfigValue is null)
            throw new InvalidDataException("Thiếu khóa hoặc giá trị. Dùng: toolqc config set <key> <value>");

        UserToolQcConfig.SetValue(options.ConfigKey, options.ConfigValue);
        string display = SecretRedactor.IsSensitiveKey(options.ConfigKey) ? "***" : options.ConfigValue;
        if (options.JsonOutput)
            Console.WriteLine(JsonSerializer.Serialize(new { updated = true, key = options.ConfigKey, value = display, configFile = UserToolQcConfig.GetConfigFilePath() }, JsonOptions));
        else
            Console.WriteLine($"Đã lưu {options.ConfigKey} = {display} vào {UserToolQcConfig.GetConfigFilePath()}");
        return 0;
    }

    private static int UnsetConfig(CliOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.ConfigKey))
            throw new InvalidDataException("Thiếu tên khóa. Dùng: toolqc config unset <key>");

        bool removed = UserToolQcConfig.UnsetValue(options.ConfigKey);
        if (options.JsonOutput)
            Console.WriteLine(JsonSerializer.Serialize(new { removed, key = options.ConfigKey }, JsonOptions));
        else
            Console.WriteLine(removed ? $"Đã xóa khóa '{options.ConfigKey}'." : $"Không tìm thấy khóa '{options.ConfigKey}'.");
        return 0;
    }

    private static int InvalidAction(CliOptions options, string action)
    {
        WriteError(options.JsonOutput, 2, $"Thao tác config không hỗ trợ: '{action}'. Dùng: list, get, set hoặc unset.");
        return 2;
    }

    private static void WriteError(bool jsonOutput, int exitCode, string message)
    {
        if (jsonOutput)
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeError(exitCode, message));
        else
            Console.Error.WriteLine(message);
    }
}
