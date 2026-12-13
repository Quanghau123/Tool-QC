using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.Http;

namespace AutoTest.Runner;

/// <summary>
/// Executes deterministic zero-token boundary and injection fuzzing against local/test API endpoints.
/// Logic: Replays mutated seed requests with auth and safety guards, flagging 5xx crashes or hygiene leaks.
/// Warning: Strictly blocks production hosts and skips destructive cases unless ALLOW_DESTRUCTIVE_TESTS=true.
/// </summary>
public static class FuzzCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    internal sealed record FuzzExecutionResult(
        int ExitCode,
        string? ErrorMessage,
        string? Project,
        int TotalMutations,
        int SkippedUnresolved,
        IReadOnlyList<FuzzFinding> Findings);

    public static async Task<int> ExecuteAsync(CliOptions options)
    {
        FuzzExecutionResult result = await ExecuteCoreAsync(options);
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
                totalMutations = result.TotalMutations,
                skippedUnresolved = result.SkippedUnresolved,
                findingCount = result.Findings.Count,
                exitCode = result.ExitCode,
                findings = result.Findings,
            }, JsonOptions));
            return result.ExitCode;
        }

        Console.WriteLine($"Fuzz '{result.Project}': đã bắn {result.TotalMutations} biến thể (bỏ qua {result.SkippedUnresolved} biến thể thiếu biến runtime), phát hiện {result.Findings.Count} vấn đề.");
        foreach (FuzzFinding finding in result.Findings)
            Console.WriteLine($"- [{finding.Kind}] {finding.CaseId} ({finding.Field}={finding.Category}) -> HTTP {finding.Status?.ToString() ?? "ERR"}: {finding.Detail}");
        return result.ExitCode;
    }

    internal static async Task<FuzzExecutionResult> ExecuteCoreAsync(
        CliOptions options,
        IReadOnlyDictionary<string, string>? runtimeVariables = null)
    {
        if (!ProbeWorkspaceSession.TryLoad(options, out ProbeWorkspaceSession? session, out int errorCode, out string? errorMessage) || session is null)
            return new(errorCode, errorMessage, null, 0, 0, []);

        bool allowDestructive = session.Environment.Bool("ALLOW_DESTRUCTIVE_TESTS");
        List<CaseSpec> safeCases = session.Cases
            .Where(test => !test.Destructive || allowDestructive)
            .ToList();

        IReadOnlyList<FuzzMutation> mutations = ApiFuzzMutator.Generate(safeCases, options.MaxMutations ?? 40);
        if (mutations.Count == 0)
            return new(2, "Không có bước HTTP phù hợp để fuzz (cần có body JSON hoặc query parameter trên testcase không destructive).", session.Workspace.ProjectName, 0, 0, []);

        Dictionary<(string CaseId, string StepName), StepSpec> stepLookup = safeCases
            .SelectMany(test => test.Steps.Select(step => (Key: (test.Id, step.Name), Step: step)))
            .GroupBy(item => item.Key)
            .ToDictionary(group => group.Key, group => group.First().Step);

        using HttpClient client = session.CreateHttpClient();
        string? primaryToken = await session.ResolvePrimaryTokenAsync(client);
        List<FuzzFinding> findings = [];
        int executedCount = 0;
        int skippedUnresolved = 0;

        foreach (FuzzMutation mutation in mutations)
        {
            if (!session.TryResolveTemplate(mutation.Path, out string resolvedPath, runtimeVariables))
            {
                skippedUnresolved++;
                continue;
            }

            string? resolvedBody = null;
            if (mutation.Body is { } body)
            {
                if (!session.TryResolveTemplate(body.GetRawText(), out resolvedBody, runtimeVariables))
                {
                    skippedUnresolved++;
                    continue;
                }
            }

            executedCount++;
            using HttpRequestMessage request = new(new HttpMethod(mutation.Method), ProbeWorkspaceSession.BuildRequestTarget(resolvedPath));
            if (stepLookup.TryGetValue((mutation.CaseId, mutation.StepName), out StepSpec? seedStep)
                && !string.IsNullOrWhiteSpace(seedStep.Auth))
            {
                string? actorToken = session.ResolveActorToken(seedStep, primaryToken, runtimeVariables);
                session.ApplyAuthorizationHeader(request, actorToken);
            }

            if (resolvedBody is not null)
                request.Content = new StringContent(resolvedBody, Encoding.UTF8, "application/json");

            try
            {
                using HttpResponseMessage response = await client.SendAsync(request);
                int status = (int)response.StatusCode;
                string responseBody = await response.Content.ReadAsStringAsync();

                if (status >= 500)
                {
                    findings.Add(new("CRASH_5XX", mutation.CaseId, mutation.StepName, mutation.Field, mutation.Category, mutation.Method, resolvedPath, status, $"Server trả HTTP {status} (unhandled exception)."));
                    continue;
                }

                try
                {
                    ResponseHygieneWatchdog.Verify(responseBody, session.Environment);
                }
                catch (InvalidOperationException watchdogEx)
                {
                    findings.Add(new("HYGIENE_LEAK", mutation.CaseId, mutation.StepName, mutation.Field, mutation.Category, mutation.Method, resolvedPath, status, SecretRedactor.Redact(watchdogEx.Message, session.Environment)));
                }
            }
            catch (Exception exception)
            {
                findings.Add(new("REQUEST_ERROR", mutation.CaseId, mutation.StepName, mutation.Field, mutation.Category, mutation.Method, resolvedPath, null, SecretRedactor.Redact(exception.GetBaseException().Message, session.Environment)));
            }
        }

        int exitCode = findings.Count == 0 ? 0 : 1;
        return new(exitCode, null, session.Workspace.ProjectName, executedCount, skippedUnresolved, findings);
    }

    internal sealed record FuzzFinding(
        string Kind,
        string CaseId,
        string StepName,
        string Field,
        string Category,
        string Method,
        string Path,
        int? Status,
        string Detail);
}
