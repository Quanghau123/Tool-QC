using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;

namespace AutoTest.Runner;

/// <summary>
/// Orchestrates the unified E2E + Watchdog + Fuzz + Security Audit pipeline under a single command.
/// Logic: Runs preflighted E2E suite, then zero-token fuzzing and security audit, emitting one consolidated report.
/// Warning: Inherits all production and destructive safety guards from RunnerEngine and ProbeWorkspaceSession.
/// </summary>
internal static class HuntCommandHandler
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static async Task<int> ExecuteUnifiedAsync(
        CliOptions options,
        ResolvedProjectWorkspace workspace,
        EnvironmentStore env,
        int e2eExitCode,
        IReadOnlyList<RunResult> e2eResults,
        string htmlReport,
        string? junitReport,
        DateTimeOffset startedAt,
        IReadOnlyDictionary<string, string>? runtimeVariables = null)
    {
        if (e2eExitCode == 2)
            return 2;

        FuzzCommandHandler.FuzzExecutionResult fuzz = await FuzzCommandHandler.ExecuteCoreAsync(options, runtimeVariables);
        SecurityAuditCommandHandler.SecurityAuditExecutionResult security = await SecurityAuditCommandHandler.ExecuteCoreAsync(options, runtimeVariables);

        int e2eFailed = e2eResults.Count(r => !r.Passed);
        bool fuzzHasFindings = fuzz.ExitCode == 1;
        bool securityHasFindings = security.ExitCode == 1;
        int totalExitCode = (e2eFailed > 0 || fuzzHasFindings || securityHasFindings) ? 1 : 0;

        if (options.JsonOutput)
        {
            var payload = new
            {
                project = workspace.ProjectName,
                environment = env.Get("TEST_ENV") ?? "unspecified",
                startedAt,
                durationMs = Math.Round((DateTimeOffset.Now - startedAt).TotalMilliseconds),
                exitCode = totalExitCode,
                e2e = new
                {
                    total = e2eResults.Count,
                    passed = e2eResults.Count - e2eFailed,
                    failed = e2eFailed,
                    htmlReport,
                    junitReport,
                    failures = e2eResults.Where(r => !r.Passed).Select(r => new
                    {
                        r.Id,
                        r.Name,
                        error = r.Error is null ? null : SecretRedactor.Redact(r.Error, env),
                    }),
                },
                fuzz = new
                {
                    skipped = fuzz.ExitCode == 2,
                    skipReason = fuzz.ExitCode == 2 ? fuzz.ErrorMessage : null,
                    totalMutations = fuzz.TotalMutations,
                    skippedUnresolved = fuzz.SkippedUnresolved,
                    findingCount = fuzz.Findings.Count,
                    findings = fuzz.Findings,
                },
                securityAudit = new
                {
                    probedSteps = security.ProbedSteps,
                    skippedUnresolved = security.SkippedUnresolved,
                    findingCount = security.Findings.Count,
                    findings = security.Findings,
                },
            };
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOptions));
            return totalExitCode;
        }

        Console.WriteLine();
        Console.WriteLine($"=== TỔNG HỢP TOOLQC HUNT ({workspace.ProjectName}) ===");
        Console.WriteLine($"1. E2E & Watchdog : {e2eResults.Count - e2eFailed}/{e2eResults.Count} passed (failed: {e2eFailed}) -> {htmlReport}");
        if (fuzz.ExitCode == 2)
            Console.WriteLine($"2. Zero-Token Fuzz: Bỏ qua ({fuzz.ErrorMessage})");
        else
            Console.WriteLine($"2. Zero-Token Fuzz: {fuzz.TotalMutations} biến thể, {fuzz.Findings.Count} vấn đề");
        Console.WriteLine($"3. Security Audit : {security.ProbedSteps} lượt probe, {security.Findings.Count} nghi vấn");

        foreach (var finding in fuzz.Findings)
            Console.WriteLine($"   - [FUZZ:{finding.Kind}] {finding.CaseId} ({finding.Field}={finding.Category}) -> HTTP {finding.Status?.ToString() ?? "ERR"}: {finding.Detail}");
        foreach (var finding in security.Findings)
            Console.WriteLine($"   - [SEC:{finding.Kind}] {finding.CaseId} ({finding.Method} {finding.Path}) -> HTTP {finding.Status}: {finding.Detail}");

        return totalExitCode;
    }
}
