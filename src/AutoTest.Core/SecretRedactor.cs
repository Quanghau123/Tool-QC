using System.Collections;

namespace AutoTest.Core;

/// <summary>
/// Redacts secret values from error messages, logs, and JSON summaries using active environment stores.
/// Logic: Masks fixed known credential keys plus any sensitive-named loaded or process env value.
/// Warning: Never log raw environment values; keep dynamic redaction threshold >= 4 chars to avoid corrupting digits.
/// </summary>
public static class SecretRedactor
{
    private static readonly string[] KnownSecretKeys =
    [
        "AUTH_TOKEN",
        "AUTH_PASSWORD",
        "DB_CONNECTION_STRING",
        "OFFLINE_DB_CONNECTION_STRING",
        "ONLINE_DB_CONNECTION_STRING",
        "OFFLINE_CMS_AUTH_PASSWORD",
        "ONLINE_CMS_AUTH_PASSWORD",
        "TEST_DEVICE_PASSWORD",
        "REDIS_CONNECTION_STRING",
        "MQTT_PASSWORD",
        "MQTT_AUTH_DB_PASSWORD",
    ];

    private static readonly string[] SensitiveKeyMarkers =
    [
        "PASSWORD",
        "TOKEN",
        "SECRET",
        "CONNECTION_STRING",
        "ACCESS_KEY",
        "PRIVATE_KEY",
        "API_KEY",
        "CREDENTIAL",
    ];

    public static bool IsSensitiveKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        foreach (string marker in SensitiveKeyMarkers)
            if (key.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    public static string Redact(string value, IEnvironmentStore env)
    {
        if (string.IsNullOrEmpty(value)) return value;

        HashSet<string> secrets = new(StringComparer.Ordinal);
        foreach (string key in KnownSecretKeys)
            if (env.Get(key) is { Length: > 0 } secret)
                secrets.Add(secret);

        if (env is EnvironmentStore store)
        {
            foreach ((string key, string loadedValue) in store.LoadedEntries)
                if (IsSensitiveKey(key) && loadedValue.Length >= 4)
                    secrets.Add(loadedValue);
        }

        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is not string envKey || entry.Value is not string envValue) continue;
            if (IsSensitiveKey(envKey) && envValue.Length >= 4)
                secrets.Add(envValue);
        }

        // Mask longest secrets first so overlapping substrings cannot leave fragments behind.
        string sanitized = value;
        foreach (string secret in secrets.OrderByDescending(item => item.Length))
            sanitized = sanitized.Replace(secret, "***", StringComparison.Ordinal);
        return sanitized;
    }
}
