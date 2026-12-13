using AutoTest.Abstractions;
using AutoTest.Core;
using AutoTest.Http;
using AutoTest.Mqtt;
using AutoTest.PostgreSql;
using AutoTest.HttpStub;
using AutoTest.TestValidation;
using System.Text.Json;
using AutoTest.Integration.Abstractions;
using AutoTest.Integration.Artifacts;
using AutoTest.Integration.Http;
using AutoTest.LoadTesting;
using AutoTest.Redis;
using AutoTest.FrameworkTests.WorkbookTests;
using AutoTest.Web;
using AutoTest.UnitX;
using AutoTest.MessageScanner;
using System.Diagnostics;

Environment.SetEnvironmentVariable("FRAMEWORK_TEST_URL", "http://localhost");
var stderrFixture = new ProcessStartInfo("cmd.exe")
{
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    UseShellExecute = false,
    CreateNoWindow = true,
};
stderrFixture.ArgumentList.Add("/c");
stderrFixture.ArgumentList.Add("for /L %i in (1,1,20000) do @echo stderr-line 1>&2 & @echo stdout-line");
using (CancellationTokenSource stderrTimeout = new(TimeSpan.FromSeconds(5)))
{
    ProcessExecutionResult stderrResult = await ProcessExecutor.RunAsync(stderrFixture, stderrTimeout.Token);
    Equal("0", stderrResult.ExitCode.ToString(), "process executor completes stderr-heavy child");
    Equal("true", stderrResult.StandardOutput.Contains("stdout-line", StringComparison.Ordinal).ToString().ToLowerInvariant(), "process executor captures stdout");
    Equal("true", stderrResult.StandardError.Contains("stderr-line", StringComparison.Ordinal).ToString().ToLowerInvariant(), "process executor captures stderr");
}
string repositoryRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
string templateProjectDirectory = Path.Combine(repositoryRoot, "projects", "project-template");
ProjectSpec templateProject = SpecLoader.Project(Path.Combine(templateProjectDirectory, "project.json"));
ErrorCatalogueSpec templateCatalogue = SpecLoader.ErrorCatalogue(templateProjectDirectory, templateProject);
Equal("0", templateCatalogue.Entries.Count.ToString(), "project template loads empty error catalogue");
string messageAuditDirectory = Path.Combine(Path.GetTempPath(), $"autotest-message-audit-{Guid.NewGuid():N}");
Directory.CreateDirectory(Path.Combine(messageAuditDirectory, "node_modules"));
File.WriteAllText(Path.Combine(messageAuditDirectory, "messages.vi.json"), """{"Mes.Ui.Loading":"Đang tải"}""");
File.WriteAllText(Path.Combine(messageAuditDirectory, "view.js"), """const display = "Lỗi hiển thị"; const code = "TQC-UI-001";""");
File.WriteAllText(Path.Combine(messageAuditDirectory, "node_modules", "ignored.js"), """const hidden = ""Lỗi bị loại trừ"";""");
var messageAuditCatalogue = new ErrorCatalogueSpec(1, "TQC", [
    new ErrorCatalogueEntrySpec("TQC-UI-002", 400, new("Lỗi catalogue.", "Catalogue error."))
]);
MessageScanResult messageAudit = new SourceMessageScanner().Scan(messageAuditDirectory, messageAuditCatalogue);
Equal("true", messageAudit.AuditFindings.Any(finding => finding.Kind == "missing-en" && finding.Location == "messages.vi.json").ToString().ToLowerInvariant(), "scanner reports missing English translation");
Equal("true", messageAudit.AuditFindings.Any(finding => finding.Kind == "unregistered-error-code" && finding.Location == "view.js").ToString().ToLowerInvariant(), "scanner reports unregistered error code");
Equal("true", messageAudit.AuditFindings.Any(finding => finding.Kind == "hard-coded-message" && finding.Location == "view.js").ToString().ToLowerInvariant(), "scanner reports hard-coded UI message");
Equal("false", messageAudit.AuditFindings.Any(finding => finding.Location.StartsWith("node_modules/", StringComparison.Ordinal)).ToString().ToLowerInvariant(), "scanner excludes dependency files from audit");
string messageAuditWorkbook = Path.Combine(messageAuditDirectory, "audit.xlsx");
new MessageWorkbookWriter().Write(messageAuditWorkbook, messageAudit);
using (var messageAuditArchive = System.IO.Compression.ZipFile.OpenRead(messageAuditWorkbook))
{
    string workbook = new StreamReader(messageAuditArchive.GetEntry("xl/workbook.xml")!.Open()).ReadToEnd();
    Equal("true", workbook.Contains("name=\"Messages\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "scanner workbook preserves Messages sheet");
    Equal("true", workbook.Contains("name=\"Audit\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "scanner workbook exports Audit sheet");
}
Directory.Delete(messageAuditDirectory, true);

string csharpScanDirectory = Path.Combine(Path.GetTempPath(), $"autotest-cs-scan-{Guid.NewGuid():N}");
Directory.CreateDirectory(csharpScanDirectory);
File.WriteAllText(Path.Combine(csharpScanDirectory, "BaseVerifier.cs"), """
public class DefaultJwtUserVerifier<T>
{
    public void Verify()
    {
        throw new System.Exception(Messages<T>.Blocked());
    }
}
public class UserJwtVerifier : DefaultJwtUserVerifier<User> { }
""");
File.WriteAllText(Path.Combine(csharpScanDirectory, "PasswordService.cs"), """
public class PasswordService
{
    public void ChangePassword<T>()
    {
        Messages<T>.Action("IsWrong.OldPassword");
    }
    public void SendRecovery<T, TSender>(string contactProperty)
    {
        Messages<T>.Action($"PleaseCheck{contactProperty}");
    }
}
public class UserController
{
    public void Run(PasswordService s)
    {
        s.ChangePassword<User>();
        s.SendRecovery<User, object>(nameof(User.Email));
    }
}
""");
File.WriteAllText(Path.Combine(csharpScanDirectory, "DeadCodeValidator.cs"), """
// Mes.X.Y
public class CollectionMediaUploadRequestValidator<T>
{
    public void Check() { Messages<T>.OverLength("File"); }
}
""");
File.WriteAllText(Path.Combine(csharpScanDirectory, "AdvertiserController.cs"), """
[MessageDisplay("Advertiser")]
public class Advertiser { }
public class AdvertiserController
{
    public void Get() { Messages<Advertiser>.Detail(); Messages<Advertiser>.List(); }
}
""");
File.WriteAllText(Path.Combine(csharpScanDirectory, "UserProfileRequest.cs"), """
[MessageDisplay("User")]
public class UpdateProfileRequest
{
    public string PhoneNumber { get; set; }
}
public class UpdateProfileValidator
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.PhoneNumber).NotEmpty().WithMessage(MessagesType.Required);
    }
}
""");

MessageScanResult csScanResult = new SourceMessageScanner().Scan(csharpScanDirectory);
var csKeys = csScanResult.Messages.Select(m => m.Key).ToHashSet();
Equal("true", csKeys.Contains("Mes.Advertiser.ViewDetail.Successfully").ToString().ToLowerInvariant(), "scanner maps Detail() to ViewDetail.Successfully");
Equal("true", csKeys.Contains("Mes.Advertiser.ViewList.Successfully").ToString().ToLowerInvariant(), "scanner maps List() to ViewList.Successfully");
Equal("true", csKeys.Contains("Mes.User.Blocked").ToString().ToLowerInvariant(), "scanner resolves generic DefaultJwtUserVerifier<T> to Mes.User.Blocked");
Equal("true", csKeys.Contains("Mes.User.IsWrong.OldPassword").ToString().ToLowerInvariant(), "scanner preserves compound action name Mes.User.IsWrong.OldPassword");
Equal("true", csKeys.Contains("Mes.User.PleaseCheckEmail").ToString().ToLowerInvariant(), "scanner resolves interpolated string to Mes.User.PleaseCheckEmail");
Equal("true", csKeys.Contains("Mes.User.Required.PhoneNumber").ToString().ToLowerInvariant(), "scanner resolves FluentValidation WithMessage to Mes.User.Required.PhoneNumber");
Equal("false", csKeys.Any(k => k.StartsWith("Mes.T.")).ToString().ToLowerInvariant(), "scanner excludes unbound generic Mes.T.*");
Equal("false", csKeys.Contains("Mes.X.Y").ToString().ToLowerInvariant(), "scanner ignores comment Mes.X.Y");
Directory.Delete(csharpScanDirectory, true);
Type uiSupportType = System.Reflection.Assembly.Load("AutoTest.Web").GetType("UiSupport")!;
var diagnose = uiSupportType.GetMethod("Diagnose", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!;
object environmentDiagnosis = diagnose.Invoke(null, [new[] { "connection refused" }])!;
Equal("TQC-ENV-003", environmentDiagnosis.GetType().GetProperty("Code")!.GetValue(environmentDiagnosis)!.ToString()!, "diagnostic resolves known TQC code");
Equal("The target service refused the connection.", environmentDiagnosis.GetType().GetProperty("Message")!.GetValue(environmentDiagnosis)!.ToString()!, "diagnostic resolves TQC catalogue text");
object legacyDiagnosis = diagnose.Invoke(null, [new[] { "unknown failure" }])!;
Equal("TQC-RUN-999", legacyDiagnosis.GetType().GetProperty("Code")!.GetValue(legacyDiagnosis)!.ToString()!, "diagnostic retains legacy fallback code");
WorkbookRegistryTests.Run();
AutoTest.FrameworkTests.WorkspaceTests.Run();
await AutoTest.FrameworkTests.CliCommandTests.RunAsync(repositoryRoot);
AutoTest.FrameworkTests.WebWorkspaceTests.Run(repositoryRoot);
var unitXResult = DecisionTableExecutor.Execute(new DecisionTable(
    "Làm tròn phí",
    [
        new DecisionRule("tax", "multiply", ["amount", "rate"]),
        new DecisionRule("rounded", "round", ["tax", "digits"]),
        new DecisionRule("result", "ifGreaterThan", ["rounded", "threshold", "high", "low"])
    ],
    [new DecisionRow("Phí chuẩn", new Dictionary<string, decimal> { ["amount"] = 12.345m, ["rate"] = 1m, ["digits"] = 2m, ["threshold"] = 12m, ["high"] = 99m, ["low"] = 0m }, 99m)]));
Equal("1", unitXResult.PassedCount.ToString(), "UnitX evaluates arithmetic comparison and conditional");
Throws<InvalidDataException>(() => DecisionTableExecutor.Execute(new DecisionTable("Không hợp lệ", [new DecisionRule("result", "shell", ["amount"])], [new DecisionRow("Row", new Dictionary<string, decimal> { ["amount"] = 1m }, 1m)])), "UnitX rejects unknown operator");
Throws<InvalidDataException>(() => DecisionTableExecutor.Execute(new DecisionTable("Vượt giới hạn", Enumerable.Range(0, 65).Select(index => new DecisionRule($"r{index}", "add", ["amount", "amount"])).ToArray(), [new DecisionRow("Row", new Dictionary<string, decimal> { ["amount"] = 1m }, 1m)])), "UnitX rejects rule budget");

var environment = EnvironmentStore.Load(Path.GetTempFileName());
var variables = new Dictionary<string, string> { ["id"] = "42" };
Equal("items/42", Templates.Resolve("items/${id}", variables, environment), "template variable");
using JsonDocument integerDocument = JsonDocument.Parse("12");
using JsonDocument decimalDocument = JsonDocument.Parse("12.0");
Equal("true", JsonAssertionValues.Equal(decimalDocument.RootElement, integerDocument.RootElement, "12").ToString().ToLowerInvariant(), "numeric assertion ignores JSON number scale");

string commonEnvironmentPath = Path.GetTempFileName();
string projectEnvironmentPath = Path.GetTempFileName();
File.WriteAllText(commonEnvironmentPath, "SHARED_VALUE=common\nOVERRIDE_VALUE=common\n");
File.WriteAllText(projectEnvironmentPath, "PROJECT_VALUE=project\nOVERRIDE_VALUE=project\n");
var layeredEnvironment = EnvironmentStore.Load([commonEnvironmentPath, projectEnvironmentPath]);
Equal("common", layeredEnvironment.Get("SHARED_VALUE")!, "common environment value");
Equal("project", layeredEnvironment.Get("PROJECT_VALUE")!, "project environment value");
Equal("project", layeredEnvironment.Get("OVERRIDE_VALUE")!, "project environment overrides common value");
File.Delete(commonEnvironmentPath);
File.Delete(projectEnvironmentPath);

string catalogueProjectDirectory = Path.Combine(Path.GetTempPath(), $"autotest-catalogue-{Guid.NewGuid():N}");
Directory.CreateDirectory(catalogueProjectDirectory);
string catalogueProjectPath = Path.Combine(catalogueProjectDirectory, "project.json");
string cataloguePath = Path.Combine(catalogueProjectDirectory, "error-catalogue.json");
File.WriteAllText(catalogueProjectPath, """{"name":"catalogue-fixture","baseUrlVariable":"FRAMEWORK_TEST_URL","uiBaseUrlVariable":"FRAMEWORK_TEST_UI_URL","errorCatalogue":{"path":"error-catalogue.json"}}""");
File.WriteAllText(cataloguePath, """
{
  "schemaVersion": 1,
  "prefix": "TQC",
  "entries": [{
    "code": "TQC-UI-001",
    "httpStatus": 503,
    "messages": { "vi": "Không thể kết nối.", "en": "Cannot connect." }
  }]
}
""");
ProjectSpec catalogueProject = SpecLoader.Project(catalogueProjectPath);
Equal("FRAMEWORK_TEST_UI_URL", catalogueProject.UiBaseUrlVariable!, "project retains optional UI URL variable");
File.WriteAllText(catalogueProjectPath, """{"name":"catalogue-fixture","baseUrlVariable":"FRAMEWORK_TEST_URL","errorCatalogue":{"path":"error-catalogue.json"}}""");
ProjectSpec projectWithoutUiUrl = SpecLoader.Project(catalogueProjectPath);
if (projectWithoutUiUrl.UiBaseUrlVariable is not null)
    throw new InvalidOperationException("project accepts omitted UI URL variable");
File.WriteAllText(catalogueProjectPath, """{"name":"catalogue-fixture","baseUrlVariable":"FRAMEWORK_TEST_URL","uiBaseUrlVariable":"FRAMEWORK_TEST_UI_URL","errorCatalogue":{"path":"error-catalogue.json"}}""");
ErrorCatalogueSpec catalogue = SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject);
Equal("Cannot connect.", catalogue.Resolve("TQC-UI-001", "fr"), "catalogue falls back to English");
Equal("Không thể kết nối.", catalogue.Resolve("TQC-UI-001", "vi"), "catalogue resolves Vietnamese");
File.WriteAllText(cataloguePath, """{"schemaVersion":2,"prefix":"TQC","entries":[]}""");
Throws<InvalidDataException>(() => SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject), "catalogue rejects unsupported schema version");
File.WriteAllText(cataloguePath, """{"schemaVersion":1,"prefix":"TQC","entries":[{"code":"OPS-UI-001","httpStatus":400,"messages":{"vi":"Lỗi","en":"Error"}}]}""");
Throws<InvalidDataException>(() => SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject), "catalogue rejects code prefix mismatch");
File.WriteAllText(cataloguePath, """{"schemaVersion":1,"prefix":"TQC","entries":[{"code":"TQC-UI-001","httpStatus":99,"messages":{"vi":"Lỗi","en":"Error"}}]}""");
Throws<InvalidDataException>(() => SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject), "catalogue rejects invalid HTTP status");
File.WriteAllText(cataloguePath, """{"schemaVersion":1,"prefix":"TQC","entries":[{"code":"TQC-UI-001","httpStatus":400,"messages":{"vi":"Lỗi"}}]}""");
Throws<InvalidDataException>(() => SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject), "catalogue rejects missing fallback");
File.WriteAllText(cataloguePath, """{"schemaVersion":1,"prefix":"TQC","entries":[{"code":"TQC-UI-001","httpStatus":400,"messages":{"vi":"Lỗi","en":"Error"}},{"code":"TQC-UI-001","httpStatus":400,"messages":{"vi":"Lỗi khác","en":"Another error"}}]}""");
Throws<InvalidDataException>(() => SpecLoader.ErrorCatalogue(catalogueProjectDirectory, catalogueProject), "catalogue rejects duplicate code");
Directory.Delete(catalogueProjectDirectory, true);

var registry = new StepExecutorRegistry(new ITestStepExecutor[]
{
    new HttpStepExecutor(
        new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
        environment),
    new PostgreSqlStepExecutor(),
    new MqttStepExecutor(environment),
    new HttpStubStepExecutor(environment),
    new RedisStepExecutor(),
});
var errorCatalogue = new ErrorCatalogueSpec(1, "TQC", [
    new ErrorCatalogueEntrySpec("TQC-VALIDATION-001", 400, new("Dữ liệu không hợp lệ.", "Invalid input."))
]);
var catalogueExpectation = new ExpectSpec(400, null, null, null, null, null, Error: new("TQC-VALIDATION-001"));
var catalogueCase = new CaseSpec("catalogue.error", "Kiểm tra mã lỗi catalogue", ["smoke"], false, null,
    [new StepSpec("Gọi API lỗi", null, null, new RequestSpec("GET", "/errors", null, null, null, null, null), catalogueExpectation, null, null, null, null)], null,
    new CoverageSpec(new SourceVerificationSpec(["source.cs"], DateTimeOffset.UtcNow.ToString("O"), null), new("covered", ["Gọi API lỗi"], null), new("covered", ["Gọi API lỗi"], null), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("covered", ["Gọi API lỗi"], null)));
IReadOnlyList<ValidationIssue> validCatalogueIssues = TestcaseValidator.Validate(Path.GetTempPath(),
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null), [catalogueCase], registry.All,
    validateTemporaryFiles: false, catalogue: errorCatalogue);
Equal("0", validCatalogueIssues.Count.ToString(), "catalogue error expectation preflight");
IReadOnlyList<ValidationIssue> missingCatalogueIssues = TestcaseValidator.Validate(Path.GetTempPath(),
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null), [catalogueCase with { Id = "catalogue.missing", Steps = [catalogueCase.Steps.Single() with { Expect = catalogueExpectation with { Error = new("TQC-VALIDATION-999") } }] }], registry.All,
    validateTemporaryFiles: false, catalogue: errorCatalogue);
Equal("true", missingCatalogueIssues.Any(issue => issue.Message.Contains("không tồn tại", StringComparison.OrdinalIgnoreCase)).ToString().ToLowerInvariant(), "catalogue rejects missing error code");
IReadOnlyList<ValidationIssue> statusCatalogueIssues = TestcaseValidator.Validate(Path.GetTempPath(),
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null), [catalogueCase with { Id = "catalogue.status", Steps = [catalogueCase.Steps.Single() with { Expect = catalogueExpectation with { Status = 422 } }] }], registry.All,
    validateTemporaryFiles: false, catalogue: errorCatalogue);
Equal("true", statusCatalogueIssues.Any(issue => issue.Message.Contains("HTTP status", StringComparison.OrdinalIgnoreCase)).ToString().ToLowerInvariant(), "catalogue rejects conflicting expected status");

Equal("http", registry.Resolve(Step("GET", "/health", null, null)).Name, "HTTP executor");
Equal("postgresql", registry.Resolve(Step(null, null, new("SELECT 1", null), null)).Name, "PostgreSQL executor");
Equal("mqtt", registry.Resolve(Step(null, null, null, new("connect", null, null, null, null, null, null, null, null, null))).Name, "MQTT executor");
var stubStep = new StepSpec("stub", null, null,
    new RequestSpec(null, null, null, null, null, null, null, new("start", null, null, null, null, null, null, null)),
    null, null, null, null, null);
Equal("http-stub", registry.Resolve(stubStep).Name, "HTTP stub executor");
var redisStep = new StepSpec("redis", null, null,
    new RequestSpec(null, null, null, null, null, null, null, null, null, null,
        new RedisRequestSpec("get", "key")), null, null, null, null, null);
Equal("redis", registry.Resolve(redisStep).Name, "Redis executor");
string redisValidationDirectory = Path.Combine(Path.GetTempPath(), $"autotest-redis-validation-{Guid.NewGuid():N}");
Directory.CreateDirectory(redisValidationDirectory);
IReadOnlyList<ValidationIssue> redisIssues = TestcaseValidator.Validate(redisValidationDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [new CaseSpec("redis.case", "Redis", ["redis"], false, null, [redisStep with { Expect = new ExpectSpec(null, null, null, null, null, null, null, new RedisExpectSpec(Exists: true)) }], null,
        new CoverageSpec(new SourceVerificationSpec(["source.cs"], DateTimeOffset.UtcNow.ToString("O"), null), new("covered", ["redis"], null), new("covered", ["redis"], null), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("covered", ["redis"], null)))],
    registry.All, validateTemporaryFiles: false);
Equal("0", redisIssues.Count.ToString(), "Redis testcase preflight"); var redisStreamStep = new StepSpec("redis stream", null, null,
    new RequestSpec(null, null, null, null, null, null, null, null, null, null,
        new RedisRequestSpec("xreadgroup", "${env:REDIS_STREAM_KEY}", Group: "tool-qc-test", Consumer: "${unique}", PayloadField: "payload",
            Filters: new Dictionary<string, string> { ["$.CampaignId"] = "${campaignId}", ["$.Status"] = "1" }, Count: 32, BlockMs: 5000, AckMatch: true)),
    new ExpectSpec(null, null, null, new Dictionary<string, AssertionSpec>
    {
        ["$.CampaignId"] = new() { ExpectedValue = JsonDocument.Parse("\"${campaignId}\"").RootElement.Clone() },
        ["$.MtcNewsletterId"] = new() { Exists = true }
    }, null, null, null, null),
    new Dictionary<string, string> { ["mtcNewsletterId"] = "$.MtcNewsletterId" }, null, null, null);
IReadOnlyList<ValidationIssue> redisStreamIssues = TestcaseValidator.Validate(redisValidationDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [new CaseSpec("redis.stream", "Redis stream", ["redis"], false, new Dictionary<string, string> { ["campaignId"] = "campaign-1" }, [redisStreamStep], null,
        new CoverageSpec(new SourceVerificationSpec(["source.cs"], DateTimeOffset.UtcNow.ToString("O"), null), new("covered", ["redis stream"], null), new("covered", ["redis stream"], null), new("notApplicable", null, "n/a"), new("notApplicable", null, "n/a"), new("covered", ["redis stream"], null), new("covered", ["redis stream"], null), new("notApplicable", null, "n/a"), new("covered", ["redis stream"], null)))],
    registry.All, validateTemporaryFiles: false);
Equal("0", redisStreamIssues.Count.ToString(), "Redis xreadgroup testcase preflight");
Directory.Delete(redisValidationDirectory, true);
await using (var stubExecutor = new HttpStubStepExecutor(environment))
{
    var stubVariables = new Dictionary<string, string>();
    StepRunResult started = await stubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("start", null, null, null, null, null, null, null), null), CancellationToken.None);
    using JsonDocument startedDocument = JsonDocument.Parse(started.ActualResponse!);
    string stubUrl = startedDocument.RootElement.GetProperty("baseUrl").GetString()!;
    StepRunResult configured = await stubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("configure", "POST", "/api/sync", 202,
            JsonDocument.Parse("""{"message":"accepted"}""").RootElement.Clone(), null, 0, null), null), CancellationToken.None);
    Equal("true", configured.Passed.ToString().ToLowerInvariant(), "HTTP stub configure");
    using var stubClient = new HttpClient();
    using HttpResponseMessage stubResponse = await stubClient.PostAsync($"{stubUrl}/api/sync",
        new StringContent("""{"activityId":"A-1"}""", System.Text.Encoding.UTF8, "application/json"));
    Equal("202", ((int)stubResponse.StatusCode).ToString(), "HTTP stub configured status");
    var inspectExpect = new HttpStubExpectSpec(1, "POST", "/api/sync",
        new Dictionary<string, AssertionSpec> { ["$.activityId"] = new() { ExpectedValue = JsonDocument.Parse("\"A-1\"").RootElement.Clone() } });
    StepRunResult inspected = await stubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("inspect", "POST", "/api/sync", null, null, null, null, 1000), inspectExpect), CancellationToken.None);
    Equal("true", inspected.Passed.ToString().ToLowerInvariant(), "HTTP stub capture and assertion");

    StepExecutionContext Context(HttpStubRequestSpec request, HttpStubExpectSpec? expect)
    {
        var step = new StepSpec("stub test", null, null,
            new RequestSpec(null, null, null, null, null, null, null, request),
            new ExpectSpec(null, null, null, null, null, null, expect), null, null, null, null);
        return new(step, new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null), environment, stubVariables, true, false);
    }
}

await using (var errorStubExecutor = new HttpStubStepExecutor(environment))
{
    StepRunResult started = await errorStubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("start", null, null, null, null, null, null, null), null), CancellationToken.None);
    using JsonDocument startedDocument = JsonDocument.Parse(started.ActualResponse!);
    string errorStubUrl = startedDocument.RootElement.GetProperty("baseUrl").GetString()!;
    string runtimeEnvironmentPath = Path.GetTempFileName();
    File.WriteAllText(runtimeEnvironmentPath, $"FRAMEWORK_RUNTIME_URL={errorStubUrl}");
    var runtimeEnvironment = EnvironmentStore.Load(runtimeEnvironmentPath);
    var runtimeProject = new ProjectSpec("framework-test", "FRAMEWORK_RUNTIME_URL", null, null, null);
    var runtimeCatalogue = new ErrorCatalogueSpec(1, "TQC", [
        new ErrorCatalogueEntrySpec("TQC-UI-001", 418, new("Lỗi tiếng Việt.", "English error."))
    ]);
    await using var runtimeExecutor = new HttpStepExecutor(runtimeProject, runtimeEnvironment);

    await errorStubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("configure", "GET", "/runtime-error", 418,
            JsonDocument.Parse("""{"errorCode":"TQC-UI-001","message":"Lỗi tiếng Việt."}""").RootElement.Clone(), null, 0, null), null), CancellationToken.None);
    var vietnameseErrorStep = new StepSpec("Nhận lỗi tiếng Việt", null, null,
        new RequestSpec("GET", "/runtime-error", null, null, null, null, null),
        new ExpectSpec(null, null, null, null, null, null, Error: new("TQC-UI-001", "vi")), null, null, null, null);
    StepRunResult vietnameseError = await runtimeExecutor.ExecuteAsync(new StepExecutionContext(
        vietnameseErrorStep, runtimeProject, runtimeEnvironment, new(), true, false,
        ErrorCatalogue: runtimeCatalogue), CancellationToken.None);
    Equal("true", vietnameseError.Passed.ToString().ToLowerInvariant(), "runtime error contract resolves Vietnamese");

    await errorStubExecutor.ExecuteAsync(Context(
        new HttpStubRequestSpec("configure", "GET", "/runtime-error", 418,
            JsonDocument.Parse("""{"errorCode":"TQC-UI-001","message":"English error."}""").RootElement.Clone(), null, 0, null), null), CancellationToken.None);
    var englishFallbackStep = vietnameseErrorStep with
    {
        Name = "Nhận lỗi English fallback",
        Expect = vietnameseErrorStep.Expect! with { Error = new("TQC-UI-001", "fr") }
    };
    StepRunResult englishFallback = await runtimeExecutor.ExecuteAsync(new StepExecutionContext(
        englishFallbackStep, runtimeProject, runtimeEnvironment, new(), true, false,
        ErrorCatalogue: runtimeCatalogue), CancellationToken.None);
    Equal("true", englishFallback.Passed.ToString().ToLowerInvariant(), "runtime error contract falls back to English");

    var explicitAssertionStep = englishFallbackStep with
    {
        Name = "Giữ assertion error JSON explicit",
        Expect = englishFallbackStep.Expect! with
        {
            Json = new Dictionary<string, AssertionSpec>
            {
                ["$.message"] = new() { ExpectedValue = JsonDocument.Parse("\"Expected explicit message.\"").RootElement.Clone() }
            }
        }
    };
    StepRunResult explicitAssertionResult = await runtimeExecutor.ExecuteAsync(new StepExecutionContext(
        explicitAssertionStep, runtimeProject, runtimeEnvironment, new(), true, false,
        ErrorCatalogue: runtimeCatalogue), CancellationToken.None);
    Equal("false", explicitAssertionResult.Passed.ToString().ToLowerInvariant(), "runtime error contract preserves explicit JSON assertion");

    var legacyStep = englishFallbackStep with
    {
        Name = "Giữ assertion JSON legacy",
        Expect = new ExpectSpec(418, null, null, new Dictionary<string, AssertionSpec>
        {
            ["$.errorCode"] = new() { ExpectedValue = JsonDocument.Parse("\"TQC-UI-001\"").RootElement.Clone() },
            ["$.message"] = new() { ExpectedValue = JsonDocument.Parse("\"English error.\"").RootElement.Clone() }
        }, null, null)
    };
    StepRunResult legacyResult = await runtimeExecutor.ExecuteAsync(new StepExecutionContext(
        legacyStep, runtimeProject, runtimeEnvironment, new(), true, false), CancellationToken.None);
    Equal("true", legacyResult.Passed.ToString().ToLowerInvariant(), "runtime error contract preserves legacy JSON assertions");

    File.Delete(runtimeEnvironmentPath);

    StepExecutionContext Context(HttpStubRequestSpec request, HttpStubExpectSpec? expect)
    {
        var step = new StepSpec("Cấu hình HTTP stub", null, null,
            new RequestSpec(null, null, null, null, null, null, null, request),
            new ExpectSpec(null, null, null, null, null, null, expect), null, null, null, null);
        return new(step, new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null), environment, new(), true, false);
    }
}

string fixtureRoot = Path.Combine(Path.GetTempPath(), $"autotest-{Guid.NewGuid():N}");
string eventsDirectory = Path.Combine(fixtureRoot, "events");
Directory.CreateDirectory(eventsDirectory);
string suitePath = Path.Combine(eventsDirectory, "sample.json");
File.WriteAllText(suitePath, """
{"schemaVersion":1,"project":"framework-test","cases":[{"id":"sample.case","name":"Kịch bản mẫu","tags":["smoke"],"destructive":false,"steps":[{"name":"Đọc dữ liệu mẫu","request":{"method":"GET","path":"/health"},"expect":{"status":200}}]}]}
""");
CaseSpec loadedCase = SpecLoader.Cases(fixtureRoot, "framework-test").Single();
Equal("events", loadedCase.SourceGroup, "testcase source group");
IReadOnlyList<ValidationIssue> validIssues = TestcaseValidator.Validate(fixtureRoot,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [loadedCase], registry.All);
Equal("0", validIssues.Count.ToString(), "valid testcase preflight");
File.WriteAllText(Path.Combine(eventsDirectory, "duplicate.working.json"), File.ReadAllText(suitePath));
IReadOnlyList<ValidationIssue> invalidIssues = TestcaseValidator.Validate(fixtureRoot,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [loadedCase, loadedCase], registry.All);
Equal("true", (invalidIssues.Any(issue => issue.Message.Contains("File tạm", StringComparison.Ordinal)) &&
    invalidIssues.Any(issue => issue.Message.Contains("bị trùng", StringComparison.Ordinal))).ToString().ToLowerInvariant(),
    "invalid testcase preflight");

var concurrentCase = loadedCase with
{
    Variables = new Dictionary<string, string> { ["savedEarlier"] = "fixture" },
    Steps =
    [
        new StepSpec("Hai request dùng biến kế thừa", null, null, null, null, null, null, null,
        [
            new ConcurrentRequestSpec("Request A", null, null,
                new RequestSpec("POST", "/items/${savedEarlier}", null, null, null, null, null),
                new ExpectSpec(200, null, null, null, null, null)),
            new ConcurrentRequestSpec("Request B", null, null,
                new RequestSpec("POST", "/items/${savedEarlier}", null, null, null, null, null),
                new ExpectSpec(200, null, null, null, null, null))
        ])
    ]
};
IReadOnlyList<ValidationIssue> concurrentIssues = TestcaseValidator.Validate(fixtureRoot,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [concurrentCase], registry.All, validateTemporaryFiles: false);
Equal("0", concurrentIssues.Count.ToString(), "concurrent request inherits variables");

string coverageDirectory = Path.Combine(fixtureRoot, "coverage");
Directory.CreateDirectory(coverageDirectory);
File.WriteAllText(Path.Combine(coverageDirectory, "valid.json"), """
{
  "schemaVersion": 2,
  "project": "framework-test",
  "cases": [{
    "id": "coverage.valid",
    "name": "Kiểm tra manifest coverage hợp lệ",
    "tags": ["smoke"],
    "destructive": false,
    "steps": [{"name":"Đọc health","request":{"method":"GET","path":"/health"},"expect":{"status":200}}],
    "coverage": {
      "sourceVerification":{"files":["Controllers/HealthController.cs"],"verifiedAt":"2026-08-21T00:00:00Z","contractVersion":"test"},
      "contract":{"status":"covered","evidenceSteps":["Đọc health"]},
      "validation":{"status":"covered","evidenceSteps":["Đọc health"]},
      "authentication":{"status":"notApplicable","reason":"Endpoint public."},
      "scope":{"status":"notApplicable","reason":"Không có resource scope."},
      "integrity":{"status":"notApplicable","reason":"Request chỉ đọc."},
      "lifecycle":{"status":"notApplicable","reason":"Không phụ thuộc trạng thái."},
      "concurrency":{"status":"notApplicable","reason":"Không có tài nguyên tranh chấp."},
      "reporting":{"status":"covered","evidenceSteps":["Đọc health"]}
    }
  }]
}
""");
CaseSpec validCoverageCase = SpecLoader.Cases(coverageDirectory, "framework-test").Single();
IReadOnlyList<ValidationIssue> validCoverageIssues = TestcaseValidator.Validate(coverageDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [validCoverageCase], registry.All);
Equal("0", validCoverageIssues.Count.ToString(), "schema v2 valid coverage manifest");

CaseSpec missingCoverageCase = validCoverageCase with { Id = "coverage.missing", Coverage = null };
IReadOnlyList<ValidationIssue> missingCoverageIssues = TestcaseValidator.Validate(coverageDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [missingCoverageCase], registry.All, validateTemporaryFiles: false);
Equal("true", missingCoverageIssues.Any(issue => issue.Message.Contains("coverage manifest", StringComparison.OrdinalIgnoreCase)).ToString().ToLowerInvariant(),
    "schema v2 rejects missing coverage manifest");

CoverageSpec invalidEvidence = validCoverageCase.Coverage! with
{
    Contract = new CoverageItemSpec("covered", ["Step không tồn tại"], null)
};
CaseSpec invalidEvidenceCase = validCoverageCase with { Id = "coverage.invalid-evidence", Coverage = invalidEvidence };
IReadOnlyList<ValidationIssue> invalidEvidenceIssues = TestcaseValidator.Validate(coverageDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [invalidEvidenceCase], registry.All, validateTemporaryFiles: false);
Equal("true", invalidEvidenceIssues.Any(issue => issue.Message.Contains("step không tồn tại", StringComparison.OrdinalIgnoreCase)).ToString().ToLowerInvariant(),
    "schema v2 rejects unknown evidence step");
var resultSetExpectation = JsonSerializer.Deserialize<DatabaseExpectSpec>("""{"resultSet":true}""",
    new JsonSerializerOptions(JsonSerializerDefaults.Web));
Equal("true", (resultSetExpectation?.ResultSet == true).ToString().ToLowerInvariant(),
    "database result-set contract");

var sequenceRule = JsonSerializer.Deserialize<HttpIntegrationRule>("""{"method":"POST","path":"/sync","status":200,"response":null,"sequence":[{"status":500,"response":{"error":true}},{"status":200,"response":{"ok":true}}]}""",
    new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
var integrationProfile = new IntegrationProfile("test", "http", "http://127.0.0.1:28999", [sequenceRule], true, 1024, 10);
HttpProfileValidator.Validate(integrationProfile);
Equal("A-1", JsonDocument.Parse(HttpTemplateRenderer.Render("\"${request:$.id}\"", JsonDocument.Parse("""{"id":"A-1"}""").RootElement)).RootElement.GetString()!, "HTTP integration template");
Equal("true", JsonRuleMatcher.Matches(new() { ["$.id"] = JsonDocument.Parse("\"A-1\"").RootElement.Clone() }, JsonDocument.Parse("""{"id":"A-1"}""").RootElement).ToString().ToLowerInvariant(), "HTTP integration JSON matcher");
string artifactRoot = Path.Combine(Path.GetTempPath(), $"integration-artifact-{Guid.NewGuid():N}");
var artifactWriter = new IntegrationArtifactWriter(artifactRoot);
var exchange = new CapturedExchange(1, Guid.NewGuid(), "POST", "/sync", new() { ["Authorization"] = "***" }, JsonDocument.Parse("""{"id":"A-1"}""").RootElement.Clone(), DateTimeOffset.Now, "sync", 200, JsonDocument.Parse("""{"ok":true}""").RootElement.Clone(), 12, 11, 3);
Equal("true", (await artifactWriter.ExchangeAsync(exchange)).ToString().ToLowerInvariant(), "integration artifact write");
await artifactWriter.IndexAsync([exchange]);
Equal("true", File.Exists(Path.Combine(artifactRoot, "requests", "000001.json")).ToString().ToLowerInvariant(), "integration request artifact exists");
Directory.Delete(artifactRoot, true);
Directory.Delete(fixtureRoot, true);

Equal("3000", LoadDiagnostics.Percentile(new double[] { 1000, 2000, 3000 }, .95).ToString("F0"), "load percentile nearest rank");
Equal("123.4", LoadDiagnostics.ParseServerTiming(new[] { "lock_wait;dur=123.4, db;dur=45.6" })["lock_wait"].ToString("F1", System.Globalization.CultureInfo.InvariantCulture), "server timing parser");
Equal("lock-rejected", LoadDiagnostics.Category(423, null), "HTTP 423 category");
Equal("timeout", LoadDiagnostics.Category(0, nameof(TaskCanceledException)), "timeout category");
Equal("12", LoadDiagnostics.HashIdentifier("customer-1").Length.ToString(), "identifier hash length");
Equal("200", LoadDiagnostics.BarrierSkewMs(new[] { DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddMilliseconds(200) }).ToString("F0"), "barrier skew");
Equal("2,323 ms", LoadDiagnostics.FormatMilliseconds(2323), "milliseconds formatting");
Equal("0", LoadDiagnostics.Percentile(Array.Empty<double>(), .95).ToString("F0"), "empty percentile");
Equal("45.6", LoadDiagnostics.ParseServerTiming(new[] { "db;desc=database;dur=45.6" })["db"].ToString("F1", System.Globalization.CultureInfo.InvariantCulture), "server timing with description");

using (JsonDocument schemaDocument = JsonDocument.Parse("""{"type":"object","required":["id"],"properties":{"id":{"type":"integer"}}}"""))
using (JsonDocument validDocument = JsonDocument.Parse("""{"id":12}"""))
    AutoTest.Http.SimpleJsonSchema.Validate(validDocument.RootElement, schemaDocument.RootElement, "$");
Equal("true", File.Exists(Path.Combine(AppContext.BaseDirectory, "AutoTest.FrameworkTests.dll")).ToString().ToLowerInvariant(), "framework assembly exists");

string junitDirectory = Path.Combine(Path.GetTempPath(), $"autotest-junit-{Guid.NewGuid():N}");
string junitPath = AutoTest.Reporting.Html.JUnitReportWriter.Write(junitDirectory,
    new ProjectSpec("framework-test", "FRAMEWORK_TEST_URL", null, null, null),
    [new RunResult("sample", "Mẫu", true, TimeSpan.FromMilliseconds(10), null, [])], DateTimeOffset.UtcNow);
Equal("true", File.Exists(junitPath).ToString().ToLowerInvariant(), "JUnit report exists");
Directory.Delete(junitDirectory, true);

string generatorFixture = Path.Combine(Path.GetTempPath(), $"autotest-generator-{Guid.NewGuid():N}");
Directory.CreateDirectory(generatorFixture);
string generatorControllerDirectory = Path.Combine(generatorFixture, "Controllers", "Users");
Directory.CreateDirectory(generatorControllerDirectory);
File.WriteAllText(Path.Combine(generatorControllerDirectory, "Fixture.cs"), """
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;
[ApiController]
[Route("api/orders")]
public sealed class OrdersController : ControllerBase
{
    [HttpPost, ProducesResponseType(typeof(OrderResponse), 201), ProducesResponseType(400)]
    public Task<OrderDetailResponse> Create([FromBody] CreateOrderDetailsRequest request) => throw new NotImplementedException();
    [HttpGet, ProducesResponseType(typeof(PageResponse<OrderResponse>), 200)]
    public Task<PageResponse<OrderResponse>> Search([FromQuery] SearchRequest request) { if (request.Page < 1) throw new ArgumentOutOfRangeException(); return OrderService.LoadAsync(request); }
}
[ApiController]
[Route("api/users")]
public sealed class UsersController : ControllerBase
{
    [AllowAnonymous, HttpPost("auth"), ProducesResponseType(typeof(AuthResponse), 200)]
    public Task<AuthResponse> Authenticate([FromBody] LoginRequest request) => throw new NotImplementedException();
    [Authorize, HttpPost, ProducesResponseType(typeof(OrderResponse), 200)]
    public Task<OrderResponse> CreateUser([FromForm] CreateUserRequest request) => throw new NotImplementedException();
}
public static class OrderService { public static Task<PageResponse<OrderResponse>> LoadAsync(SearchRequest request) => throw new NotImplementedException(); }
public sealed record AddressRequest(string Street, string City);
public class CreateOrderRequest { public required string Code { get; init; } public int Quantity { get; init; } public AddressRequest Address { get; init; } = default!; }
public class PagingRequest { public int Current { get; init; } public int PageSize { get; init; } }
public sealed class SearchRequest : PagingRequest { public string? Keyword { get; init; } }
public sealed class CreateOrderDetailsRequest : CreateOrderRequest { public string? Notes { get; init; } }
public class OrderResponse { public Guid Id { get; init; } [JsonPropertyName("orderCode")] public string Code { get; init; } = ""; public int Quantity { get; init; } }
public sealed class OrderDetailResponse : OrderResponse { public string? Notes { get; init; } }
public sealed class PageResponse<T> { public IEnumerable<T>? Items { get; init; } }
public sealed record LoginRequest(string Username, string Password);
public sealed record AuthResponse(string AccessToken, string RefreshToken);
public sealed record CreateUserRequest(string Username, string Password);
public sealed class CreateOrderValidator : AbstractValidator<CreateOrderDetailsRequest> { public const int MaxQuantity = 20; public CreateOrderValidator() { RuleFor(x => x.Code).NotEmpty().MaximumLength(10); RuleFor(x => x.Quantity).LessThanOrEqualTo(MaxQuantity); } }
""");
var generatorAnalysis = new AutoTest.Generator.SourceContractAnalyzer().Analyze(generatorFixture);
string generatorLinkedDirectory = Path.Combine(generatorFixture, "linked-source");
try
{
    Directory.CreateSymbolicLink(generatorLinkedDirectory, generatorControllerDirectory);
    Equal("4", new AutoTest.Generator.SourceContractAnalyzer().Analyze(generatorFixture).Endpoints.Count.ToString(), "generator ignores reparse source directory");
}
catch (Exception exception) when (exception is UnauthorizedAccessException or IOException)
{
}
var generatorModules = AutoTest.Generator.SourceContractAnalyzer.DiscoverModules(generatorFixture);
Equal("true", generatorModules.Contains("Users", StringComparer.OrdinalIgnoreCase).ToString().ToLowerInvariant(), "generator discovers controller module");
var usersModuleAnalysis = new AutoTest.Generator.SourceContractAnalyzer().Analyze(generatorFixture, "Users");
Equal("4", usersModuleAnalysis.Endpoints.Count.ToString(), "generator module endpoint count");
Equal("4", generatorAnalysis.Endpoints.Count.ToString(), "generator endpoint count");
Equal("3", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Path == "/api/orders" && endpoint.Method == "POST").Validations.Count.ToString(), "generator validation count");
Equal("3", generatorAnalysis.Types["OrderResponse"].Properties.Count.ToString(), "generator response DTO properties");
Equal("20", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Path == "/api/orders" && endpoint.Method == "POST").Validations.Single(rule => rule.Rule == "LessThanOrEqualTo").Value!, "generator constant boundary");
Equal("1", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Method == "GET").ServiceCalls.Count.ToString(), "generator semantic service call");
Equal("1", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Method == "GET").Branches.Count.ToString(), "generator branch count");
Equal("login", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Path == "/api/users/auth").AuthenticationRole, "generator login endpoint role");
Equal("user-create", generatorAnalysis.Endpoints.Single(endpoint => endpoint.Path == "/api/users" && endpoint.Method == "POST").AuthenticationRole, "generator create-user endpoint role");
Equal("/api/users/auth", generatorAnalysis.Authentication.SuggestedConfiguration!.LoginPath, "generator suggested login path");
Equal("AUTH_USERNAME", generatorAnalysis.Authentication.SuggestedConfiguration.RequiredEnvironmentVariables.First(), "generator auth environment variable");
string openApiFixture = """
{
  "openapi": "3.1.0",
  "paths": {
    "/api/orders/{orderId}": {
      "post": {
        "operationId": "CreateOrder",
        "parameters": [{ "name": "orderId", "in": "path", "required": true, "schema": { "type": "string" } }],
        "requestBody": { "required": true, "content": { "application/json": { "schema": { "$ref": "#/components/schemas/CreateOrderRequest" } } } },
        "responses": { "201": { "description": "Created", "content": { "application/json": { "schema": { "$ref": "#/components/schemas/OrderResponse" } } } } }
      }
    }
  },
  "components": {
    "schemas": {
      "CreateOrderRequest": { "type": "object", "required": ["code"], "properties": { "code": { "type": "string" } } },
      "OrderResponse": { "type": "object", "required": ["id"], "properties": { "id": { "type": "string", "format": "uuid" }, "orderCode": { "type": "string" } } }
    }
  }
}
""";
var openApiAnalysis = AutoTest.Generator.OpenApiContractAdapter.Analyze(openApiFixture, "fixture.openapi.json");
Equal("openapi-3.1", openApiAnalysis.AnalysisProvider, "OpenAPI analysis provider");
Equal("POST", openApiAnalysis.Endpoints.Single().Method, "OpenAPI method");
Equal("/api/orders/{orderId}", openApiAnalysis.Endpoints.Single().Path, "OpenAPI path");
Equal("body", openApiAnalysis.Endpoints.Single().Parameters.Single(parameter => parameter.Name == "body").Source, "OpenAPI body parameter");
Equal("OrderResponse", openApiAnalysis.Endpoints.Single().ResponseType!, "OpenAPI response type");
Equal("orderCode", openApiAnalysis.Types["OrderResponse"].Properties.Single(property => property.Name == "orderCode").JsonName, "OpenAPI response property");
var builderContract = AutoTest.Generator.ApiBuilderContractProjection.Create(openApiAnalysis);
Equal("CreateOrder", builderContract.Operations.Single().Id, "builder contract operation id");
Equal("path", builderContract.Operations.Single().RequestFields.Single(field => field.Name == "orderId").Location, "builder contract path field location");
Equal("$.data.orderCode", builderContract.Operations.Single().ResponseFields.Single(field => field.Name == "orderCode").JsonPath, "builder contract response JSON path");
var roslynBuilderContract = AutoTest.Generator.ApiBuilderContractProjection.Create(generatorAnalysis);
var createOrderOperation = roslynBuilderContract.Operations.Single(operation => operation.Path == "/api/orders" && operation.Method == "POST");
var searchOrderOperation = roslynBuilderContract.Operations.Single(operation => operation.Path == "/api/orders" && operation.Method == "GET");
Equal("body", createOrderOperation.RequestFields.Single(field => field.Name == "Code").Location, "Roslyn builder contract body field location");
Equal("true", createOrderOperation.RequestFields.Any(field => field.Name == "Notes").ToString().ToLowerInvariant(), "Roslyn builder contract includes inherited request fields");
Equal("$.data.id", createOrderOperation.ResponseFields.First().JsonPath, "Roslyn builder contract includes inherited response fields");
Equal("Orders", createOrderOperation.Group, "Roslyn builder contract groups controller operations");
Equal("true", searchOrderOperation.RequestFields.Select(field => field.JsonPath).OrderBy(path => path).SequenceEqual(["$.query.current", "$.query.keyword", "$.query.pageSize"]).ToString().ToLowerInvariant(), "Roslyn builder contract flattens query DTO fields");
Equal("$.data.items", searchOrderOperation.ResponseFields.Single(field => field.Name == "Items").JsonPath, "Roslyn builder contract resolves generic response wrapper");
Equal("OrderResponse", searchOrderOperation.ResponseFields.Single(field => field.Name == "Items").ItemType!, "Roslyn builder contract substitutes generic item type");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("[]", "array.openapi.json"), "OpenAPI rejects non-object document");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("{}", "missing.openapi.json"), "OpenAPI rejects missing version");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("{\"openapi\":null}", "null.openapi.json"), "OpenAPI rejects null version");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("{\"openapi\":3.1}", "number.openapi.json"), "OpenAPI rejects numeric version");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("{\"openapi\":\"\"}", "empty.openapi.json"), "OpenAPI rejects empty version");
Throws<InvalidDataException>(() => AutoTest.Generator.OpenApiContractAdapter.Analyze("{\"openapi\":\"3.0.0\"}", "invalid.openapi.json"), "OpenAPI invalid document");
var generatedSuite = AutoTest.Generator.DraftSuiteBuilder.Build("sample-service", generatorAnalysis, null);
var localGeneratorOptions = AutoTest.Generator.GeneratorExecutionOptions.From("local", null, null, null);
Equal("0", localGeneratorOptions.TimeoutSeconds.ToString(), "hybrid generator has unlimited AI timeout by default");
var localGeneratorResult = await AutoTest.Generator.HybridDraftGenerator.BuildAsync("sample-service", generatorFixture, generatorAnalysis, null, localGeneratorOptions);
Equal("local-roslyn", localGeneratorResult.Provider, "hybrid generator local provider");
Equal("false", localGeneratorResult.AiUsed.ToString().ToLowerInvariant(), "hybrid generator local AI flag");
Equal(generatedSuite.Cases.Count.ToString(), localGeneratorResult.Suite.Cases.Count.ToString(), "hybrid generator local suite");
string codexResolutionDirectory = Path.Combine(Path.GetTempPath(), $"toolqc-codex-resolution-{Guid.NewGuid():N}");
Directory.CreateDirectory(codexResolutionDirectory);
string fakeCodex = Path.Combine(codexResolutionDirectory, OperatingSystem.IsWindows() ? "codex.cmd" : "codex");
File.WriteAllText(fakeCodex, string.Empty);
var resolvedCodex = AutoTest.Generator.HybridDraftGenerator.ResolveCodexCommand(codexResolutionDirectory);
Equal("true", resolvedCodex.DisplayName.EndsWith(Path.GetFileName(fakeCodex), StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant(), "hybrid generator resolves Codex shim");
Equal("claude-cli", AutoTest.Generator.Ai.AiProviderFactory.Create("claude-cli").Name, "hybrid generator Claude provider");
Directory.Delete(codexResolutionDirectory, true);
string generatedJson = System.Text.Json.JsonSerializer.Serialize(generatedSuite, AutoTest.Generator.GeneratorJson.Options);
Equal("true", generatedJson.Contains("\"address\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator nested DTO body");
Equal("false", generatedJson.Contains("\"code\": {}", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator scalar string body");
Equal("true", generatedJson.Contains("AUTO${shortUniqueA}", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator short unique code");
Equal("true", (generatedJson.Contains("?current=1\\u0026pageSize=10", StringComparison.Ordinal) || generatedJson.Contains("?current=1&pageSize=10", StringComparison.Ordinal)).ToString().ToLowerInvariant(), "generator inherited query DTO");
Equal("true", generatedJson.Contains("\"quantity\": 21", StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant(), "generator resolved invalid boundary");
Equal("true", generatedJson.Contains("generated.post-api-orders.validation.code.maximumlength", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator boundary case");
Equal("true", generatedJson.Contains("$.data.orderCode", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator response assertion");
Equal("true", generatedJson.Contains("${env:AUTH_USERNAME}", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator login uses environment username");
Equal("true", generatedJson.Contains("${env:AUTH_PASSWORD}", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator login uses environment password");
Equal("true", generatedJson.Contains("\"authToken\": \"$.data.accessToken\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator login saves token for chained requests");
Equal("true", generatedJson.Contains("\"form\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator FromForm request uses multipart form");
Equal("false", generatedJson.Contains("\"avatarPicture\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "generator omits unsupported file placeholder");
string cobertura = Path.Combine(generatorFixture, "coverage.cobertura.xml");
File.WriteAllText(cobertura, """<coverage lines-covered="8" lines-valid="10" branches-covered="1" branches-valid="2"><packages><package><classes><class filename="OrdersController.cs"><methods><method name="Search"><lines><line number="10" hits="0" branch="true" condition-coverage="50% (1/2)" /></lines></method></methods></class></classes></package></packages></coverage>""");
var coverageAnalysis = AutoTest.Generator.CoberturaCoverageReader.Read(cobertura);
Equal("0.8", coverageAnalysis.LineRate.ToString(System.Globalization.CultureInfo.InvariantCulture), "generator line coverage");
Equal("2", coverageAnalysis.Gaps.Count.ToString(), "generator coverage gaps");
Directory.Delete(generatorFixture, true);

string workspaceArtifacts = Path.Combine(Path.GetTempPath(), $"toolqc-api-builder-{Guid.NewGuid():N}");
var workspaceStore = new ApiBuilderWorkspaceStore(workspaceArtifacts);
ApiBuilderWorkspace workspace = await workspaceStore.CreateAsync("sample-service", "tester", CancellationToken.None);
workspace = ApiBuilderWorkspaceStore.AddVariable(workspace, new("orderId", "Tạo đơn", "$.data.id", "string", ApiBuilderWorkspaceStore.RedactPreview("id", "order-1"), DateTimeOffset.UtcNow));
workspace = workspace with
{
    Steps =
    [
        new ApiBuilderStep(
            "Tạo đơn",
            "POST",
            "/api/orders",
            [new ApiBuilderField("customerId", "$.customerId", "string", "${customerId}")],
            [new ApiBuilderField("id", "$.data.id", "string", ""), new ApiBuilderField("status", "$.data.status", "string", "")])
    ]
};
workspace = await workspaceStore.SaveAsync(workspace, workspace.Revision, CancellationToken.None);
ApiBuilderWorkspace restoredWorkspace = await workspaceStore.LoadAsync("sample-service", workspace.Id, CancellationToken.None);
Equal("orderId", restoredWorkspace.Variables.Single().Name, "workspace restores saved variable");
Equal("${customerId}", restoredWorkspace.Steps.Single().RequestFields.Single().Value, "workspace restores request variable assignment");
Equal("$.data.id", restoredWorkspace.Steps.Single().ResponseFields.First().JsonPath, "workspace restores response field tree");
string compiledWorkspace = ApiBuilderCompiler.Compile(restoredWorkspace, "api-builder.orders");
using JsonDocument compiledWorkspaceJson = JsonDocument.Parse(compiledWorkspace);
Equal("orderId", compiledWorkspaceJson.RootElement.GetProperty("cases")[0].GetProperty("steps")[0].GetProperty("save").EnumerateObject().Single().Name, "workspace compiler saves response variable");
Equal("${customerId}", compiledWorkspaceJson.RootElement.GetProperty("cases")[0].GetProperty("steps")[0].GetProperty("request").GetProperty("body").GetProperty("customerId").GetString()!, "workspace compiler keeps request variable");
Throws<InvalidDataException>(() => ApiBuilderCompiler.Compile(restoredWorkspace with { Variables = [new ApiBuilderVariable("missing", "Tạo đơn", "$.data.missing", "string", "", DateTimeOffset.UtcNow)] }, "api-builder.invalid"), "workspace compiler rejects missing response mapping");
Throws<InvalidDataException>(() => ApiBuilderWorkspaceStore.AddVariable(workspace, new("ORDERID", "Tạo đơn", "$.data.id", "string", "order-1", DateTimeOffset.UtcNow)), "workspace rejects duplicate variable");
Throws<InvalidDataException>(() => ApiBuilderWorkspaceStore.AddVariable(workspace, new("unique", "Tạo đơn", "$.data.id", "string", "order-1", DateTimeOffset.UtcNow)), "workspace rejects built-in variable");
Throws<InvalidDataException>(() => new ApiBuilderWorkspaceStore(workspaceArtifacts).CreateAsync("../outside", "tester", CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects project traversal");
Equal("***", ApiBuilderWorkspaceStore.RedactPreview("accessToken", "secret-value"), "workspace redacts sensitive preview");
Throws<ApiBuilderWorkspaceConflictException>(() => workspaceStore.SaveAsync(workspace, workspace.Revision - 1, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects stale revision");
ApiBuilderWorkspace bindingWorkspace = workspace with
{
    SourceFingerprint = "contract-v1",
    Steps =
    [
        new ApiBuilderStep("Tạo đơn", "POST", "/api/orders", [], [new ApiBuilderField("id", "$.data.id", "string", "", "response:id")], "CreateOrder", "contract-v1"),
        new ApiBuilderStep("Xem đơn", "GET", "/api/orders/{id}", [new ApiBuilderField("id", "$.path.id", "string", "", "path:id")], [], "GetOrder", "contract-v1")
    ],
    Variables = [new ApiBuilderVariable("orderId", "Tạo đơn", "$.data.id", "string", "", DateTimeOffset.UtcNow)],
    Bindings = [new ApiBuilderBinding("orderId", "Xem đơn", "path:id")]
};
await workspaceStore.SaveAsync(bindingWorkspace, bindingWorkspace.Revision, CancellationToken.None);
string compiledBindingWorkspace = ApiBuilderCompiler.Compile(bindingWorkspace with
{
    Bindings = [new ApiBuilderBinding("orderId", "Xem đơn", "path:id"), new ApiBuilderBinding("orderId", "Xem đơn", "header:correlationId")],
    Steps =
    [
        bindingWorkspace.Steps[0],
        bindingWorkspace.Steps[1] with
        {
            Path = "/api/orders/{id}",
            RequestFields =
            [
                new ApiBuilderField("id", "$.path.id", "string", "", "path:id", "path"),
                new ApiBuilderField("include", "$.query.include", "string", "full", "query:include", "query"),
                new ApiBuilderField("correlationId", "$.header.correlationId", "string", "trace", "header:correlationId", "header"),
                new ApiBuilderField("note", "$.body.note", "string", "approved", "body:note", "body")
            ]
        }
    ]
}, "api-builder.binding");
using JsonDocument compiledBindingWorkspaceJson = JsonDocument.Parse(compiledBindingWorkspace);
JsonElement boundRequest = compiledBindingWorkspaceJson.RootElement.GetProperty("cases")[0].GetProperty("steps")[1].GetProperty("request");
Equal("/api/orders/${orderId}?include=full", boundRequest.GetProperty("path").GetString()!, "workspace compiler maps path and query binding");
Equal("${orderId}", boundRequest.GetProperty("headers").GetProperty("correlationId").GetString()!, "workspace compiler maps header binding");
Equal("approved", boundRequest.GetProperty("body").GetProperty("note").GetString()!, "workspace compiler maps body field");
Throws<InvalidDataException>(() => workspaceStore.SaveAsync(bindingWorkspace with { Bindings = [new ApiBuilderBinding("orderId", "Tạo đơn", "path:id")] }, null, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects binding into earlier-or-same step");
Throws<InvalidDataException>(() => workspaceStore.SaveAsync(bindingWorkspace with { Bindings = [new ApiBuilderBinding("orderId", "Xem đơn", "missing")] }, null, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects missing binding target");
Throws<InvalidDataException>(() => workspaceStore.SaveAsync(bindingWorkspace with { Steps = [bindingWorkspace.Steps[0], bindingWorkspace.Steps[1] with { RequestFields = [new ApiBuilderField("id", "$.path.id", "int", "", "path:id")] }] }, null, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects incompatible binding type");
Throws<InvalidDataException>(() => workspaceStore.SaveAsync(bindingWorkspace with { Steps = [bindingWorkspace.Steps[0], bindingWorkspace.Steps[1] with { RequestFields = [new ApiBuilderField("authorization", "$.header.authorization", "string", "", "header:authorization", "header", true)] }] }, null, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects credential binding target");
Throws<InvalidDataException>(() => workspaceStore.SaveAsync(bindingWorkspace with { Steps = [bindingWorkspace.Steps[0], bindingWorkspace.Steps[1] with { ContractFingerprint = "contract-v2" }] }, null, CancellationToken.None).GetAwaiter().GetResult(), "workspace rejects contract drift");
string workspaceFile = Path.Combine(workspaceArtifacts, "api-builder", "sample-service", workspace.Id, "workspace.json");
File.SetLastWriteTimeUtc(workspaceFile, DateTime.UtcNow.AddDays(-15));
Equal("1", workspaceStore.DeleteExpiredWorkspaces(DateTimeOffset.UtcNow).ToString(), "workspace removes expired draft");
Equal("0", workspaceStore.DeleteExpiredWorkspaces(DateTimeOffset.UtcNow).ToString(), "workspace keeps no deleted draft");
ApiBuilderWorkspace concurrentWorkspace = await workspaceStore.CreateAsync("sample-service", "tester", CancellationToken.None);
var secondWorkspaceStore = new ApiBuilderWorkspaceStore(workspaceArtifacts);
Task<(bool Saved, Exception? Error)> apiSaveOne = CaptureSave(() => workspaceStore.SaveAsync(concurrentWorkspace, concurrentWorkspace.Revision, CancellationToken.None));
Task<(bool Saved, Exception? Error)> apiSaveTwo = CaptureSave(() => secondWorkspaceStore.SaveAsync(concurrentWorkspace, concurrentWorkspace.Revision, CancellationToken.None));
(bool Saved, Exception? Error)[] apiSaves = await Task.WhenAll(apiSaveOne, apiSaveTwo);
Equal("1", apiSaves.Count(result => result.Saved).ToString(), "API Builder concurrent save allows one revision winner");
Equal("1", apiSaves.Count(result => result.Error is ApiBuilderWorkspaceConflictException).ToString(), "API Builder concurrent save reports revision conflict");
_ = await workspaceStore.LoadAsync("sample-service", concurrentWorkspace.Id, CancellationToken.None);

var persistence = new WorkspacePersistence();
string independentRoot = Path.Combine(Path.GetTempPath(), $"toolqc-workspace-lock-{Guid.NewGuid():N}");
Directory.CreateDirectory(independentRoot);
string firstPath = Path.Combine(independentRoot, "first.json");
string secondPath = Path.Combine(independentRoot, "second.json");
var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
Task firstLock = persistence.WithWorkspaceLockAsync(firstPath, async _ =>
{
    firstEntered.SetResult();
    await Task.Delay(500, CancellationToken.None);
    return 0;
}, CancellationToken.None);
await firstEntered.Task;
Task secondLock = persistence.WithWorkspaceLockAsync(secondPath, _ => Task.FromResult(0), CancellationToken.None);
Equal("true", secondLock.IsCompleted.ToString().ToLowerInvariant(), "different workspaces do not share a critical section");
await Task.WhenAll(firstLock, secondLock);
Directory.Delete(independentRoot, true);

string unitXArtifacts = Path.Combine(Path.GetTempPath(), $"toolqc-unitx-{Guid.NewGuid():N}");
var unitXStore = new UnitXWorkspaceStore(unitXArtifacts);
UnitXWorkspace unitXWorkspace = await unitXStore.CreateAsync("sample-service", CancellationToken.None);
Task<(bool Saved, Exception? Error)> unitXSaveOne = CaptureSave(() => unitXStore.SaveAsync(unitXWorkspace, unitXWorkspace.Revision, CancellationToken.None));
Task<(bool Saved, Exception? Error)> unitXSaveTwo = CaptureSave(() => unitXStore.SaveAsync(unitXWorkspace, unitXWorkspace.Revision, CancellationToken.None));
(bool Saved, Exception? Error)[] unitXSaves = await Task.WhenAll(unitXSaveOne, unitXSaveTwo);
Equal("1", unitXSaves.Count(result => result.Saved).ToString(), "UnitX concurrent save allows one revision winner");
Equal("1", unitXSaves.Count(result => result.Error is ApiBuilderWorkspaceConflictException).ToString(), "UnitX concurrent save reports revision conflict");
_ = await unitXStore.LoadAsync("sample-service", unitXWorkspace.Id, CancellationToken.None);
Directory.Delete(unitXArtifacts, true);
Directory.Delete(workspaceArtifacts, true);

string contractProjectRoot = Path.Combine(Path.GetTempPath(), $"toolqc-api-builder-project-{Guid.NewGuid():N}");
Directory.CreateDirectory(Path.Combine(contractProjectRoot, "openapi"));
Directory.CreateDirectory(Path.Combine(contractProjectRoot, "source"));
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"openapi/openapi.json","sourcePath":"source"}}""");
File.WriteAllText(Path.Combine(contractProjectRoot, "openapi", "openapi.json"), openApiFixture);
ApiBuilderProjectConfiguration contractConfiguration = ApiBuilderProjectConfiguration.Load(contractProjectRoot);
Equal("openapi/openapi.json", contractConfiguration.OpenApiPath!, "API Builder reads project-relative OpenAPI configuration");
Equal("source", contractConfiguration.SourcePath!, "API Builder reads project-relative source configuration");
Equal(Path.Combine(contractProjectRoot, "openapi", "openapi.json"), contractConfiguration.ResolveOpenApiPath()!, "API Builder resolves OpenAPI inside project");
Equal(Path.Combine(contractProjectRoot, "source"), contractConfiguration.ResolveSourcePath()!, "API Builder resolves source inside project");
string localSourceRoot = Path.Combine(contractProjectRoot, "local-source");
Directory.CreateDirectory(localSourceRoot);
Directory.CreateDirectory(Path.Combine(localSourceRoot, "src", "Web"));
File.WriteAllText(Path.Combine(localSourceRoot, "src", "Web", "Web.csproj"), "<Project />");
Equal("true", ApiBuilderProjectConfiguration.IsDotNetSource(localSourceRoot).ToString().ToLowerInvariant(), "API Builder detects nested .NET source project");
ApiBuilderProjectConfiguration.SaveLocalSourcePath(contractProjectRoot, localSourceRoot);
ApiBuilderProjectConfiguration localConfiguration = ApiBuilderProjectConfiguration.Load(contractProjectRoot);
Equal(localSourceRoot, localConfiguration.ResolveLocalSourcePath()!, "API Builder reads local source override");
Directory.CreateDirectory(Path.Combine(localSourceRoot, "node_modules", "ignored"));
Directory.CreateDirectory(Path.Combine(localSourceRoot, "contracts"));
File.WriteAllText(Path.Combine(localSourceRoot, "contracts", "openapi.json"), openApiFixture);
File.WriteAllText(Path.Combine(localSourceRoot, "node_modules", "ignored", "openapi.json"), openApiFixture);
Equal(Path.Combine(localSourceRoot, "contracts", "openapi.json"), ApiBuilderProjectConfiguration.FindOpenApiCandidates(localSourceRoot).Single(), "API Builder discovers allowed local OpenAPI candidate");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.SaveLocalSourcePath(contractProjectRoot, "local-source"), "API Builder rejects relative local source override");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.local.json"), "{");
Equal(string.Empty, ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveLocalSourcePath() ?? string.Empty, "API Builder ignores malformed local override");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.local.json"), """{"apiBuilder":{"localSourcePath":"https://example.invalid/source"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveLocalSourcePath(), "API Builder rejects remote local source override");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.local.json"), """{"apiBuilder":{"localSourcePath":"\\\\server\\share"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveLocalSourcePath(), "API Builder rejects UNC local source override");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"../outside.json"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects project traversal");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"https://example.invalid/openapi.json"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects remote OpenAPI URL");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":".env"}}""");
File.WriteAllText(Path.Combine(contractProjectRoot, ".env"), "secret=value");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects environment file");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"C:\\outside.json"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects rooted OpenAPI path");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"missing.json"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects missing OpenAPI file");
File.WriteAllText(Path.Combine(contractProjectRoot, "project.json"), """{"name":"contract-fixture","apiBuilder":{"openApiPath":"openapi","sourcePath":"openapi/openapi.json"}}""");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveOpenApiPath(), "API Builder rejects OpenAPI directory");
Throws<InvalidDataException>(() => ApiBuilderProjectConfiguration.Load(contractProjectRoot).ResolveSourcePath(), "API Builder rejects source file");
Directory.Delete(contractProjectRoot, true);

Console.WriteLine("Framework tests passed: 80");
return 0;

static StepSpec Step(string? method, string? path, DatabaseRequestSpec? database, MqttRequestSpec? mqtt)
    => new("test", null, null, new(method, path, null, null, null, mqtt, database), null, null, null, null, null);
static void Equal(string expected, string actual, string name)
{
    if (!string.Equals(expected, actual, StringComparison.Ordinal))
        throw new InvalidOperationException($"{name}: expected '{expected}', actual '{actual}'");
}

static async Task<(bool Saved, Exception? Error)> CaptureSave(Func<Task> save)
{
    try
    {
        await save();
        return (true, null);
    }
    catch (Exception error)
    {
        return (false, error);
    }
}

static void Throws<TException>(Action action, string name) where TException : Exception
{
    try
    {
        action();
    }
    catch (TException)
    {
        return;
    }

    throw new InvalidOperationException($"{name}: expected {typeof(TException).Name}.");
}
