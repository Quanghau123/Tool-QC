using System.Text;
using System.Text.RegularExpressions;

namespace AutoTest.Core;

public sealed record WorkspaceInitResult(
    string WorkspaceDirectory,
    string ProjectName,
    bool SharedInRepo,
    IReadOnlyList<string> CreatedFiles);

/// <summary>
/// Scaffolds a self-contained Tool-QC workspace from embedded starter templates.
/// Logic: Defaults to external ~/.toolqc/workspaces/&lt;project&gt; (Git-clean) and maps repo path; --shared places ./toolqc/ inside repo.
/// Warning: Refuses to overwrite an existing project.json unless force is explicitly true.
/// </summary>
public static partial class WorkspaceInitializer
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static WorkspaceInitResult Initialize(
        string targetDirectory,
        string? projectName = null,
        bool force = false,
        bool sharedInRepo = false)
    {
        if (string.IsNullOrWhiteSpace(targetDirectory))
            throw new InvalidDataException("Đường dẫn khởi tạo workspace không hợp lệ.");

        string normalizedTarget = Path.GetFullPath(targetDirectory)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        bool targetIsToolqcFolder = Path.GetFileName(normalizedTarget)
            .Equals(WorkspaceProjectResolver.DefaultWorkspaceFolderName, StringComparison.OrdinalIgnoreCase);

        string inferredParentName = targetIsToolqcFolder
            ? Path.GetFileName(Path.GetDirectoryName(normalizedTarget) ?? string.Empty)
            : Path.GetFileName(normalizedTarget);
        string resolvedProjectName = SanitizeProjectName(string.IsNullOrWhiteSpace(projectName) ? inferredParentName : projectName);

        bool useRepoLocal = sharedInRepo || targetIsToolqcFolder;
        string workspaceDir = useRepoLocal
            ? (targetIsToolqcFolder ? normalizedTarget : Path.Combine(normalizedTarget, WorkspaceProjectResolver.DefaultWorkspaceFolderName))
            : Path.Combine(UserToolQcConfig.GetWorkspacesRoot(), resolvedProjectName);

        string projectFile = Path.Combine(workspaceDir, "project.json");
        if (File.Exists(projectFile) && !force)
            throw new InvalidOperationException($"Workspace đã tồn tại tại '{workspaceDir}'. Dùng '--force' để ghi đè file mẫu.");

        string prefix = DeriveCataloguePrefix(resolvedProjectName);

        Directory.CreateDirectory(Path.Combine(workspaceDir, "testcases"));
        Directory.CreateDirectory(Path.Combine(workspaceDir, "seed"));

        List<string> created = [];
        WriteStarter(Path.Combine(workspaceDir, "project.json"), BuildProjectJson(resolvedProjectName), created);
        WriteStarter(Path.Combine(workspaceDir, "error-catalogue.json"), BuildErrorCatalogueJson(prefix), created);
        WriteStarter(Path.Combine(workspaceDir, ".env.example"), BuildEnvExample(), created);
        WriteStarter(Path.Combine(workspaceDir, ".gitignore"), BuildGitIgnore(), created);
        WriteStarter(Path.Combine(workspaceDir, "seed", "seed.sql"), BuildSeedSql(), created);
        WriteStarter(Path.Combine(workspaceDir, "testcases", "smoke.json"), BuildSmokeTestcaseJson(resolvedProjectName), created);

        if (!useRepoLocal)
            UserToolQcConfig.RegisterWorkspace(normalizedTarget, workspaceDir);

        return new(workspaceDir, resolvedProjectName, useRepoLocal, created);
    }

    private static void WriteStarter(string path, string content, List<string> created)
    {
        File.WriteAllText(path, content, Utf8NoBom);
        created.Add(path);
    }

    private static string SanitizeProjectName(string raw)
    {
        string slug = NonSlugCharacters().Replace(raw.Trim().ToLowerInvariant(), "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "sample-service" : slug;
    }

    private static string DeriveCataloguePrefix(string projectName)
    {
        string letters = new string(projectName.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
        if (letters.Length == 0 || !char.IsLetter(letters[0])) return "APP";
        return letters.Length switch
        {
            1 => letters + "QC",
            > 8 => letters[..8],
            _ => letters,
        };
    }

    private static string BuildProjectJson(string projectName) => $$"""
        {
          "name": "{{projectName}}",
          "baseUrlVariable": "API_BASE_URL",
          "uiBaseUrlVariable": "UI_BASE_URL",
          "errorCatalogue": {
            "path": "error-catalogue.json"
          },
          "defaultHeaders": {
            "Accept": "application/json"
          },
          "safety": {
            "productionHosts": [
              "api.example.com"
            ]
          }
        }
        """;

    private static string BuildErrorCatalogueJson(string prefix) => $$"""
        {
          "schemaVersion": 1,
          "prefix": "{{prefix}}",
          "entries": []
        }
        """;

    private static string BuildEnvExample() => """
        TEST_ENV=local
        API_BASE_URL=http://localhost:5000
        UI_BASE_URL=http://localhost:3000
        DB_CONNECTION_STRING=
        REDIS_CONNECTION=
        AUTH_TOKEN=
        ALT_AUTH_TOKEN=
        ALLOW_PRODUCTION=false
        ALLOW_DESTRUCTIVE_TESTS=false
        AUTO_SEED=false
        MAX_PARALLEL_CASES=1
        JUNIT_REPORT_ENABLED=true
        """;

    private static string BuildSeedSql() => """
        -- Tool-QC idempotent seed script (chạy tự động qua `toolqc seed` hoặc `toolqc hunt --seed`).
        -- Gợi ý: Luôn dùng INSERT ... ON CONFLICT DO NOTHING (hoặc UPDATE) để chạy lại nhiều lần không lỗi.
        -- Ví dụ:
        -- INSERT INTO users (id, email, role) VALUES ('00000000-0000-0000-0000-000000000001', 'actor_a@test.local', 'User') ON CONFLICT (id) DO NOTHING;
        -- INSERT INTO users (id, email, role) VALUES ('00000000-0000-0000-0000-000000000002', 'actor_b@test.local', 'User') ON CONFLICT (id) DO NOTHING;
        SELECT 1;
        """;

    private static string BuildGitIgnore() => """
        .env
        *.local.*
        .artifacts/
        test-results/
        **/*.working
        **/*.working.json
        **/*.tmp
        """;

    private static string BuildSmokeTestcaseJson(string projectName) => $$"""
        {
          "schemaVersion": 2,
          "project": "{{projectName}}",
          "cases": [
            {
              "id": "system.health-smoke",
              "name": "Testcase 1: Kiểm tra dịch vụ sẵn sàng hoạt động",
              "tags": [
                "smoke",
                "system"
              ],
              "destructive": false,
              "steps": [
                {
                  "name": "Gọi endpoint kiểm tra trạng thái sẵn sàng",
                  "request": {
                    "method": "GET",
                    "path": "/health"
                  },
                  "expect": {
                    "status": 200
                  }
                }
              ],
              "coverage": {
                "sourceVerification": {
                  "files": [
                    "health-endpoint-contract"
                  ],
                  "verifiedAt": "2026-01-01T00:00:00Z",
                  "contractVersion": "starter-v1"
                },
                "contract": {
                  "status": "covered",
                  "evidenceSteps": [
                    "Gọi endpoint kiểm tra trạng thái sẵn sàng"
                  ]
                },
                "validation": {
                  "status": "covered",
                  "evidenceSteps": [
                    "Gọi endpoint kiểm tra trạng thái sẵn sàng"
                  ]
                },
                "authentication": {
                  "status": "notApplicable",
                  "reason": "Health endpoint mặc định không yêu cầu xác thực."
                },
                "scope": {
                  "status": "notApplicable",
                  "reason": "Health endpoint không có phạm vi tài nguyên theo người dùng."
                },
                "integrity": {
                  "status": "notApplicable",
                  "reason": "Request chỉ đọc và không thay đổi dữ liệu."
                },
                "lifecycle": {
                  "status": "notApplicable",
                  "reason": "Health endpoint không phụ thuộc vòng đời nghiệp vụ."
                },
                "concurrency": {
                  "status": "notApplicable",
                  "reason": "Smoke test không kiểm tra tài nguyên tranh chấp."
                },
                "reporting": {
                  "status": "covered",
                  "evidenceSteps": [
                    "Gọi endpoint kiểm tra trạng thái sẵn sàng"
                  ]
                }
              }
            }
          ]
        }
        """;

    [GeneratedRegex(@"[^a-z0-9-]+", RegexOptions.CultureInvariant)]
    private static partial Regex NonSlugCharacters();
}
