using System.Reflection;
using System.Text;
using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.Elasticsearch;
using AutoTest.Http;
using AutoTest.HttpStub;
using AutoTest.Mqtt;
using AutoTest.PostgreSql;
using AutoTest.Redis;
using AutoTest.Reporting.Html;
using AutoTest.Runner;
using AutoTest.TestValidation;

Console.InputEncoding = Encoding.UTF8;
Console.OutputEncoding = new UTF8Encoding(false);
DateTimeOffset startedAt = DateTimeOffset.Now;

CliOptions options;
try
{
    options = CliArguments.Parse(args);
}
catch (InvalidDataException exception)
{
    Console.Error.WriteLine(exception.Message);
    return 2;
}

if (options.Command == CliCommand.Help)
{
    Console.WriteLine(CliArguments.HelpText());
    return 0;
}

if (options.Command == CliCommand.Version)
{
    string version = typeof(CliArguments).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(CliArguments).Assembly.GetName().Version?.ToString()
        ?? "1.0.0";
    Console.WriteLine($"toolqc {version}");
    return 0;
}

if (options.Command == CliCommand.Init)
    return ExecuteInit(options);

if (options.Command == CliCommand.Ui)
    return await UiCommandLauncher.LaunchAsync(options);

if (options.Command == CliCommand.Stub)
    return await StubCommandHandler.ExecuteAsync(options);

if (options.Command == CliCommand.ScanMessages)
    return ScanMessagesCommandHandler.Execute(options);

if (options.Command == CliCommand.Config)
    return ConfigCommandHandler.Execute(options);

if (options.Command == CliCommand.Doctor)
    return await DoctorCommandHandler.ExecuteAsync(options);

if (options.Command == CliCommand.Fuzz)
    return await FuzzCommandHandler.ExecuteAsync(options);

if (options.Command == CliCommand.AuditSecurity)
    return await SecurityAuditCommandHandler.ExecuteAsync(options);

if (options.Command == CliCommand.Env)
    return EnvCommandHandler.Execute(options);

if (options.Command == CliCommand.Seed)
    return await SeedCommandHandler.ExecuteAsync(options);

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
    WriteCliError(options.JsonOutput, 2, exception.Message);
    return 2;
}

string artifactsRoot = string.IsNullOrWhiteSpace(options.ArtifactsDirectory)
    ? workspace.ArtifactsDirectory
    : Path.GetFullPath(options.ArtifactsDirectory);
string defaultTestcaseDir = Path.Combine(workspace.ProjectDirectory, "testcases");
string testcaseDirectory = string.IsNullOrWhiteSpace(options.TestcaseDirectory)
    ? defaultTestcaseDir
    : Path.GetFullPath(options.TestcaseDirectory);
string allowedGeneratedRoot = Path.Combine(artifactsRoot, "generated-testcases");
bool safeTestcaseDir = WorkspaceProjectResolver.IsPathWithinDirectory(testcaseDirectory, workspace.ProjectDirectory)
    || WorkspaceProjectResolver.IsPathWithinDirectory(testcaseDirectory, allowedGeneratedRoot);
if (!safeTestcaseDir)
{
    WriteCliError(options.JsonOutput, 2, "Thư mục testcase nằm ngoài phạm vi an toàn.");
    return 2;
}

EnvironmentStore env = LoadWorkspaceEnvironment(workspace, options.UrlOverride);
ProjectSpec project;
ErrorCatalogueSpec? catalogue;
List<CaseSpec> cases;
string[] tags;
string[] caseIds;
try
{
    project = SpecLoader.Project(Path.Combine(workspace.ProjectDirectory, "project.json"));
    if (!string.IsNullOrWhiteSpace(options.UrlOverride))
        env.SetOverride(project.BaseUrlVariable, options.UrlOverride);
    catalogue = project.ErrorCatalogue is null ? null : SpecLoader.ErrorCatalogue(workspace.ProjectDirectory, project);
    tags = (options.Tags ?? env.Get("TEST_TAGS") ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    caseIds = (options.CaseIds ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    cases = Directory.Exists(testcaseDirectory)
        ? SpecLoader.Cases(testcaseDirectory, project.Name)
            .Where(test => caseIds.Length == 0 || caseIds.Contains(test.Id, StringComparer.OrdinalIgnoreCase))
            .Where(test => tags.Length == 0 || test.Tags?.Intersect(tags, StringComparer.OrdinalIgnoreCase).Any() == true)
            .ToList()
        : [];
    if (caseIds.Length > 0)
    {
        Dictionary<string, int> order = caseIds
            .Select((id, index) => (id, index))
            .ToDictionary(item => item.id, item => item.index, StringComparer.OrdinalIgnoreCase);
        cases = cases.OrderBy(test => order.GetValueOrDefault(test.Id, int.MaxValue)).ToList();
    }
}
catch (Exception exception) when (exception is InvalidDataException or DirectoryNotFoundException or FileNotFoundException)
{
    WriteCliError(options.JsonOutput, 2, exception.Message, env);
    return 2;
}

if (options.Command == CliCommand.List)
    return ExecuteList(options, workspace, cases);

if (cases.Count == 0)
{
    WriteCliError(options.JsonOutput, 2, "Không tìm thấy kịch bản kiểm thử phù hợp.", env);
    return 2;
}

if (caseIds.Length > 0)
{
    string[] missing = caseIds.Except(cases.Select(test => test.Id), StringComparer.OrdinalIgnoreCase).ToArray();
    if (missing.Length > 0)
    {
        WriteCliError(options.JsonOutput, 2, $"Không tìm thấy testcase ID: {string.Join(", ", missing)}", env);
        return 2;
    }
}

// Preflight enforces complete coverage by default unless --allow-incomplete-coverage is passed;
// quick `toolqc run` skips blocking on missing coverage unless --strict is explicitly requested.
bool requireCompleteCoverage = options.Command == CliCommand.Preflight
    ? !options.AllowIncompleteCoverage
    : options.StrictMode && !options.AllowIncompleteCoverage;

IReadOnlyList<ValidationIssue> issues = await ValidatePreflightAsync(
    testcaseDirectory,
    defaultTestcaseDir,
    project,
    cases,
    tags,
    caseIds,
    requireCompleteCoverage,
    catalogue,
    env);

if (options.Command == CliCommand.Preflight)
{
    if (options.JsonOutput)
        Console.WriteLine(RunnerJsonSummaryWriter.SerializePreflight(workspace, cases.Count, issues));
    else if (issues.Count > 0)
        WritePreflightErrors(issues);
    else
        Console.WriteLine($"Preflight thành công cho {cases.Count} testcase.");

    return issues.Count == 0 ? 0 : 3;
}

if (issues.Count > 0)
{
    if (options.JsonOutput)
        Console.WriteLine(RunnerJsonSummaryWriter.SerializePreflight(workspace, cases.Count, issues));
    else
        WritePreflightErrors(issues);
    return 3;
}

try
{
    await SeedCommandHandler.ExecuteSeedIfConfiguredAsync(options, workspace, project, env);
}
catch (Exception exception)
{
    WriteCliError(options.JsonOutput, 2, exception.GetBaseException().Message, env);
    return 2;
}

var (e2eExitCode, e2eResults, htmlReport, junitReport, sharedVariables) = await ExecuteRunCoreAsync(options, workspace, artifactsRoot, project, catalogue, env, cases, tags, startedAt, suppressJsonSummary: options.Command == CliCommand.Hunt);
if (options.Command == CliCommand.Hunt)
    return await HuntCommandHandler.ExecuteUnifiedAsync(options, workspace, env, e2eExitCode, e2eResults, htmlReport, junitReport, startedAt, sharedVariables);
return e2eExitCode;

static int ExecuteInit(CliOptions options)
{
    string targetDir = string.IsNullOrWhiteSpace(options.PositionalTarget)
        ? (string.IsNullOrWhiteSpace(options.ProjectDirectory) ? Directory.GetCurrentDirectory() : options.ProjectDirectory)
        : options.PositionalTarget;
    try
    {
        WorkspaceInitResult result = WorkspaceInitializer.Initialize(targetDir, options.InitProjectName, options.Force, options.SharedInRepo);
        if (options.JsonOutput)
        {
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeInit(result));
            return 0;
        }

        string modeLabel = result.SharedInRepo ? "shared (trong repo)" : "git-clean (ngoài repo)";
        Console.WriteLine($"Đã khởi tạo workspace '{result.ProjectName}' [{modeLabel}] tại: {result.WorkspaceDirectory}");
        foreach (string file in result.CreatedFiles)
            Console.WriteLine($"  + {Path.GetRelativePath(result.WorkspaceDirectory, file)}");
        return 0;
    }
    catch (Exception exception) when (exception is InvalidOperationException or InvalidDataException)
    {
        WriteCliError(options.JsonOutput, 2, exception.Message);
        return 2;
    }
}

static int ExecuteList(CliOptions options, ResolvedProjectWorkspace workspace, List<CaseSpec> cases)
{
    if (options.JsonOutput)
    {
        Console.WriteLine(RunnerJsonSummaryWriter.SerializeList(workspace, cases));
        return 0;
    }

    Console.WriteLine($"Dự án: {workspace.ProjectName} ({cases.Count} testcase)");
    foreach (CaseSpec test in cases)
    {
        string tagList = test.Tags is { Length: > 0 } ? string.Join(",", test.Tags) : "-";
        string mode = test.Destructive ? "destructive" : "safe";
        Console.WriteLine($"- {test.Id} | {test.Name} | tags=[{tagList}] | {mode} | steps={test.Steps.Count}");
    }
    return 0;
}

static EnvironmentStore LoadWorkspaceEnvironment(ResolvedProjectWorkspace workspace, string? urlOverride = null)
{
    List<string> envFiles = [];
    if (!string.IsNullOrWhiteSpace(workspace.SharedEnvironmentDirectory))
        envFiles.Add(Path.Combine(workspace.SharedEnvironmentDirectory, ".env"));
    envFiles.Add(Path.Combine(workspace.ProjectDirectory, ".env"));
    IReadOnlyDictionary<string, string> userDefaults = UserToolQcConfig.ToEnvironmentDefaults(UserToolQcConfig.Load());
    return EnvironmentStore.Load(envFiles, userDefaults);
}

static async Task<IReadOnlyList<ValidationIssue>> ValidatePreflightAsync(
    string testcaseDirectory,
    string defaultTestcaseDir,
    ProjectSpec project,
    List<CaseSpec> cases,
    string[] tags,
    string[] caseIds,
    bool requireCompleteCoverage,
    ErrorCatalogueSpec? catalogue,
    EnvironmentStore env)
{
    // Use a no-network placeholder for BaseUrlVariable during preflight so freshly initialized workspaces validate before .env setup.
    IEnvironmentStore validationEnv = new PreflightEnvironmentStore(env, project.BaseUrlVariable);
    await using StepExecutorRegistry validationRegistry = new(new ITestStepExecutor[]
    {
        new HttpStepExecutor(project, validationEnv),
        new PostgreSqlStepExecutor(),
        new ElasticsearchStepExecutor(),
        new MqttStepExecutor(validationEnv),
        new HttpStubStepExecutor(validationEnv),
        new RedisStepExecutor(),
    });
    bool usesDefaultTestcaseDir = testcaseDirectory.Equals(Path.GetFullPath(defaultTestcaseDir), StringComparison.OrdinalIgnoreCase);
    return TestcaseValidator.Validate(
        testcaseDirectory,
        project,
        cases,
        validationRegistry.All,
        validateTemporaryFiles: usesDefaultTestcaseDir && tags.Length == 0 && caseIds.Length == 0,
        requireCompleteCoverage: requireCompleteCoverage,
        catalogue: catalogue);
}

static async Task<(int ExitCode, IReadOnlyList<RunResult> Results, string HtmlReport, string? JUnitReport, IReadOnlyDictionary<string, string>? SharedVariables)> ExecuteRunCoreAsync(
    CliOptions options,
    ResolvedProjectWorkspace workspace,
    string artifactsRoot,
    ProjectSpec project,
    ErrorCatalogueSpec? catalogue,
    EnvironmentStore env,
    List<CaseSpec> cases,
    string[] tags,
    DateTimeOffset startedAt,
    bool suppressJsonSummary)
{
    Action<string> engineLog = options.JsonOutput ? _ => { } : Console.WriteLine;
    RunResult?[] resultSlots = new RunResult?[cases.Count];
    Dictionary<string, string>? sharedVariables = null;
    try
    {
        if (options.SequentialChain)
        {
            using RunnerEngine engine = new(project, env, catalogue, engineLog);
            sharedVariables = new(StringComparer.OrdinalIgnoreCase);
            if (!options.JsonOutput)
                Console.WriteLine($"Chạy chuỗi tuần tự {cases.Count} testcase; dữ liệu save được truyền sang testcase kế tiếp.");

            for (int index = 0; index < cases.Count; index++)
            {
                if (!options.JsonOutput)
                    Console.WriteLine($"[THỨ TỰ {index + 1}/{cases.Count}] {cases[index].Id}");
                RunResult result = await engine.RunAsync(cases[index], sharedVariables);
                resultSlots[index] = result;
                if (!options.JsonOutput)
                    WriteCaseStatus(result);
                if (!result.Passed) break;
            }
        }
        else
        {
            if (!options.JsonOutput && cases.Count > 1)
                Console.WriteLine("Các testcase đang chạy độc lập; dữ liệu save và token không được truyền giữa các testcase. Dùng --sequential-chain nếu cần nối API.");
            int maxParallelCases = Math.Max(1, env.Int("MAX_PARALLEL_CASES", 1));
            await Parallel.ForEachAsync(
                Enumerable.Range(0, cases.Count),
                new ParallelOptions { MaxDegreeOfParallelism = maxParallelCases },
                async (index, cancellationToken) =>
                {
                    using RunnerEngine engine = new(project, env, catalogue, engineLog);
                    RunResult result = await engine.RunAsync(cases[index], cancellationToken);
                    resultSlots[index] = result;
                    if (!options.JsonOutput)
                        WriteCaseStatus(result);
                });
        }
    }
    catch (Exception exception) when (exception is InvalidOperationException or UriFormatException)
    {
        WriteCliError(options.JsonOutput, 2, exception.Message, env);
        return (2, [], string.Empty, null, null);
    }

    List<RunResult> results = resultSlots.Where(result => result is not null).Cast<RunResult>().ToList();
    int failed = results.Count(result => !result.Passed);
    int exitCode = failed == 0 ? 0 : 1;

    string reportBaseDirectory = ResolveReportBaseDirectory(options, workspace, artifactsRoot, env);
    string[] sourceGroups = cases.Select(test => test.SourceGroup).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    string reportGroup = sourceGroups.Length == 1 ? sourceGroups[0] : "_combined";
    string reportDirectory = Path.Combine(reportBaseDirectory, project.Name, reportGroup);
    string environmentName = env.Get("TEST_ENV") ?? "unspecified";

    IReportWriter reportWriter = new HtmlReportModule();
    string htmlReport = reportWriter.Write(reportDirectory, project, environmentName, results, startedAt, tags);
    string? junitReport = env.Bool("JUNIT_REPORT_ENABLED", true)
        ? JUnitReportWriter.Write(reportDirectory, project, results, startedAt)
        : null;

    if (options.JsonOutput)
    {
        if (!suppressJsonSummary)
        {
            Console.WriteLine(RunnerJsonSummaryWriter.SerializeRunSummary(
                workspace,
                environmentName,
                startedAt,
                DateTimeOffset.Now - startedAt,
                exitCode,
                cases.Count,
                results,
                htmlReport,
                junitReport,
                env));
        }
        return (exitCode, results, htmlReport, junitReport, sharedVariables);
    }

    if (junitReport is not null) Console.WriteLine($"Báo cáo JUnit: {junitReport}");
    Console.WriteLine($"Tổng số đã chạy: {results.Count}/{cases.Count}, Thành công: {results.Count - failed}, Thất bại: {failed}");
    Console.WriteLine($"Báo cáo HTML: {htmlReport}");
    return (exitCode, results, htmlReport, junitReport, sharedVariables);
}

static string ResolveReportBaseDirectory(
    CliOptions options,
    ResolvedProjectWorkspace workspace,
    string artifactsRoot,
    EnvironmentStore env)
{
    if (!string.IsNullOrWhiteSpace(options.ArtifactsDirectory))
        return Path.Combine(artifactsRoot, "test-runs");

    string? configured = env.Get("TEST_RESULTS_DIR");
    if (string.IsNullOrWhiteSpace(configured))
        return Path.Combine(artifactsRoot, "test-runs");

    if (Path.IsPathRooted(configured))
        return configured;

    string relativeBase = workspace.Mode == WorkspaceMode.ProjectLocal
        ? workspace.ProjectDirectory
        : (workspace.SharedEnvironmentDirectory ?? workspace.ProjectDirectory);
    return Path.GetFullPath(Path.Combine(relativeBase, configured));
}

static void WriteCaseStatus(RunResult result)
{
    Console.WriteLine($"[{(result.Passed ? "THÀNH CÔNG" : "THẤT BẠI")}] {result.Id} - {result.Name} ({result.Duration.TotalMilliseconds:F0}ms)");
    if (!result.Passed) Console.Error.WriteLine($"  {result.Error}");
}

static void WritePreflightErrors(IReadOnlyList<ValidationIssue> issues)
{
    Console.Error.WriteLine($"Preflight phát hiện {issues.Count} lỗi testcase:");
    foreach (ValidationIssue issue in issues)
        Console.Error.WriteLine($"- {issue.Location}: {issue.Message}");
}

static void WriteCliError(bool jsonOutput, int exitCode, string message, IEnvironmentStore? env = null)
{
    if (jsonOutput)
        Console.WriteLine(RunnerJsonSummaryWriter.SerializeError(exitCode, message, env));
    else
        Console.Error.WriteLine(env is null ? message : SecretRedactor.Redact(message, env));
}

/// <summary>
/// Wraps an environment store during no-network preflight so missing base URLs do not block static validation.
/// Logic: Returns http://localhost only for the project's base URL variable when absent; delegates all other keys.
/// Warning: Must only be used during static preflight validation, never during live test execution.
/// </summary>
file sealed class PreflightEnvironmentStore(IEnvironmentStore inner, string baseUrlVariable) : IEnvironmentStore
{
    public string? Get(string key) => inner.Get(key);

    public string Require(string key)
    {
        if (inner.Get(key) is { Length: > 0 } value) return value;
        if (key.Equals(baseUrlVariable, StringComparison.OrdinalIgnoreCase)) return "http://localhost";
        return inner.Require(key);
    }

    public bool Bool(string key, bool fallback = false) => inner.Bool(key, fallback);
    public int Int(string key, int fallback = 0) => inner.Int(key, fallback);
}
