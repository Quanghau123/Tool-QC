using System.Text.Encodings.Web;
using System.Text.Json;
using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.TestValidation;

namespace AutoTest.Runner;

/// <summary>
/// Serializes machine-readable UTF-8 JSON payloads for CLI commands with mandatory secret redaction.
/// Logic: Emits one compact camelCase JSON document per command and truncates response excerpts to 500 chars.
/// Warning: Never include raw secret values or unredacted response bodies in serialized output.
/// </summary>
public static class RunnerJsonSummaryWriter
{
    private const int MaxResponseExcerptLength = 500;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static string SerializeInit(WorkspaceInitResult result)
        => JsonSerializer.Serialize(new
        {
            project = result.ProjectName,
            workspace = result.WorkspaceDirectory,
            sharedInRepo = result.SharedInRepo,
            createdFiles = result.CreatedFiles,
        }, JsonOptions);

    public static string SerializeList(ResolvedProjectWorkspace workspace, IReadOnlyList<CaseSpec> cases)
        => JsonSerializer.Serialize(new
        {
            project = workspace.ProjectName,
            workspace = workspace.ProjectDirectory,
            total = cases.Count,
            cases = cases.Select(test => new
            {
                id = test.Id,
                name = test.Name,
                tags = test.Tags ?? [],
                destructive = test.Destructive,
                group = test.SourceGroup,
                stepCount = test.Steps.Count,
                schemaVersion = test.SchemaVersion,
            }).ToArray(),
        }, JsonOptions);

    public static string SerializePreflight(ResolvedProjectWorkspace workspace, int caseCount, IReadOnlyList<ValidationIssue> issues)
        => JsonSerializer.Serialize(new
        {
            project = workspace.ProjectName,
            workspace = workspace.ProjectDirectory,
            passed = issues.Count == 0,
            caseCount,
            issueCount = issues.Count,
            issues = issues.Select(issue => new
            {
                location = issue.Location,
                message = issue.Message,
            }).ToArray(),
        }, JsonOptions);

    public static string SerializeRunSummary(
        ResolvedProjectWorkspace workspace,
        string environment,
        DateTimeOffset startedAt,
        TimeSpan duration,
        int exitCode,
        int selectedCount,
        IReadOnlyList<RunResult> results,
        string? htmlReport,
        string? junitReport,
        IEnvironmentStore env)
    {
        int passed = results.Count(result => result.Passed);
        int failed = results.Count(result => !result.Passed);
        int skipped = Math.Max(0, selectedCount - results.Count);

        var failures = results
            .Where(result => !result.Passed)
            .Select(result => new
            {
                caseId = result.Id,
                caseName = result.Name,
                error = RedactOrNull(result.Error, env),
                durationMs = Math.Round(result.Duration.TotalMilliseconds, 1),
                failedSteps = result.Steps
                    .Where(step => !step.Passed)
                    .Select(step => new
                    {
                        name = step.Name,
                        method = step.Method,
                        path = RedactOrNull(step.Path, env),
                        actualStatus = step.ActualStatus,
                        expected = RedactOrNull(step.Expected, env),
                        error = RedactOrNull(step.Error, env),
                        actualResponseExcerpt = TruncateAndRedact(step.ActualResponse, env),
                    })
                    .ToArray(),
            })
            .ToArray();

        return JsonSerializer.Serialize(new
        {
            project = workspace.ProjectName,
            environment,
            workspace = workspace.ProjectDirectory,
            startedAt,
            durationMs = Math.Round(duration.TotalMilliseconds, 1),
            exitCode,
            summary = new
            {
                selected = selectedCount,
                executed = results.Count,
                passed,
                failed,
                skipped,
            },
            reports = new
            {
                html = htmlReport,
                junit = junitReport,
            },
            failures,
        }, JsonOptions);
    }

    public static string SerializeError(int exitCode, string message, IEnvironmentStore? env = null)
        => JsonSerializer.Serialize(new
        {
            exitCode,
            error = env is null ? message : SecretRedactor.Redact(message, env),
        }, JsonOptions);

    private static string? RedactOrNull(string? text, IEnvironmentStore env)
        => string.IsNullOrEmpty(text) ? text : SecretRedactor.Redact(text, env);

    private static string? TruncateAndRedact(string? text, IEnvironmentStore env)
    {
        if (string.IsNullOrEmpty(text)) return text;
        string redacted = SecretRedactor.Redact(text, env);
        return redacted.Length <= MaxResponseExcerptLength
            ? redacted
            : redacted[..MaxResponseExcerptLength] + "...";
    }
}
