using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using AutoTest.Web;

namespace AutoTest.FrameworkTests;

/// <summary>
/// Verifies end-to-end toolqc CLI commands, JSON output contracts, exit codes, and secret redaction.
/// Logic: Invokes the built AutoTest.Runner process against isolated temp workspaces and a loopback HTTP server.
/// Warning: Never touches repository testcases or real network hosts.
/// </summary>
public static class CliCommandTests
{
    public static async Task RunAsync(string repositoryRoot)
    {
        string runnerDll = ResolveRunnerDll(repositoryRoot);
        string tempRoot = Path.Combine(Path.GetTempPath(), $"toolqc-cli-tests-{Guid.NewGuid():N}");
        string isolatedUserConfig = Path.Combine(tempRoot, "user-toolqc");
        Directory.CreateDirectory(tempRoot);
        string? previousUserConfig = Environment.GetEnvironmentVariable(AutoTest.Core.UserToolQcConfig.ConfigDirectoryEnvVar);
        Environment.SetEnvironmentVariable(AutoTest.Core.UserToolQcConfig.ConfigDirectoryEnvVar, isolatedUserConfig);
        try
        {
            await TestInitListAndPreflightAsync(runnerDll, tempRoot);
            await TestRunJsonSummaryAndSecretRedactionAsync(runnerDll, tempRoot);
            await TestSafetyGuardsAndLegacyCompatibilityAsync(runnerDll, tempRoot, repositoryRoot);
            await TestStubAndScanMessagesCommandsAsync(runnerDll, tempRoot);
            await TestGitCleanConfigDoctorAndQuickRunAsync(runnerDll, tempRoot);
            await TestBugHuntingWatchdogFuzzSecurityAndRaceAsync(runnerDll, tempRoot);
            await TestEnvAndSeedCliAsync(runnerDll, tempRoot);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AutoTest.Core.UserToolQcConfig.ConfigDirectoryEnvVar, previousUserConfig);
            if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
        }
    }

    private static async Task TestInitListAndPreflightAsync(string runnerDll, string root)
    {
        string serviceRepo = Path.Combine(root, "orders-repo");
        string nestedDir = Path.Combine(serviceRepo, "src", "Api");
        Directory.CreateDirectory(Path.Combine(serviceRepo, ".git"));
        Directory.CreateDirectory(nestedDir);

        ProcessExecutionResult initResult = await RunCliAsync(runnerDll, serviceRepo, ["init", "--name", "demo-api", "--shared", "--json"]);
        Equal("0", initResult.ExitCode.ToString(), "cli init exits 0");
        using (JsonDocument initDoc = JsonDocument.Parse(initResult.StandardOutput))
            Equal("demo-api", initDoc.RootElement.GetProperty("project").GetString()!, "cli init JSON reports project name");

        // Second init without --force must exit 2 and keep edited project.json intact.
        string projectFile = Path.Combine(serviceRepo, "toolqc", "project.json");
        string markerContent = File.ReadAllText(projectFile).Replace("api.example.com", "keep-me.example.com", StringComparison.Ordinal);
        File.WriteAllText(projectFile, markerContent);

        ProcessExecutionResult dupInit = await RunCliAsync(runnerDll, serviceRepo, ["init", "--shared", "--json"]);
        Equal("2", dupInit.ExitCode.ToString(), "cli init without --force exits 2");
        Equal("true", File.ReadAllText(projectFile).Contains("keep-me.example.com", StringComparison.Ordinal).ToString().ToLowerInvariant(), "cli init without --force preserves existing project.json");

        ProcessExecutionResult forcedInit = await RunCliAsync(runnerDll, serviceRepo, ["init", "--name", "demo-api", "--shared", "--force", "--json"]);
        Equal("0", forcedInit.ExitCode.ToString(), "cli init with --force exits 0");

        // Nested directory auto-detects ./toolqc and validates preflight even before .env exists.
        ProcessExecutionResult preflightOk = await RunCliAsync(runnerDll, nestedDir, ["preflight", "--json"]);
        Equal("0", preflightOk.ExitCode.ToString(), "cli preflight --json from nested dir exits 0");
        using (JsonDocument preflightDoc = JsonDocument.Parse(preflightOk.StandardOutput))
        {
            Equal("true", preflightDoc.RootElement.GetProperty("passed").GetBoolean().ToString().ToLowerInvariant(), "cli preflight JSON passed=true");
            Equal("0", preflightDoc.RootElement.GetProperty("issueCount").GetInt32().ToString(), "cli preflight JSON issueCount=0");
        }

        // List command returns structured JSON filtered by tag.
        ProcessExecutionResult listResult = await RunCliAsync(runnerDll, nestedDir, ["list", "--tags", "smoke", "--json"]);
        Equal("0", listResult.ExitCode.ToString(), "cli list --json exits 0");
        using (JsonDocument listDoc = JsonDocument.Parse(listResult.StandardOutput))
        {
            Equal("1", listDoc.RootElement.GetProperty("total").GetInt32().ToString(), "cli list JSON total=1");
            Equal("system.health-smoke", listDoc.RootElement.GetProperty("cases")[0].GetProperty("id").GetString()!, "cli list JSON returns smoke case id");
        }

        // Remove coverage manifest to verify exit code 3 and structured issues.
        string smokePath = Path.Combine(serviceRepo, "toolqc", "testcases", "smoke.json");
        File.WriteAllText(smokePath, """
            {
              "schemaVersion": 2,
              "project": "demo-api",
              "cases": [
                {
                  "id": "broken.case",
                  "name": "Testcase 1: Thiếu coverage",
                  "tags": ["smoke"],
                  "destructive": false,
                  "steps": [
                    {
                      "name": "Gọi health",
                      "request": { "method": "GET", "path": "/health" },
                      "expect": { "status": 200 }
                    }
                  ]
                }
              ]
            }
            """);
        ProcessExecutionResult preflightFail = await RunCliAsync(runnerDll, nestedDir, ["preflight", "--json"]);
        Equal("3", preflightFail.ExitCode.ToString(), "cli preflight with invalid schema-v2 exits 3");
        using JsonDocument preflightFailDoc = JsonDocument.Parse(preflightFail.StandardOutput);
        Equal("false", preflightFailDoc.RootElement.GetProperty("passed").GetBoolean().ToString().ToLowerInvariant(), "cli preflight fail JSON passed=false");
        Equal("true", (preflightFailDoc.RootElement.GetProperty("issueCount").GetInt32() > 0).ToString().ToLowerInvariant(), "cli preflight fail JSON includes issues");
    }

    private static async Task TestRunJsonSummaryAndSecretRedactionAsync(string runnerDll, string root)
    {
        int port = ReserveLoopbackPort();
        using HttpListener listener = new();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using CancellationTokenSource serverCts = new();
        Task serverTask = ServeMockApiAsync(listener, serverCts.Token);

        try
        {
            string serviceRepo = Path.Combine(root, "run-repo");
            Directory.CreateDirectory(Path.Combine(serviceRepo, ".git"));
            ProcessExecutionResult init = await RunCliAsync(runnerDll, serviceRepo, ["init", "--name", "run-demo", "--shared"]);
            Equal("0", init.ExitCode.ToString(), "run-demo init succeeds");

            string wsDir = Path.Combine(serviceRepo, "toolqc");
            File.WriteAllText(Path.Combine(wsDir, ".env"), $"""
                TEST_ENV=local
                API_BASE_URL=http://127.0.0.1:{port}
                AUTH_TOKEN=super-secret-xyz-999
                ALLOW_PRODUCTION=false
                ALLOW_DESTRUCTIVE_TESTS=false
                """);

            File.WriteAllText(Path.Combine(wsDir, "testcases", "smoke.json"), """
                {
                  "schemaVersion": 2,
                  "project": "run-demo",
                  "cases": [
                    {
                      "id": "demo.pass",
                      "name": "Testcase 1: Kiểm tra health thành công",
                      "tags": ["pass-only", "mixed"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Gọi health thành công",
                          "request": { "method": "GET", "path": "/health" },
                          "expect": { "status": 200 }
                        }
                      ],
                      "cleanup": [
                        {
                          "name": "Dọn dữ liệu mẫu",
                          "request": { "method": "DELETE", "path": "/noop" }
                        }
                      ],
                      "coverage": {
                        "sourceVerification": { "files": ["health.cs"], "verifiedAt": "2026-01-01T00:00:00Z", "contractVersion": "v1" },
                        "contract": { "status": "covered", "evidenceSteps": ["Gọi health thành công"] },
                        "validation": { "status": "covered", "evidenceSteps": ["Gọi health thành công"] },
                        "authentication": { "status": "notApplicable", "reason": "public" },
                        "scope": { "status": "notApplicable", "reason": "none" },
                        "integrity": { "status": "notApplicable", "reason": "readonly" },
                        "lifecycle": { "status": "notApplicable", "reason": "stateless" },
                        "concurrency": { "status": "notApplicable", "reason": "none" },
                        "reporting": { "status": "covered", "evidenceSteps": ["Gọi health thành công"] }
                      }
                    },
                    {
                      "id": "demo.fail-secret",
                      "name": "Testcase 2: Kiểm tra che giấu bí mật khi thất bại",
                      "tags": ["mixed"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Gọi endpoint trả lỗi có chứa bí mật",
                          "request": { "method": "GET", "path": "/fail-echo" },
                          "expect": { "status": 200, "json": { "$.status": { "equals": "ok" } } }
                        }
                      ],
                      "coverage": {
                        "sourceVerification": { "files": ["fail.cs"], "verifiedAt": "2026-01-01T00:00:00Z", "contractVersion": "v1" },
                        "contract": { "status": "covered", "evidenceSteps": ["Gọi endpoint trả lỗi có chứa bí mật"] },
                        "validation": { "status": "covered", "evidenceSteps": ["Gọi endpoint trả lỗi có chứa bí mật"] },
                        "authentication": { "status": "notApplicable", "reason": "public" },
                        "scope": { "status": "notApplicable", "reason": "none" },
                        "integrity": { "status": "notApplicable", "reason": "readonly" },
                        "lifecycle": { "status": "notApplicable", "reason": "stateless" },
                        "concurrency": { "status": "notApplicable", "reason": "none" },
                        "reporting": { "status": "covered", "evidenceSteps": ["Gọi endpoint trả lỗi có chứa bí mật"] }
                      }
                    }
                  ]
                }
                """);

            // PASS case: cleanup skip message MUST NOT leak into stdout JSON.
            ProcessExecutionResult passRun = await RunCliAsync(runnerDll, serviceRepo, ["run", "--tags", "pass-only", "--json-summary"]);
            Equal("0", passRun.ExitCode.ToString(), "cli run --json-summary pass exits 0");
            Equal("false", passRun.StandardOutput.Contains("[GIỮ DỮ LIỆU]", StringComparison.Ordinal).ToString().ToLowerInvariant(), "cli run --json-summary keeps stdout pure JSON without cleanup notice");
            using (JsonDocument passDoc = JsonDocument.Parse(passRun.StandardOutput))
            {
                Equal("1", passDoc.RootElement.GetProperty("summary").GetProperty("passed").GetInt32().ToString(), "pass JSON summary passed=1");
                string htmlPath = passDoc.RootElement.GetProperty("reports").GetProperty("html").GetString()!;
                string junitPath = passDoc.RootElement.GetProperty("reports").GetProperty("junit").GetString()!;
                Equal("true", htmlPath.StartsWith(Path.Combine(wsDir, ".artifacts", "test-runs"), StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant(), "HTML report written inside workspace .artifacts");
                Equal("true", File.Exists(htmlPath).ToString().ToLowerInvariant(), "HTML report file exists");
                Equal("true", File.Exists(junitPath).ToString().ToLowerInvariant(), "JUnit report file exists");
            }

            // FAIL case: exit 1, pure JSON, secret redacted everywhere.
            ProcessExecutionResult failRun = await RunCliAsync(runnerDll, serviceRepo, ["run", "--tags", "mixed", "--json-summary"]);
            Equal("1", failRun.ExitCode.ToString(), "cli run --json-summary with failure exits 1");
            Equal("false", failRun.StandardOutput.Contains("super-secret-xyz-999", StringComparison.Ordinal).ToString().ToLowerInvariant(), "cli run --json-summary redacts secret from stdout JSON");
            using JsonDocument failDoc = JsonDocument.Parse(failRun.StandardOutput);
            Equal("1", failDoc.RootElement.GetProperty("summary").GetProperty("passed").GetInt32().ToString(), "mixed JSON summary passed=1");
            Equal("1", failDoc.RootElement.GetProperty("summary").GetProperty("failed").GetInt32().ToString(), "mixed JSON summary failed=1");
            Equal("demo.fail-secret", failDoc.RootElement.GetProperty("failures")[0].GetProperty("caseId").GetString()!, "mixed JSON summary identifies failed case");
        }
        finally
        {
            serverCts.Cancel();
            listener.Stop();
            try { await serverTask; } catch { }
        }
    }

    private static async Task TestSafetyGuardsAndLegacyCompatibilityAsync(string runnerDll, string root, string repositoryRoot)
    {
        string guardRepo = Path.Combine(root, "guard-repo");
        Directory.CreateDirectory(Path.Combine(guardRepo, ".git"));
        ProcessExecutionResult init = await RunCliAsync(runnerDll, guardRepo, ["init", "--name", "guard-demo", "--shared"]);
        Equal("0", init.ExitCode.ToString(), "guard-demo init succeeds");

        string wsDir = Path.Combine(guardRepo, "toolqc");
        File.WriteAllText(Path.Combine(wsDir, ".env"), """
            TEST_ENV=local
            API_BASE_URL=http://127.0.0.1:59999
            ALLOW_PRODUCTION=false
            ALLOW_DESTRUCTIVE_TESTS=false
            """);
        File.WriteAllText(Path.Combine(wsDir, "testcases", "smoke.json"), """
            {
              "schemaVersion": 2,
              "project": "guard-demo",
              "cases": [
                {
                  "id": "guard.destructive",
                  "name": "Testcase 1: Kiểm tra chặn destructive",
                  "tags": ["guard"],
                  "destructive": true,
                  "steps": [
                    {
                      "name": "Gọi POST tạo dữ liệu",
                      "request": { "method": "POST", "path": "/items", "body": { "x": 1 } },
                      "expect": { "status": 201, "json": { "$.id": { "exists": true } } }
                    }
                  ],
                  "coverage": {
                    "sourceVerification": { "files": ["items.cs"], "verifiedAt": "2026-01-01T00:00:00Z", "contractVersion": "v1" },
                    "contract": { "status": "covered", "evidenceSteps": ["Gọi POST tạo dữ liệu"] },
                    "validation": { "status": "covered", "evidenceSteps": ["Gọi POST tạo dữ liệu"] },
                    "authentication": { "status": "notApplicable", "reason": "none" },
                    "scope": { "status": "notApplicable", "reason": "none" },
                    "integrity": { "status": "covered", "evidenceSteps": ["Gọi POST tạo dữ liệu"] },
                    "lifecycle": { "status": "notApplicable", "reason": "none" },
                    "concurrency": { "status": "notApplicable", "reason": "none" },
                    "reporting": { "status": "covered", "evidenceSteps": ["Gọi POST tạo dữ liệu"] }
                  }
                }
              ]
            }
            """);

        ProcessExecutionResult blocked = await RunCliAsync(runnerDll, guardRepo, ["run", "--tags", "guard", "--json-summary"]);
        Equal("1", blocked.ExitCode.ToString(), "destructive case blocked by guard exits 1");
        using (JsonDocument doc = JsonDocument.Parse(blocked.StandardOutput))
            Equal("true", doc.RootElement.GetProperty("failures")[0].GetProperty("error").GetString()!.Contains("ALLOW_DESTRUCTIVE_TESTS", StringComparison.Ordinal).ToString().ToLowerInvariant(), "destructive guard reports ALLOW_DESTRUCTIVE_TESTS");

        ProcessExecutionResult traversal = await RunCliAsync(runnerDll, guardRepo, ["preflight", "--testcase-directory", "../../outside", "--json"]);
        Equal("2", traversal.ExitCode.ToString(), "outside --testcase-directory exits 2");

        // Legacy flag-only syntax remains compatible from tool repo root.
        ProcessExecutionResult legacy = await RunCliAsync(runnerDll, repositoryRoot, ["--project", "project-template", "--preflight-only"]);
        Equal("0", legacy.ExitCode.ToString(), "legacy --project project-template --preflight-only exits 0");
    }

    private static async Task TestStubAndScanMessagesCommandsAsync(string runnerDll, string root)
    {
        string svcRepo = Path.Combine(root, "stub-scan-repo");
        string srcDir = Path.Combine(svcRepo, "src");
        Directory.CreateDirectory(Path.Combine(svcRepo, ".git"));
        Directory.CreateDirectory(srcDir);

        ProcessExecutionResult init = await RunCliAsync(runnerDll, svcRepo, ["init", "--name", "stub-demo", "--shared"]);
        Equal("0", init.ExitCode.ToString(), "stub-demo init succeeds");

        string wsDir = Path.Combine(svcRepo, "toolqc");
        string integrationDir = Path.Combine(wsDir, "integrations", "payment-webhook");
        Directory.CreateDirectory(integrationDir);
        int stubPort = ReserveLoopbackPort();
        File.WriteAllText(Path.Combine(integrationDir, "integration.json"), $$"""
            {
              "name": "payment-webhook",
              "transport": "http",
              "url": "http://127.0.0.1:{{stubPort}}",
              "routes": [
                {
                  "method": "POST",
                  "path": "/callback",
                  "status": 200,
                  "name": "callback-ok",
                  "response": { "received": true }
                }
              ]
            }
            """);

        ProcessExecutionResult stubList = await RunCliAsync(runnerDll, svcRepo, ["stub", "list", "--json"]);
        Equal("0", stubList.ExitCode.ToString(), "cli stub list --json exits 0");
        using (JsonDocument listDoc = JsonDocument.Parse(stubList.StandardOutput))
            Equal("payment-webhook", listDoc.RootElement.GetProperty("integrations")[0].GetString()!, "cli stub list returns integration name");

        ProcessExecutionResult stubStart = await RunCliAsync(runnerDll, svcRepo, ["stub", "start", "payment-webhook", "--background", "--json"]);
        Equal("0", stubStart.ExitCode.ToString(), "cli stub start --background --json exits 0");

        try
        {
            ProcessExecutionResult? statusResult = null;
            for (int attempt = 0; attempt < 25; attempt++)
            {
                statusResult = await RunCliAsync(runnerDll, svcRepo, ["stub", "status", "payment-webhook", "--json"]);
                if (statusResult.ExitCode == 0) break;
                await Task.Delay(200);
            }
            Equal("0", statusResult!.ExitCode.ToString(), "cli stub status succeeds once host is up");
            using (JsonDocument statusDoc = JsonDocument.Parse(statusResult.StandardOutput))
                Equal("payment-webhook", statusDoc.RootElement.GetProperty("integration").GetString()!, "cli stub status reports integration name");

            ProcessExecutionResult inspectResult = await RunCliAsync(runnerDll, svcRepo, ["stub", "inspect", "payment-webhook", "--json"]);
            Equal("0", inspectResult.ExitCode.ToString(), "cli stub inspect exits 0");
        }
        finally
        {
            ProcessExecutionResult stopResult = await RunCliAsync(runnerDll, svcRepo, ["stub", "stop", "payment-webhook", "--json"]);
            Equal("0", stopResult.ExitCode.ToString(), $"cli stub stop exits 0 (out={stopResult.StandardOutput}; err={stopResult.StandardError})");
        }

        // Scan messages from backend source using auto-detected ./toolqc catalogue.
        File.WriteAllText(Path.Combine(srcDir, "OrdersController.cs"), """
            public class OrdersController
            {
                public string NotFoundMessage() => "Mes.Orders.NotFound";
            }
            """);
        ProcessExecutionResult scanResult = await RunCliAsync(runnerDll, svcRepo, ["scan-messages", "--source", srcDir, "--json"]);
        Equal("0", scanResult.ExitCode.ToString(), "cli scan-messages --json exits 0");
        using JsonDocument scanDoc = JsonDocument.Parse(scanResult.StandardOutput);
        Equal("1", scanDoc.RootElement.GetProperty("messageCount").GetInt32().ToString(), "cli scan-messages finds 1 message key");
        string excelPath = scanDoc.RootElement.GetProperty("reportPath").GetString()!;
        Equal("true", File.Exists(excelPath).ToString().ToLowerInvariant(), "cli scan-messages writes Excel workbook");
    }

    private static async Task TestGitCleanConfigDoctorAndQuickRunAsync(string runnerDll, string root)
    {
        int port = ReserveLoopbackPort();
        using HttpListener listener = new();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using CancellationTokenSource serverCts = new();
        Task serverTask = ServeMockApiAsync(listener, serverCts.Token);

        try
        {
            string repo = Path.Combine(root, "dx-clean-repo");
            Directory.CreateDirectory(Path.Combine(repo, ".git"));

            // 1. Default `init` keeps repo Git-clean (no ./toolqc folder inside repo).
            ProcessExecutionResult init = await RunCliAsync(runnerDll, repo, ["init", "--name", "dx-clean", "--json"]);
            Equal("0", init.ExitCode.ToString(), "git-clean init exits 0");
            Equal("false", Directory.Exists(Path.Combine(repo, "toolqc")).ToString().ToLowerInvariant(), "git-clean init creates nothing inside repo");
            string workspaceDir;
            using (JsonDocument initDoc = JsonDocument.Parse(init.StandardOutput))
            {
                Equal("false", initDoc.RootElement.GetProperty("sharedInRepo").GetBoolean().ToString().ToLowerInvariant(), "git-clean init reports sharedInRepo=false");
                workspaceDir = initDoc.RootElement.GetProperty("workspace").GetString()!;
            }

            // 2. `toolqc config` sets/gets/masks/unsets global config cleanly.
            Equal("0", (await RunCliAsync(runnerDll, repo, ["config", "set", "default_env", "local"])).ExitCode.ToString(), "config set default_env exits 0");
            Equal("0", (await RunCliAsync(runnerDll, repo, ["config", "set", "MY_API_SECRET", "top-secret-1234"])).ExitCode.ToString(), "config set secret exits 0");
            ProcessExecutionResult listCfg = await RunCliAsync(runnerDll, repo, ["config", "list", "--json"]);
            Equal("0", listCfg.ExitCode.ToString(), "config list --json exits 0");
            Equal("false", listCfg.StandardOutput.Contains("top-secret-1234", StringComparison.Ordinal).ToString().ToLowerInvariant(), "config list masks sensitive key");

            // 3. `toolqc doctor` checks workspace + live URL cleanly.
            ProcessExecutionResult doctor = await RunCliAsync(runnerDll, repo, ["doctor", "--url", $"http://127.0.0.1:{port}", "--json"]);
            Equal("0", doctor.ExitCode.ToString(), "doctor with --url exits 0");
            using (JsonDocument doc = JsonDocument.Parse(doctor.StandardOutput))
                Equal("true", doc.RootElement.GetProperty("healthy").GetBoolean().ToString().ToLowerInvariant(), "doctor reports healthy=true");

            // 4. Quick `toolqc run --url ...` succeeds WITHOUT .env and WITHOUT strict coverage manifest,
            //    while `--strict` still enforces complete coverage (exit 3).
            File.WriteAllText(Path.Combine(workspaceDir, "testcases", "smoke.json"), """
                {
                  "schemaVersion": 2,
                  "project": "dx-clean",
                  "cases": [
                    {
                      "id": "quick.health",
                      "name": "Testcase 1: Chạy nhanh không cần .env hay coverage",
                      "tags": ["smoke"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Gọi health nhanh",
                          "request": { "method": "GET", "path": "/health" },
                          "expect": { "status": 200 }
                        }
                      ]
                    }
                  ]
                }
                """);

            ProcessExecutionResult quickRun = await RunCliAsync(runnerDll, repo, ["run", "--url", $"http://127.0.0.1:{port}", "--json-summary"]);
            Equal("0", quickRun.ExitCode.ToString(), "quick run --url without .env or coverage exits 0");

            ProcessExecutionResult strictRun = await RunCliAsync(runnerDll, repo, ["run", "--url", $"http://127.0.0.1:{port}", "--strict", "--json-summary"]);
            Equal("3", strictRun.ExitCode.ToString(), "run --strict without coverage exits 3");
        }
        finally
        {
            serverCts.Cancel();
            listener.Stop();
            try { await serverTask; } catch { }
        }
    }

    private static async Task TestBugHuntingWatchdogFuzzSecurityAndRaceAsync(string runnerDll, string root)
    {
        int port = ReserveLoopbackPort();
        using HttpListener listener = new();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        using CancellationTokenSource serverCts = new();
        int raceCounter = 0;
        int raceAllowed = 1;
        Task serverTask = Task.Run(async () =>
        {
            while (!serverCts.Token.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync().WaitAsync(serverCts.Token); }
                catch { break; }

                string path = ctx.Request.Url?.AbsolutePath ?? "/";
                string reqBody;
                using (StreamReader reader = new(ctx.Request.InputStream, Encoding.UTF8))
                    reqBody = await reader.ReadToEndAsync();

                int status = 200;
                string resp = """{"ok":true}""";
                if (path == "/leak")
                {
                    resp = """{"user":"alice","passwordHash":"$2a$10$leakedhash"}""";
                }
                else if (path == "/orders")
                {
                    if (reqBody.Contains("-1", StringComparison.Ordinal))
                    {
                        status = 500;
                        resp = """{"error":"unhandled negative amount"}""";
                    }
                    else if (reqBody.Contains("\"isAdmin\":true", StringComparison.OrdinalIgnoreCase))
                    {
                        status = 201;
                        resp = """{"id":1,"status":"created","isAdmin":true}""";
                    }
                    else
                    {
                        status = 201;
                        resp = """{"id":1,"status":"created"}""";
                    }
                }
                else if (path == "/private/doc")
                {
                    // Vulnerable: accepts missing/alt token with 200 OK.
                    status = 200;
                    resp = """{"secret":"doc-content"}""";
                }
                else if (path == "/redeem")
                {
                    int hit = Interlocked.Increment(ref raceCounter);
                    status = hit <= raceAllowed ? 200 : 409;
                    resp = status == 200 ? """{"won":true}""" : """{"won":false}""";
                }

                byte[] bytes = Encoding.UTF8.GetBytes(resp);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json";
                await ctx.Response.OutputStream.WriteAsync(bytes, serverCts.Token);
                ctx.Response.Close();
            }
        });

        try
        {
            string repo = Path.Combine(root, "hunt-repo");
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            Equal("0", (await RunCliAsync(runnerDll, repo, ["init", "--name", "hunt-demo", "--json"])).ExitCode.ToString(), "hunt init exits 0");

            string wsDir = Path.Combine(root, "user-toolqc", "workspaces", "hunt-demo");
            File.WriteAllText(Path.Combine(wsDir, ".env"), $"""
                TEST_ENV=local
                API_BASE_URL=http://127.0.0.1:{port}
                AUTH_TOKEN=primary-token
                ALT_AUTH_TOKEN=other-user-token
                ALLOW_DESTRUCTIVE_TESTS=true
                """);

            File.WriteAllText(Path.Combine(wsDir, "testcases", "smoke.json"), """
                {
                  "schemaVersion": 2,
                  "project": "hunt-demo",
                  "cases": [
                    {
                      "id": "hunt.watchdog-leak",
                      "name": "Testcase 1: Watchdog bắt rò rỉ passwordHash",
                      "tags": ["watchdog"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Gọi API bị lộ trường nhạy cảm",
                          "request": { "method": "GET", "path": "/leak" },
                          "expect": { "status": 200 }
                        }
                      ]
                    },
                    {
                      "id": "hunt.fuzz-seed",
                      "name": "Testcase 2: Seed tạo đơn để fuzz",
                      "tags": ["fuzz-seed"],
                      "destructive": true,
                      "steps": [
                        {
                          "name": "Tạo đơn hợp lệ",
                          "request": { "method": "POST", "path": "/orders", "body": { "amount": 10 } },
                          "expect": { "status": 201 }
                        }
                      ]
                    },
                    {
                      "id": "hunt.sec-seed",
                      "name": "Testcase 3: Seed endpoint có auth để kiểm BOLA",
                      "tags": ["sec-seed"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Đọc tài liệu riêng tư",
                          "auth": "user",
                          "authToken": "${env:AUTH_TOKEN}",
                          "request": { "method": "GET", "path": "/private/doc" },
                          "expect": { "status": 200 }
                        }
                      ]
                    },
                    {
                      "id": "hunt.race-redeem",
                      "name": "Testcase 4: Kiểm tra Race Condition với barrier",
                      "tags": ["race"],
                      "destructive": true,
                      "steps": [
                        {
                          "name": "Đổi quà đồng thời 6 luồng",
                          "parallelRequests": 6,
                          "useBarrier": true,
                          "minSuccessCount": 1,
                          "maxSuccessCount": 1,
                          "request": { "method": "POST", "path": "/redeem", "body": { "code": "GIFT1" } },
                          "expect": { "status": 200 }
                        }
                      ]
                    }
                  ]
                }
                """);

            // 1. ResponseHygieneWatchdog catches leaked passwordHash.
            ProcessExecutionResult watchdogRun = await RunCliAsync(runnerDll, repo, ["run", "--tags", "watchdog", "--json-summary"]);
            Equal("1", watchdogRun.ExitCode.ToString(), "watchdog leak exits 1");
            Equal("true", watchdogRun.StandardOutput.Contains("passwordHash", StringComparison.OrdinalIgnoreCase).ToString().ToLowerInvariant(), "watchdog reports leaked passwordHash");

            // 2. `toolqc fuzz` catches 500 crash from negative amount mutation.
            ProcessExecutionResult fuzzRun = await RunCliAsync(runnerDll, repo, ["fuzz", "--tags", "fuzz-seed", "--json"]);
            Equal("1", fuzzRun.ExitCode.ToString(), "fuzz detects 500 crash and exits 1");
            Equal("true", fuzzRun.StandardOutput.Contains("CRASH_5XX", StringComparison.Ordinal).ToString().ToLowerInvariant(), "fuzz reports CRASH_5XX");

            // 3. `toolqc audit-security` catches missing auth & BOLA/IDOR.
            ProcessExecutionResult secRun = await RunCliAsync(runnerDll, repo, ["audit-security", "--tags", "sec-seed", "--json"]);
            Equal("1", secRun.ExitCode.ToString(), "audit-security detects gaps and exits 1");
            Equal("true", secRun.StandardOutput.Contains("MISSING_AUTH", StringComparison.Ordinal).ToString().ToLowerInvariant(), "audit-security reports MISSING_AUTH");
            Equal("true", secRun.StandardOutput.Contains("POTENTIAL_BOLA_IDOR", StringComparison.Ordinal).ToString().ToLowerInvariant(), "audit-security reports POTENTIAL_BOLA_IDOR");

            // 4. Race Condition barrier passes when max 1 succeeds, and FAILS when 2 succeed!
            ProcessExecutionResult racePass = await RunCliAsync(runnerDll, repo, ["run", "--tags", "race", "--json-summary"]);
            Equal("0", racePass.ExitCode.ToString(), "race barrier with 1 winner passes");

            Interlocked.Exchange(ref raceCounter, 0);
            Interlocked.Exchange(ref raceAllowed, 2);
            ProcessExecutionResult raceFail = await RunCliAsync(runnerDll, repo, ["run", "--tags", "race", "--json-summary"]);
            Equal("1", raceFail.ExitCode.ToString(), "race barrier with 2 winners fails");
            Equal("true", raceFail.StandardOutput.Contains("[Race]", StringComparison.Ordinal).ToString().ToLowerInvariant(), "race failure reports [Race] invariant violation");

            // 5. Mass Assignment (`isAdmin: true`) is detected AND unresolved `${runtimeVar}` skips cleanly without crashing.
            File.WriteAllText(Path.Combine(wsDir, "testcases", "chained.json"), """
                {
                  "schemaVersion": 2,
                  "project": "hunt-demo",
                  "cases": [
                    {
                      "id": "hunt.mass_assign_and_chain",
                      "name": "Testcase 5: Mass assignment và biến runtime chưa resolve",
                      "tags": ["audit-edge"],
                      "destructive": false,
                      "steps": [
                        {
                          "name": "Tạo order có body",
                          "request": { "method": "POST", "path": "/orders", "body": { "amount": 10 } },
                          "expect": { "status": 201 }
                        },
                        {
                          "name": "Đọc order theo biến runtime",
                          "auth": "user",
                          "request": { "method": "GET", "path": "/orders/${runtimeOrderId}" },
                          "expect": { "status": 200 }
                        }
                      ]
                    }
                  ]
                }
                """);

            ProcessExecutionResult auditEdge = await RunCliAsync(runnerDll, repo, ["audit-security", "--tags", "audit-edge", "--json"]);
            Equal("1", auditEdge.ExitCode.ToString(), "audit-security detects isAdmin mass assignment without crashing on ${runtimeOrderId}");
            Equal("true", auditEdge.StandardOutput.Contains("POTENTIAL_MASS_ASSIGNMENT", StringComparison.Ordinal).ToString().ToLowerInvariant(), "audit-security detects boolean isAdmin mass assignment");
            Equal("true", auditEdge.StandardOutput.Contains("\"skippedUnresolved\": 1", StringComparison.Ordinal).ToString().ToLowerInvariant(), "audit-security reports skippedUnresolved=1 cleanly");

            // 6. Unified `toolqc hunt` runs E2E + Fuzz + SecurityAudit in a single command.
            ProcessExecutionResult unifiedHunt = await RunCliAsync(runnerDll, repo, ["hunt", "--tags", "fuzz-seed", "--sequential-chain", "--json-summary"]);
            Equal("1", unifiedHunt.ExitCode.ToString(), "unified toolqc hunt detects fuzz crash in consolidated run");
            using (JsonDocument huntDoc = JsonDocument.Parse(unifiedHunt.StandardOutput))
            {
                Equal("1", huntDoc.RootElement.GetProperty("e2e").GetProperty("passed").GetInt32().ToString(), "unified hunt ran e2e stage");
                Equal("true", (huntDoc.RootElement.GetProperty("fuzz").GetProperty("findingCount").GetInt32() > 0).ToString().ToLowerInvariant(), "unified hunt ran fuzz stage");
                Equal("1", huntDoc.RootElement.GetProperty("securityAudit").GetProperty("findingCount").GetInt32().ToString(), "unified hunt ran securityAudit stage and caught mass assignment");
            }
        }
        finally
        {
            serverCts.Cancel();
            listener.Stop();
            try { await serverTask; } catch { }
        }
    }

    private static async Task TestEnvAndSeedCliAsync(string runnerDll, string root)
    {
        string repo = Path.Combine(root, "env-seed-repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Equal("0", (await RunCliAsync(runnerDll, repo, ["init", "--name", "env-seed-demo", "--json"])).ExitCode.ToString(), "init for env/seed exits 0");

        string wsDir = Path.Combine(root, "user-toolqc", "workspaces", "env-seed-demo");
        Equal("true", File.Exists(Path.Combine(wsDir, "seed", "seed.sql")).ToString().ToLowerInvariant(), "init creates seed/seed.sql");

        ProcessExecutionResult setToken = await RunCliAsync(runnerDll, repo, ["env", "set", "AUTH_TOKEN", "super-secret-jwt-value", "--json"]);
        Equal("0", setToken.ExitCode.ToString(), "env set AUTH_TOKEN exits 0");
        Equal("false", setToken.StandardOutput.Contains("super-secret-jwt-value", StringComparison.Ordinal).ToString().ToLowerInvariant(), "env set never prints secret value");

        ProcessExecutionResult keysResult = await RunCliAsync(runnerDll, repo, ["env", "keys", "--json"]);
        Equal("0", keysResult.ExitCode.ToString(), "env keys exits 0");
        Equal("false", keysResult.StandardOutput.Contains("super-secret-jwt-value", StringComparison.Ordinal).ToString().ToLowerInvariant(), "env keys never prints secret value");
        Equal("true", keysResult.StandardOutput.Contains("\"key\": \"AUTH_TOKEN\"", StringComparison.Ordinal).ToString().ToLowerInvariant(), "env keys lists AUTH_TOKEN");

        ProcessExecutionResult badSeedPath = await RunCliAsync(runnerDll, repo, ["seed", "--file", "../outside.sql", "--json"]);
        Equal("2", badSeedPath.ExitCode.ToString(), "seed rejects path outside workspace");
    }

    private static async Task ServeMockApiAsync(HttpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().WaitAsync(ct);
            }
            catch
            {
                break;
            }

            string path = context.Request.Url?.AbsolutePath ?? "/";
            if (context.Request.HttpMethod.Equals("HEAD", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = 200;
            }
            else if (path.Equals("/health", StringComparison.OrdinalIgnoreCase))
            {
                byte[] body = Encoding.UTF8.GetBytes("""{"status":"ok"}""");
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(body, ct);
            }
            else
            {
                byte[] body = Encoding.UTF8.GetBytes("""{"error":"failure echoing super-secret-xyz-999"}""");
                context.Response.StatusCode = 500;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(body, ct);
            }
            context.Response.Close();
        }
    }

    private static int ReserveLoopbackPort()
    {
        using TcpListener tcp = new(IPAddress.Loopback, 0);
        tcp.Start();
        return ((IPEndPoint)tcp.LocalEndpoint).Port;
    }

    private static string ResolveRunnerDll(string repositoryRoot)
    {
        string release = Path.Combine(repositoryRoot, "runner", "AutoTest.Runner", "bin", "Release", "net8.0", "AutoTest.Runner.dll");
        if (File.Exists(release)) return release;
        string debug = Path.Combine(repositoryRoot, "runner", "AutoTest.Runner", "bin", "Debug", "net8.0", "AutoTest.Runner.dll");
        if (File.Exists(debug)) return debug;
        throw new FileNotFoundException("Không tìm thấy AutoTest.Runner.dll để chạy CliCommandTests.");
    }

    private static async Task<ProcessExecutionResult> RunCliAsync(string runnerDll, string workingDirectory, IReadOnlyList<string> arguments)
    {
        ProcessStartInfo startInfo = new("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        startInfo.Environment.Remove("TEST_TAGS");
        startInfo.Environment.Remove("ACTIVE_PROJECT");
        startInfo.Environment.Remove("TEST_RESULTS_DIR");
        startInfo.Environment.Remove("ALLOW_DESTRUCTIVE_TESTS");
        startInfo.Environment.Remove("API_BASE_URL");
        startInfo.Environment.Remove("TOOLQC_HOME");

        startInfo.ArgumentList.Add(runnerDll);
        foreach (string arg in arguments) startInfo.ArgumentList.Add(arg);

        using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(30));
        return await ProcessExecutor.RunAsync(startInfo, timeout.Token);
    }

    private static void Equal(string expected, string actual, string name)
    {
        if (!string.Equals(expected, actual, StringComparison.Ordinal))
            throw new InvalidOperationException($"{name}: expected '{expected}', actual '{actual}'");
    }
}
