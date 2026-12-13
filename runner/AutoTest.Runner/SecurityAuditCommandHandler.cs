using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.Http;

namespace AutoTest.Runner;

/// <summary>
/// Probes authenticated HTTP steps for BOLA/IDOR, missing auth, invalid token acceptance, and Mass Assignment.
/// Logic: Replays seed steps with missing auth, invalid token, optional ALT_AUTH_TOKEN, and privileged JSON fields.
/// Warning: Strictly blocks production hosts and redacts all credentials from reports.
/// </summary>
public static class SecurityAuditCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    private static readonly (string Key, JsonNode Value)[] PrivilegedInjections =
    [
        ("isAdmin", JsonValue.Create(true)),
        ("role", JsonValue.Create("Admin")),
        ("isApproved", JsonValue.Create(true)),
        ("balance", JsonValue.Create(999999)),
    ];

    internal sealed record SecurityAuditExecutionResult(
        int ExitCode,
        string? ErrorMessage,
        string? Project,
        int ProbedSteps,
        int SkippedUnresolved,
        IReadOnlyList<SecurityFinding> Findings);

    public static async Task<int> ExecuteAsync(CliOptions options)
    {
        SecurityAuditExecutionResult result = await ExecuteCoreAsync(options);
        if (result.ExitCode == 2 && result.ErrorMessage is not null)
        {
            ProbeWorkspaceSession.WriteError(options.JsonOutput, 2, result.ErrorMessage);
            return 2;
        }

        if (options.JsonOutput)
        {
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                project = result.Project,
                probedSteps = result.ProbedSteps,
                skippedUnresolved = result.SkippedUnresolved,
                findingCount = result.Findings.Count,
                exitCode = result.ExitCode,
                findings = result.Findings,
            }, JsonOptions));
            return result.ExitCode;
        }

        Console.WriteLine($"Security Audit '{result.Project}': đã kiểm tra {result.ProbedSteps} lượt probe (bỏ qua {result.SkippedUnresolved} bước thiếu biến runtime), phát hiện {result.Findings.Count} nghi vấn.");
        foreach (SecurityFinding finding in result.Findings)
            Console.WriteLine($"- [{finding.Kind}] {finding.CaseId} ({finding.Method} {finding.Path}) -> HTTP {finding.Status}: {finding.Detail}");
        return result.ExitCode;
    }

    internal static async Task<SecurityAuditExecutionResult> ExecuteCoreAsync(
        CliOptions options,
        IReadOnlyDictionary<string, string>? runtimeVariables = null)
    {
        if (!ProbeWorkspaceSession.TryLoad(options, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage) || session is null)
            return new(errorCode, errorMessage, null, 0, 0, []);

        string altTokenEnvKey = string.IsNullOrWhiteSpace(options.AltTokenEnvVar) ? "ALT_AUTH_TOKEN" : options.AltTokenEnvVar;
        string? altToken = session.Environment.Get(altTokenEnvKey);
        bool allowDestructive = session.Environment.Bool("ALLOW_DESTRUCTIVE_TESTS");

        using HttpClient client = session.CreateHttpClient();
        string? primaryToken = await session.ResolvePrimaryTokenAsync(client);
        List<SecurityFinding> findings = [];
        int probedSteps = 0;
        int skippedUnresolved = 0;

        foreach (CaseSpec test in session.Cases)
        {
            foreach (StepSpec step in test.Steps)
            {
                if (step.Request is null || step.Request.Database is not null || step.Request.Redis is not null
                    || step.Request.Elasticsearch is not null || step.Request.Mqtt is not null || step.Request.HttpStub is not null)
                    continue;

                string method = step.Request.Method ?? "GET";
                if (!session.TryResolveTemplate(step.Request.Path ?? "/", out string path, runtimeVariables))
                {
                    skippedUnresolved++;
                    continue;
                }

                string? rawBody = null;
                if (step.Request.Body is { } body)
                {
                    if (!session.TryResolveTemplate(body.GetRawText(), out rawBody, runtimeVariables))
                    {
                        skippedUnresolved++;
                        continue;
                    }
                }

                if (!string.IsNullOrWhiteSpace(step.Auth))
                {
                    probedSteps++;
                    await ProbeTokenAsync(client, session, test.Id, step.Name, method, path, rawBody, token: null, "MISSING_AUTH", "Endpoint có auth nhưng chấp nhận request không có token.", findings);
                    await ProbeTokenAsync(client, session, test.Id, step.Name, method, path, rawBody, token: "invalid-toolqc-probe-token", "INVALID_TOKEN_ACCEPTED", "Endpoint chấp nhận token giả/không hợp lệ.", findings);

                    if (!string.IsNullOrWhiteSpace(altToken))
                        await ProbeTokenAsync(client, session, test.Id, step.Name, method, path, rawBody, token: altToken, "POTENTIAL_BOLA_IDOR", $"Endpoint cho phép token phụ ({altTokenEnvKey}) truy cập tài nguyên.", findings);
                }

                bool canMutate = !test.Destructive || allowDestructive;
                if (canMutate && rawBody is not null && method is "POST" or "PUT" or "PATCH")
                {
                    probedSteps++;
                    string? actorToken = session.ResolveActorToken(step, primaryToken, runtimeVariables);
                    await ProbeMassAssignmentAsync(client, session, test.Id, step.Name, method, path, rawBody, actorToken, findings);
                }
            }
        }

        int exitCode = findings.Count == 0 ? 0 : 1;
        return new(exitCode, null, session.Workspace.ProjectName, probedSteps, skippedUnresolved, findings);
    }

    private static async Task ProbeTokenAsync(
        HttpClient client,
        ProbeWorkspaceSession session,
        string caseId,
        string stepName,
        string method,
        string path,
        string? rawBody,
        string? token,
        string kind,
        string detail,
        List<SecurityFinding> findings)
    {
        using HttpRequestMessage request = new(new HttpMethod(method), ProbeWorkspaceSession.BuildRequestTarget(path));
        session.ApplyAuthorizationHeader(request, token);
        if (rawBody is not null)
            request.Content = new StringContent(rawBody, Encoding.UTF8, "application/json");

        try
        {
            using HttpResponseMessage response = await client.SendAsync(request);
            int status = (int)response.StatusCode;
            string responseText = await response.Content.ReadAsStringAsync();

            if (status is >= 200 and < 300)
                findings.Add(new(kind, caseId, stepName, method, path, status, detail));

            CheckResponseHygiene(session, caseId, stepName, method, path, status, responseText, findings);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Transport failure during probe is not a security bypass.
        }
    }

    private static async Task ProbeMassAssignmentAsync(
        HttpClient client,
        ProbeWorkspaceSession session,
        string caseId,
        string stepName,
        string method,
        string path,
        string rawBody,
        string? token,
        List<SecurityFinding> findings)
    {
        if (JsonNode.Parse(rawBody) is not JsonObject obj) return;

        List<(string Key, JsonNode ExpectedValue)> injected = [];
        foreach ((string key, JsonNode value) in PrivilegedInjections)
        {
            if (obj.ContainsKey(key)) continue;
            obj[key] = value.DeepClone();
            injected.Add((key, value));
        }
        if (injected.Count == 0) return;

        using HttpRequestMessage request = new(new HttpMethod(method), ProbeWorkspaceSession.BuildRequestTarget(path))
        {
            Content = new StringContent(obj.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        session.ApplyAuthorizationHeader(request, token);

        try
        {
            using HttpResponseMessage response = await client.SendAsync(request);
            int status = (int)response.StatusCode;
            string responseText = await response.Content.ReadAsStringAsync();

            CheckResponseHygiene(session, caseId, stepName, method, path, status, responseText, findings);
            if (status is < 200 or >= 300 || string.IsNullOrWhiteSpace(responseText)) return;

            try
            {
                using JsonDocument doc = JsonDocument.Parse(responseText);
                foreach ((string key, JsonNode expected) in injected)
                {
                    if (!ContainsInjectedProperty(doc.RootElement, key, expected)) continue;
                    findings.Add(new("POTENTIAL_MASS_ASSIGNMENT", caseId, stepName, method, path, status, $"Server trả HTTP {status} và phản hồi ghi nhận trường nhạy cảm '{key}'."));
                    break;
                }
            }
            catch (JsonException)
            {
                // Non-JSON response cannot be structurally verified for mass assignment.
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Ignore transient transport failures.
        }
    }

    private static void CheckResponseHygiene(
        ProbeWorkspaceSession session,
        string caseId,
        string stepName,
        string method,
        string path,
        int status,
        string responseText,
        List<SecurityFinding> findings)
    {
        try
        {
            ResponseHygieneWatchdog.Verify(responseText, session.Environment);
        }
        catch (InvalidOperationException watchdogEx)
        {
            findings.Add(new("HYGIENE_LEAK", caseId, stepName, method, path, status, SecretRedactor.Redact(watchdogEx.Message, session.Environment)));
        }
    }

    private static bool ContainsInjectedProperty(JsonElement element, string key, JsonNode expected)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name.Equals(key, StringComparison.OrdinalIgnoreCase) && JsonValueMatches(property.Value, expected))
                        return true;
                    if (ContainsInjectedProperty(property.Value, key, expected))
                        return true;
                }
                return false;

            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray().Take(20))
                {
                    if (ContainsInjectedProperty(item, key, expected))
                        return true;
                }
                return false;

            default:
                return false;
        }
    }

    private static bool JsonValueMatches(JsonElement actual, JsonNode expected)
    {
        return expected.GetValueKind() switch
        {
            JsonValueKind.True => actual.ValueKind == JsonValueKind.True,
            JsonValueKind.False => actual.ValueKind == JsonValueKind.False,
            JsonValueKind.String => actual.ValueKind == JsonValueKind.String
                && string.Equals(actual.GetString(), expected.GetValue<string>(), StringComparison.OrdinalIgnoreCase),
            JsonValueKind.Number => actual.ValueKind == JsonValueKind.Number
                && actual.TryGetDecimal(out decimal actualNumber)
                && actualNumber == expected.GetValue<decimal>(),
            _ => false,
        };
    }

    internal sealed record SecurityFinding(
        string Kind,
        string CaseId,
        string StepName,
        string Method,
        string Path,
        int Status,
        string Detail);
}
