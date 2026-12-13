using System.Text.Json;
using AutoTest.Abstractions;

namespace AutoTest.Http;

/// <summary>
/// Scans HTTP responses for leaked stack traces, sensitive fields (BOPLA), and unbounded list payloads.
/// Logic: Runs automatically after status/JSON assertions when HYGIENE_WATCHDOG_ENABLED is not false.
/// Warning: Never prints leaked secret values; reports only field names or leak categories.
/// </summary>
public static class ResponseHygieneWatchdog
{
    private const int DefaultMaxArrayItems = 500;

    private static readonly string[] StackTraceMarkers =
    [
        "\"stackTrace\"",
        "\"innerException\"",
        "System.NullReferenceException",
        "System.InvalidOperationException",
        "Microsoft.EntityFrameworkCore",
        "Npgsql.PostgresException",
        "   at System.",
        "   at Microsoft.",
    ];

    private static readonly string[] ForbiddenResponseKeys =
    [
        "passwordHash",
        "password_hash",
        "passwordSalt",
        "password_salt",
        "salt",
        "secretKey",
        "secret_key",
        "privateKey",
        "private_key",
        "connectionString",
        "connection_string",
        "clientSecret",
        "client_secret",
        "accessKey",
        "access_key",
    ];

    public static void Verify(string? responseText, IEnvironmentStore environment)
    {
        if (string.IsNullOrWhiteSpace(responseText)) return;
        if (!environment.Bool("HYGIENE_WATCHDOG_ENABLED", true)) return;

        foreach (string marker in StackTraceMarkers)
        {
            if (responseText.Contains(marker, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"[Watchdog] Phản hồi làm rò rỉ thông tin ngoại lệ/stack trace ({marker}).");
        }

        int maxArrayItems = Math.Max(10, environment.Int("HYGIENE_MAX_ARRAY_ITEMS", DefaultMaxArrayItems));
        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseText);
            InspectElement(doc.RootElement, "$", maxArrayItems);
        }
        catch (JsonException)
        {
            // Non-JSON responses only undergo text stack-trace checks above.
        }
    }

    private static void InspectElement(JsonElement element, string path, int maxArrayItems)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (IsForbiddenKey(property.Name) && property.Value.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                        throw new InvalidOperationException($"[Watchdog] Phản hồi làm lộ trường nhạy cảm '{path}.{property.Name}'.");

                    InspectElement(property.Value, $"{path}.{property.Name}", maxArrayItems);
                }
                break;

            case JsonValueKind.Array:
                if (element.GetArrayLength() > maxArrayItems)
                    throw new InvalidOperationException($"[Watchdog] Phản hồi trả danh sách không giới hạn tại '{path}' ({element.GetArrayLength()} > {maxArrayItems} phần tử).");

                foreach (JsonElement item in element.EnumerateArray().Take(20))
                    InspectElement(item, $"{path}[]", maxArrayItems);
                break;
        }
    }

    private static bool IsForbiddenKey(string name)
        => ForbiddenResponseKeys.Any(forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase));
}
