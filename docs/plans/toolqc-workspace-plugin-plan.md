# Plan: Tool-QC Project-Local Workspace, CLI `toolqc` & Antigravity Plugin

**Ngày:** 2026-12-10  
**Artifact group slug:** `toolqc-workspace-plugin`  
**Tác giả:** Senior .NET Solution Architect (Plan Agent)  
**Requirement:** [docs/requirements/toolqc-workspace-plugin-requirement.md](file:///D:/works/projects/Tool-QC/docs/requirements/toolqc-workspace-plugin-requirement.md)  
**Trạng thái:** Completed (8/8 phases verified — chờ user kiểm tra & commit/push nếu muốn)  
**Estimated phases:** 8 (nhóm thành 4 mốc lớn tương ứng Phase 1–4 trong Requirement)  
**Target branch:** Nhánh refactor mới (ví dụ `refactor/workspace-plugin-cli`, chỉ tạo ở đầu Phase 1A sau khi user duyệt plan và yêu cầu bắt đầu implement)

---

## 1. Phạm vi (Scope)

Kế hoạch này tái cấu trúc `Tool-QC` từ một repo kiểm thử trộn lẫn dữ liệu nghiệp vụ nội bộ thành một **bộ công cụ độc lập theo mô hình Project-Local Workspace (`./toolqc/`)**, bao gồm:

- **Làm sạch repository & gỡ coupling nghiệp vụ:** Xóa toàn bộ dữ liệu dự án nội bộ (`be-booking`, `ops-service`), adapter riêng `AutoTest.ProjectAdapters.BeBooking`, tài liệu/log cục bộ và đường dẫn máy cá nhân; giữ lại khung `AutoTest.Workbooks` chung với `WorkbookAdapterRegistry` rỗng và tách fixture E2E sạch khỏi `projects/`.
- **Shared Core Workspace & Safety Boundaries:** Xây dựng `WorkspaceProjectResolver`, `SecretRedactor` và `WorkspaceInitializer` dùng chung trong `src/AutoTest.Core/` cho cả `AutoTest.Runner` và `AutoTest.Web`.
- **CLI `toolqc`:** Bổ sung đầy đủ lệnh `init`, `list`, `preflight`, `run` (có `--json-summary`), `ui` với exit code chuẩn (`0`/`1`/`2`/`3`), giữ tương thích ngược cờ CLI cũ (`--project`, `--tags`, `--case-ids`, `--sequential-chain`, `--preflight-only`).
- **Workspace-Aware Web UI (`AutoTest.Web`):** Hỗ trợ đồng thời chế độ single-project (`--workspace <path>` hoặc tự dò `./toolqc`) và multi-project (`--projects-root <path>`), giữ nguyên path-traversal protection và secret masking.
- **Đóng gói Plugin & Dual-Channel Distribution:** Tạo cấu trúc Antigravity/Orca/Claude/Codex Plugin chuẩn (`plugin.json`, `rules/AGENTS.md` $\le 40$ dòng, `skills/toolqc-*` kế thừa 100% 8 skill từ `.codex/skills/api-test-*`), đóng gói `dotnet tool` (`toolqc`) và thiết lập GitHub Actions phát hành self-contained binary (`win-x64`, `linux-x64`).

**Các module/layer bị ảnh hưởng:**
- `src/AutoTest.Core/` (Workspace resolver, SecretRedactor, WorkspaceInitializer, RunnerEngine)
- `runner/AutoTest.Runner/` (CLI parser, JSON summary serializer, UI launcher, `dotnet tool` packaging)
- `runner/AutoTest.Web/` (Dual-mode workspace host, `UiSupport`, `wwwroot/index.html`)
- `runner/AutoTest.Generator/` (Gỡ dependency `AutoTest.ProjectAdapters.BeBooking`, giữ `WorkbookAdapterRegistry` rỗng)
- `tests/AutoTest.FrameworkTests/` & `tests/e2e/` & `tests/fixtures/`
- Root plugin bundle (`.antigravity-plugin/`, `.claude-plugin/`, `.codex-plugin/`, `rules/`, `skills/`), `scripts/`, `.github/workflows/`, và tài liệu chuẩn.

---

## 2. Ngoài phạm vi (Out of Scope)

- Không xây dựng MCP Server cho `Tool-QC` trong đợt này.
- Không di chuyển hay tích hợp testcase `be-booking` / `ops-service` sang các repository backend đích (nhánh git gốc vẫn giữ nguyên toàn bộ dữ liệu cũ để tham chiếu).
- Không thay đổi giao thức thực thi core của `AutoTest.Http`, `AutoTest.PostgreSql`, `AutoTest.Redis`, `AutoTest.Elasticsearch`, `AutoTest.Mqtt`, `AutoTest.HttpStub`, `AutoTest.UnitX`, `AutoTest.LoadTesting` ngoài phạm vi nhận đường dẫn workspace và redact secret ở JSON summary.
- Không thay đổi schema cơ sở dữ liệu hay tạo migration EF Core.
- Không tự ý `git commit`, `git push` hoặc mở Pull Request khi chưa có yêu cầu trực tiếp từ người dùng.

---

## 3. Tổng quan kiến trúc

Thay vì để `AutoTest.Runner` và `AutoTest.Web` mỗi nơi tự tính `Path.Combine(AppContext.BaseDirectory, "../../../../..")` và ghép cứng `"projects/<name>"`, giải pháp đưa toàn bộ quy tắc phân giải workspace, kiểm tra biên đường dẫn an toàn và che giấu bí mật về các thành phần nhỏ, đơn trách nhiệm (SRP) trong `src/AutoTest.Core/`. Cả CLI (`AutoTest.Runner`), Web UI (`AutoTest.Web`) và bộ kiểm thử (`AutoTest.FrameworkTests`) đều phụ thuộc vào cùng một ranh giới hẹp này (DIP), loại bỏ hoàn toàn trùng lặp logic đường dẫn và bảo đảm tính nhất quán bảo mật.

```text
                      ┌──────────────────────────────────────────────────┐
                      │         Target Backend Repository (any dir)      │
                      │   ./toolqc/                                      │
                      │     ├── project.json       ├── error-catalogue   │
                      │     ├── .env (.gitignore)  ├── .env.example      │
                      │     ├── testcases/*.json   └── .artifacts/       │
                      └────────────────────────┬─────────────────────────┘
                                               │ (BR-03 Priority Resolution)
                                               ▼
┌──────────────────────────────────────────────────────────────────────────────────┐
│                         src/AutoTest.Core (Shared Boundaries)                    │
│  ┌──────────────────────────┐  ┌─────────────────────┐  ┌──────────────────────┐ │
│  │ WorkspaceProjectResolver │  │   SecretRedactor    │  │ WorkspaceInitializer │ │
│  │ - --project-dir/--ws     │  │ - Env secret values │  │ - Embedded starter   │ │
│  │ - Auto-walk ./toolqc     │  │ - Shared by Engine  │  │ - Schema-v2 smoke    │ │
│  │ - --projects-root/legacy │  │   & JSON Summary    │  │ - No overwrite guard │ │
│  │ - Path-traversal guards  │  │                     │  │                      │ │
│  └────────────┬─────────────┘  └──────────┬──────────┘  └──────────┬───────────┘ │
└───────────────┼───────────────────────────┼────────────────────────┼─────────────┘
                │                           │                        │
     ┌──────────┴──────────┐                │                        │
     ▼                     ▼                ▼                        ▼
┌───────────────────────────────┐     ┌────────────────────────────────────────────┐
│ runner/AutoTest.Runner (CLI)  │     │       runner/AutoTest.Web (Web UI)         │
│ - CliArguments (sub + legacy) │     │ - WebWorkspaceContext                      │
│ - init / list / preflight /   │────►│   • InstallRoot vs ArtifactsRoot           │
│   run --json-summary / ui     │ ui  │   • Single-project (--workspace ./toolqc)  │
│ - RunnerJsonSummaryWriter     │     │   • Multi-project (--projects-root <dir>)  │
│ - Exit codes: 0 / 1 / 2 / 3   │     │ - Spawns runner with --project-dir         │
│ - Dual pack: tool + binary    │     │ - Preserves SafeProjectDirectory guard     │
└───────────────────────────────┘     └────────────────────────────────────────────┘
                ▲
                │ invoked by AI Agent / Developer
┌───────────────┴──────────────────────────────────────────────────────────────────┐
│               Antigravity / Orca / Claude / Codex Plugin Bundle                  │
│  .antigravity-plugin/plugin.json • rules/AGENTS.md (<=40 lines) • skills/toolqc-*│
└──────────────────────────────────────────────────────────────────────────────────┘
```

---

## 4. Thiết kế nền tảng dữ liệu & hợp đồng lưu trữ (Database / Storage & Contract Baseline)

> **Không áp dụng thay đổi schema CSDL:** `Tool-QC` là bộ công cụ kiểm thử CLI/Web/Plugin chạy trên file cấu hình JSON và file artifact cục bộ; không sở hữu database ứng dụng, không dùng EF Core và không có migration schema CSDL.

Thay cho Database Schema, nền tảng bất biến cần chốt trước khi code gồm 3 hợp đồng sau:

### 4.1. Hợp đồng cấu trúc Project-Local Workspace (`<target>/toolqc/`)

| Đường dẫn tương đối | Bắt buộc | Git-tracked | Mô tả & ràng buộc |
|---|---|---|---|
| `project.json` | Có | Có | Khai báo `name`, `baseUrlVariable` (`API_BASE_URL`), `errorCatalogue.path`, `safety.productionHosts`. |
| `error-catalogue.json` | Có (theo `project.json`) | Có | `schemaVersion: 1`, `prefix` khớp `^[A-Z][A-Z0-9]{1,15}$`, `entries: []`. |
| `.env.example` | Có | Có | Placeholder an toàn (`TEST_ENV=local`, `ALLOW_PRODUCTION=false`, `ALLOW_DESTRUCTIVE_TESTS=false`, `API_BASE_URL=http://localhost:5000`); không chứa secret thật. |
| `.env` | Tùy chọn (local) | **Bị ignore** | Chứa cấu hình máy local; OS env luôn ghi đè `.env`. |
| `.gitignore` | Có | Có | Bỏ qua `.env`, `*.local.*`, `.artifacts/`, `test-results/`, `**/*.working.json`, `**/*.tmp`. |
| `testcases/smoke.json` | Có (do `toolqc init` tạo) | Có | `"schemaVersion": 2`, có đủ `coverage` manifest trỏ đúng tên bước thật để `toolqc preflight` đạt exit code `0` ngay sau `init`. |
| `.artifacts/` | Tự sinh khi chạy | **Bị ignore** | Chứa `test-runs/`, `ui-runs/`, `generated-testcases/`, `api-builder/`, `unitx/`, `message-scans/`, `workbook-imports/`, `archify/`. |

### 4.2. Thứ tự phân giải Workspace (BR-03 — Deterministic Resolution)

1. **`--project-dir <path>`** (hoặc **`--workspace <path>`** ở Web UI): Dùng trực tiếp thư mục chứa `project.json`; lỗi exit code `2` nếu không tồn tại `project.json`. `ArtifactsDirectory = <projectDir>/.artifacts`.
2. **Auto-detect `./toolqc/project.json`:** Bắt đầu từ `Directory.GetCurrentDirectory()`, đi ngược lên từng thư mục cha cho tới khi gặp `<dir>/toolqc/project.json` hoặc chạm ranh giới `.git` (thư mục hoặc file `.git` cho worktree) / gốc ổ đĩa. Không vượt qua `.git` để tránh nhận nhầm workspace của repo cha không liên quan.
3. **Fallback đa dự án (tương thích ngược):** `--projects-root <path>` $\rightarrow$ `$env:TOOLQC_HOME/projects` $\rightarrow$ repo fallback `<toolRepoRoot>/projects` (chỉ áp dụng khi `<toolRepoRoot>` thực sự có `ApiAutoTest.sln` và thư mục `projects/`). Phân giải `<projectsRoot>/<projectName>` qua `SafeResolveProjectInRoot` (chặn path traversal).

### 4.3. Hợp đồng JSON Output & Exit Codes của CLI `toolqc` (BR-04, BR-05)

| Exit Code | Ý nghĩa | Áp dụng cho lệnh |
|---|---|---|
| `0` | Thành công / Tất cả testcase PASS / Preflight hợp lệ | `init`, `list`, `preflight`, `run`, `ui`, `--help` |
| `1` | Có ít nhất 1 testcase FAIL trong quá trình chạy | `run` |
| `2` | Lỗi tham số, không tìm thấy workspace/project, không khớp testcase/case-id, đường dẫn ngoài vùng an toàn, thiếu `AutoTest.Web` khi gọi `ui` | Tất cả lệnh |
| `3` | Preflight phát hiện lỗi schema-v2, coverage, biến, executor hoặc `ErrorCatalogue` | `preflight`, `run` |

**Schema JSON chuẩn (camelCase, UTF-8 không BOM, đã redact secret qua `SecretRedactor`):**
- `toolqc list --json`:
  ```json
  { "project": "...", "workspace": "...", "total": 1, "cases": [ { "id": "...", "name": "...", "tags": ["smoke"], "destructive": false, "group": "_root", "stepCount": 1, "schemaVersion": 2 } ] }
  ```
- `toolqc preflight --json`:
  ```json
  { "project": "...", "workspace": "...", "passed": false, "caseCount": 1, "issueCount": 1, "issues": [ { "location": "case.id / coverage", "message": "..." } ] }
  ```
- `toolqc run --json-summary`:
  ```json
  {
    "project": "...", "environment": "local", "workspace": "...",
    "startedAt": "...", "durationMs": 120, "exitCode": 1,
    "summary": { "selected": 2, "executed": 2, "passed": 1, "failed": 1, "skipped": 0 },
    "reports": { "html": "...", "junit": "..." },
    "failures": [
      {
        "caseId": "...", "caseName": "...", "error": "...", "durationMs": 85,
        "failedSteps": [ { "name": "...", "method": "POST", "path": "/api/...", "actualStatus": 500, "expected": "...", "error": "...", "actualResponseExcerpt": "..." } ]
      }
    ]
  }
  ```
  *Ràng buộc BR-04:* Khi bật `--json` hoặc `--json-summary`, `stdout` chỉ chứa đúng 1 payload JSON hợp lệ (không in dòng progress text lẫn vào `stdout`); trường `actualResponseExcerpt` cắt gọn (tối đa 500 ký tự) và đi qua `SecretRedactor` (nhưng `StepRunResult` từ `HttpStepExecutor` đã được `Sanitize` + `Redact` sẵn, thêm lớp `SecretRedactor` ở serializer để bảo vệ cả lỗi từ `RunnerEngine`/transport khác).

---

## 5. Phân tích codebase liên quan & Tái sử dụng an toàn (Verify Before Reuse)

Đã đọc trực tiếp các file thật trong repository và ghi nhận các điểm neo kỹ thuật sau:

1. **`runner/AutoTest.Runner/Program.cs` (94 dòng):**
   - Hiện hardcode `root = Path.Combine(AppContext.BaseDirectory, "../../../../..")` (dòng 16), mặc định `projectName = "ops-service"` (dòng 19), và `projectDir = Path.Combine(root, "projects", projectName)` (dòng 20).
   - Guard `--testcase-directory` hiện kiểm tra prefix `projectDir` hoặc `<root>/.artifacts/generated-testcases` (dòng 22–23) -> cần mở rộng sang `workspace.ProjectDirectory` và `<workspace.ArtifactsDirectory>/generated-testcases` qua `WorkspaceProjectResolver.IsPathWithinDirectory`.
   - Đã có sẵn exit codes `0` (pass), `1` (fail), `2` (no cases / unsafe path / missing case-id), `3` (preflight issues) -> khớp hoàn toàn BR-05, chỉ cần giữ nguyên và chuẩn hóa thêm nhánh `init`/`list`/`preflight`/`run --json-summary`/`ui`.
   - `RunnerEngine.cs` dòng 112 có `Console.WriteLine("[GIỮ DỮ LIỆU]...")` khi bỏ qua cleanup -> lưu ý khi chạy `--json-summary`, cần truyền cờ `suppressConsoleOutput` hoặc chuyển log phụ ra `Console.Error` để không làm vỡ JSON trên `stdout`!

2. **`src/AutoTest.Core/Configuration.cs` (45 dòng) & `RunnerEngine.cs` (318 dòng):**
   - `EnvironmentStore.Load(IEnumerable<string> paths)` đã hỗ trợ nạp nhiều tầng `.env` (file sau ghi đè file trước) và OS env luôn thắng `.env` (dòng 8–10). Tái sử dụng trực tiếp: trong workspace mode nạp `[projectDir/.env]` (và nếu có `SharedEnvironmentDirectory`, nạp `[sharedEnv/.env, projectDir/.env]`).
   - `SpecLoader.Cases` (dòng 43) mặc định `schema = suite.SchemaVersion ?? 2`. Phát hiện quan trọng: trong `projects/project-template/testcases/`, chỉ `system/health.json` có `"schemaVersion": 2` và `coverage`; 7 file mẫu còn lại (`example.json`, `concurrent-http.json`, `form-example.json`, `http-stub-example.json`, `mqtt-example.json`, `mqtt-lastwill.json`, `redis-example.json`) không khai báo `schemaVersion` nên bị ép sang v2 và sẽ fail preflight nếu chạy chung. Cần gắn `"schemaVersion": 1` cho 7 file ví dụ tham khảo đó trong `project-template` (giữ `system/health.json` là v2), còn `WorkspaceInitializer` cho `toolqc init` chỉ sinh đúng 1 `testcases/smoke.json` schema-v2 sạch vượt qua `toolqc preflight` ngay lập tức.
   - `RunnerEngine.Redact` (dòng 305–310) đang là `private` và chỉ quét 11 key tĩnh; tách ra `SecretRedactor` trong `AutoTest.Core` (cộng thêm quét mọi key môi trường có chứa `PASSWORD|TOKEN|SECRET|CONNECTION_STRING|ACCESS_KEY|PRIVATE_KEY` giống `AutoTest.Web/Program.cs:1074`!) để bảo vệ cả `RunnerEngine` lẫn `--json-summary`.

3. **`runner/AutoTest.Web/Program.cs` (1376 dòng) & `UiSupport.cs` (136 dòng):**
   - `root` hiện dùng lẫn cho 2 vai trò khác nhau: **InstallRoot** (chứa `runner/AutoTest.Runner/bin/Release/...`, `runner/AutoTest.Generator/bin/Release/...`, `.agents/skills/archify`) và **Workspace/ArtifactsRoot** (`projects/`, `.artifacts/ui-runs`, `.artifacts/generated-testcases`, `.artifacts/api-builder`, `.artifacts/unitx`, `.artifacts/message-scans`, `.artifacts/workbook-imports`, `.artifacts/archify`, `test-results`). Tách rõ 2 vai trò này trong `WebWorkspaceContext`.
   - `SafeProjectDirectory` (dòng 808–818) kiểm tra invalid filename chars + `Path.GetFullPath` + prefix `projectsRoot + Separator` + tồn tại `project.json`. Phải giữ nguyên độ chặt tương đương trong cả chế độ single-project và multi-project.
   - `RunAsync` (dòng 1224–1254) và `RunRunnerPreflightAsync` (dòng 1111–1130) đang gọi `runnerDll` với `--project state.Project` -> phải chuyển sang truyền `--project-dir <resolvedProjectDir>` và `--artifacts-dir <artifactsRoot>` để runner chạy đúng workspace của Web UI!
   - `wwwroot/ui/testcases.js` (dòng 4–9) tự động chọn project đầu tiên từ `/api/projects` và nạp testcases ngay -> hoạt động mượt mà với single-project mode mà không cần sửa frontend.
   - `wwwroot/index.html` có 4 placeholder `D:\works\projects\service-name` (dòng 161, 223, 359, 380) và 1 câu nhắc "workbook Campaign" (dòng 271) -> cần làm sạch thành đường dẫn/mô tả trung lập.

4. **`runner/AutoTest.Generator/WorkbookImport/` & `src/AutoTest.Workbooks/`:**
   - `WorkbookAdapterRegistry.cs` (12 dòng) hardcode `new VerifyWorkbookAdapter()` từ `AutoTest.ProjectAdapters.BeBooking`. Đổi thành constructor nhận `IEnumerable<IWorkbookProjectAdapter>? adapters = null` mặc định rỗng `[]`; `Resolve(project)` tiếp tục ném `InvalidOperationException($"No workbook adapter is configured for project '{project}'.")`.
   - `WorkbookImportService.cs` (dòng 4, 97–115) ép kiểu `adapter as VerifyWorkbookAdapter` và gọi thẳng `new VerifyWorkbookParser()` / `new VerifyTestcaseBuilder()` -> xóa nhánh ép kiểu riêng đó, luôn gọi `adapter.Generate(workbook, descriptor, repositoryRoot)` qua `IWorkbookProjectAdapter` (đúng OCP!).

5. **Các vị trí chứa tên dự án cũ / đường dẫn cá nhân phát hiện qua grep toàn repo:**
   - `ApiAutoTest.sln`, `runner/AutoTest.Generator/AutoTest.Generator.csproj`, `WorkbookAdapterRegistry.cs`, `WorkbookImportService.cs`
   - `runner/AutoTest.Runner/Program.cs` (`"ops-service"`)
   - `tests/AutoTest.FrameworkTests/Program.cs` (dòng 14, 146–149 gọi 4 `WorkbookTests`; dòng 637, 640, 674, 689, 744, 748, 755, 777, 783 dùng `"ops-service"`)
   - `tests/AutoTest.FrameworkTests/WorkbookTests/*` (4 file) & `Fixtures/verify-*.json` (2 file)
   - `tests/e2e/api-builder.spec.js` (7 chỗ `'ops-service'`) & `projects/api-builder-fixture/project.local.json` (chứa `D:\works\projects\Tool-QC\...`)
   - `.env.example` (`ACTIVE_PROJECT=ops-service`, `REDIS_STREAM_PREFIX=sb_hau:`, `REDIS_STREAM_GROUP=tool-qc-be-booking`, `REDIS_MTC_CREATE_STATUS_STREAM=BookingCampaignCreateStatusMessage`, `ALLOW_DESTRUCTIVE_TESTS=true`)
   - `.codex/hooks.json` (5 đường dẫn `C:/Users/quanghau/...`), `scripts/config/Split-Environment.ps1` (`ops-service` + 80+ biến nghiệp vụ ops-service)
   - `AGENTS.md` (dòng 21: `C:\Users\quanghau\Downloads\Campaign (1).xlsx`), `CLAUDE.md` (3 chỗ `ops-service`), `README.md` (46 chỗ), `docs/architecture.md`, `docs/kien-truc.md`, `docs/load-testing.md`, `package.json` (`test:ops`), `toolqc.ps1` (`ops-service`), `runner/AutoTest.Web/wwwroot/index.html` (4 placeholder `D:\works\...`).

6. **Kích thước `.codex/skills/api-test-*` (đã đo thực tế):**
   - Toàn bộ 8 `SKILL.md` có tổng dung lượng chỉ **14.954 byte** (lớn nhất là `api-test-orchestrator/SKILL.md` = 3.904 byte, `api-test-reporting/SKILL.md` = 3.509 byte; 6 skill chuyên đề mỗi file 1.051–1.490 byte) $\rightarrow$ dư sức đạt trần $\le 21.000$ byte/file khi chuyển thể sang `skills/toolqc-*/SKILL.md` + `skills/toolqc-author/references/*.md`.

---

## 6. Phases Triển khai

### Phase 1A: Khởi tạo Branch Refactor & Gỡ `AutoTest.ProjectAdapters.BeBooking` | Medium

**Mục tiêu:** Tách nhánh refactor an toàn (khi user cho phép implement), gỡ hoàn toàn project adapter nghiệp vụ `AutoTest.ProjectAdapters.BeBooking` và giữ khung `AutoTest.Workbooks` chung cùng `WorkbookAdapterRegistry` rỗng biên dịch & pass 100% framework tests.

**Ranh giới SOLID / Tái sử dụng:**
- Giữ nguyên interface `IWorkbookProjectAdapter` (`src/AutoTest.Workbooks/Contracts.cs`).
- Áp dụng OCP trong `WorkbookImportService.GenerateBatch`: loại bỏ `as VerifyWorkbookAdapter` để chỉ gọi qua `IWorkbookProjectAdapter.Generate(...)`.
- Cho phép `WorkbookAdapterRegistry` nhận danh sách adapter qua constructor mặc định rỗng `[]` (dễ test bằng mock adapter mà không phụ thuộc project nghiệp vụ).

**Files thay đổi:**
- *(Git — chỉ chạy khi user duyệt bắt đầu implement)* Tạo branch mới từ HEAD hiện tại (`git checkout -b refactor/workspace-plugin-cli`), không sửa nhánh cũ.
- `src/AutoTest.ProjectAdapters.BeBooking/` — **Xóa** toàn bộ thư mục project.
- `ApiAutoTest.sln` — **Sửa**: gỡ entry project `{169DD751-B214-4EB1-A97A-3DFBFEBFA320}` khỏi `Project`, `ProjectConfigurationPlatforms`, và `NestedProjects`.
- `runner/AutoTest.Generator/AutoTest.Generator.csproj` — **Sửa**: gỡ `<ProjectReference>` tới `AutoTest.ProjectAdapters.BeBooking.csproj`.
- `runner/AutoTest.Generator/WorkbookImport/WorkbookAdapterRegistry.cs` — **Sửa**: gỡ `using AutoTest.ProjectAdapters.BeBooking;`, khởi tạo `adapters` rỗng mặc định `[]` (có constructor `WorkbookAdapterRegistry(IEnumerable<IWorkbookProjectAdapter>? adapters = null)`).
- `runner/AutoTest.Generator/WorkbookImport/WorkbookImportService.cs` — **Sửa**: gỡ `using AutoTest.ProjectAdapters.BeBooking;` và nhánh ép kiểu `VerifyWorkbookAdapter`, chỉ gọi `adapter.Generate(...)`.
- `tests/AutoTest.FrameworkTests/WorkbookTests/VerifyTestcaseBuilderTests.cs`, `VerifyWorkbookParserTests.cs`, `WorkbookBatchTests.cs`, `WorkbookTestHarness.cs` — **Xóa**.
- `tests/AutoTest.FrameworkTests/Fixtures/verify-coverage-matrix.json`, `verify-oracle.json` — **Xóa**.
- `tests/AutoTest.FrameworkTests/WorkbookTests/WorkbookRegistryTests.cs` — **Tạo mới**: test `WorkbookAdapterRegistry` rỗng, custom adapter injection và `WorkbookOutputFiles.Name` / `Slug` / collision suffix.
- `tests/AutoTest.FrameworkTests/Program.cs` — **Sửa**: thay 4 dòng gọi `WorkbookTests` (dòng 146–149) bằng `WorkbookRegistryTests.Run()`, và thay 9 chuỗi `"ops-service"` (dòng 637, 640, 674, 689, 744, 748, 755, 777, 783) bằng `"sample-service"`.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* `AutoTest.Generator` (`--workbook`), `AutoTest.Web` (`/api/projects/{project}/workbooks/*`), `AutoTest.FrameworkTests`.
- *Test Matrix (`WorkbookRegistryTests.cs`):*
  1. **Empty registry (Happy error contract):** `new WorkbookAdapterRegistry().Resolve("any-project")` ném `InvalidOperationException` có thông điệp chứa `"No workbook adapter is configured"`.
  2. **Open-Closed extensibility:** `new WorkbookAdapterRegistry([fakeAdapter]).Resolve("demo")` trả đúng `fakeAdapter` (case-insensitive).
  3. **WorkbookOutputFiles slug & collision:** Giữ nguyên kiểm thử trùng tiêu đề (`cùng-tiêu-đề.json` và `cùng-tiêu-đề-workbook-case-2.json`) + fallback khi JSON không hợp lệ trả về slug của `CaseId`.
  4. **Regression toàn FrameworkTests:** Không còn phụ thuộc `Campaign (1).xlsx` hay `"ops-service"`.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 1B: Dọn sạch Dữ liệu Nghiệp vụ, Logs Local, Docs & E2E Spec | Medium

**Mục tiêu:** Gỡ toàn bộ dữ liệu testcase nghiệp vụ, tài liệu nội bộ, file log/backup local và mọi tham chiếu tới `be-booking`, `ops-service`, hay đường dẫn cá nhân; đồng thời đảm bảo `npm run test:e2e` chạy xanh ngay trên template sạch.

**Ranh giới SOLID / Tái sử dụng:**
- Giữ nguyên `projects/project-template/` làm mẫu sạch duy nhất trong `projects/` (gắn `"schemaVersion": 1` rõ ràng cho 7 file ví dụ transport cũ và giữ `testcases/system/health.json` là `"schemaVersion": 2`).
- Tạm giữ `projects/api-builder-fixture/` (đã xóa `project.local.json`) để E2E chạy xanh ngay sau Phase 1B, trước khi Phase 3B di chuyển sang `tests/fixtures/projects/` nhờ cờ `--projects-root` mới.

**Files thay đổi:**
- **Xóa thư mục & file rác nội bộ:**
  - `projects/be-booking/`, `projects/ops-service/`, `projects/api-builder-fixture/project.local.json`
  - `docs/BA/`, `docs/defects/`, `docs/tdq/`, `docs/test-plans/`, `docs/test-report/`, `docs/test-reports/`, `docs/workinglog/`, `.tdq-worktrees/`
  - `.codex/hooks.json`, `scripts/config/Split-Environment.ps1`
  - `_build_sync.log`, `build-delete-regression.log`, `jmeter.log`, `.env.before-split.local.bak`, `tsconfig.json.agent-lsp-backup`
- **Sửa cấu hình & template sạch:**
  - `.env.example` — thay `ACTIVE_PROJECT=project-template`, `ALLOW_DESTRUCTIVE_TESTS=false`, xóa `sb_hau:`, `tool-qc-be-booking`, `BookingCampaignCreateStatusMessage` bằng placeholder trung lập.
  - `.gitignore` — thêm ignore cho `*.bak`, `tsconfig.json.agent-lsp-backup`, `.tdq-worktrees/`, `tests/fixtures/**/project.local.json`.
  - `projects/project-template/testcases/*.json` (7 file mẫu transport legacy trừ `system/health.json`) — thêm `"schemaVersion": 1` để `project-template` pass preflight đầy đủ.
  - `package.json` — xóa script `test:ops`.
  - `toolqc.ps1` — đổi fallback project mặc định từ `'ops-service'` sang `'project-template'`.
  - `runner/AutoTest.Web/wwwroot/index.html` — đổi 4 placeholder `D:\works\projects\service-name` thành `/path/to/your-service` và dòng 271 mô tả workbook thành mô tả trung lập theo `WorkbookAdapterRegistry`.
  - `tests/e2e/api-builder.spec.js` — đổi `'ops-service'` sang `'project-template'`, dọn `project.local.json` sau test để giữ working tree sạch.
  - `AGENTS.md`, `CLAUDE.md`, `README.md`, `docs/architecture.md`, `docs/kien-truc.md`, `docs/load-testing.md` — gỡ toàn bộ dòng nhắc `ops-service`, `be-booking`, `C:\Users\quanghau`, `D:\works`, và note redemption cũ.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* Playwright E2E UI, `AutoTest.FrameworkTests` (loads `projects/project-template`), `toolqc.ps1`, CI workflow.
- *Test Matrix:*
  1. **E2E (`api-builder.spec.js`):** Chọn `project-template`, đổi locale `vi`/`en`, kiểm tra giữ checkbox selection, mở API Builder báo thiếu source local, chuyển `api-builder-fixture`, load OpenAPI contract, tạo/lưu/reload/biên dịch workspace.
  2. **Zero-legacy grep audit:** Quét toàn bộ repo (trừ `docs/requirements/`, `docs/plans/`, `.git/`, `bin/`, `obj/`, `node_modules/`, `.artifacts/`, `.env`) trả về **0 kết quả** cho `be-booking|ops-service|quanghau|sb_hau|BookingCampaign|D:\\works|C:\\Users|BeBooking|VerifyWorkbookAdapter`.
  3. **Project-template preflight check:** `dotnet run --project runner/AutoTest.Runner -- --project project-template --preflight-only` đạt exit code `0`.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
npm run test:e2e
# Kiểm tra 0 kết quả legacy (loại trừ docs/requirements, docs/plans, .env local, bin/obj/node_modules)
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 2A: Shared Workspace Resolver, SecretRedactor & WorkspaceInitializer trong `AutoTest.Core` | Complex

**Mục tiêu:** Xây dựng bộ 3 thành phần lõi dùng chung trong `src/AutoTest.Core/` để phân giải workspace theo thứ tự BR-03, che giấu bí mật đồng nhất (BR-04), và khởi tạo thư mục `./toolqc/` tự chứa không phụ thuộc file mẫu ngoài đĩa.

**Ranh giới SOLID / Tái sử dụng:**
- `WorkspaceProjectResolver`: chỉ làm 1 việc — phân giải đường dẫn workspace & kiểm tra biên path-traversal (`SafeResolveProjectInRoot`, `IsPathWithinDirectory`). Không chứa logic CLI argument hay HTTP.
- `SecretRedactor`: trích xuất từ `RunnerEngine.Redact`, nâng cấp để che đồng thời danh sách key mật cũ + mọi biến môi trường khớp hậu tố/từ khóa bí mật (`PASSWORD`, `TOKEN`, `SECRET`, `CONNECTION_STRING`, `ACCESS_KEY`, `PRIVATE_KEY`). `RunnerEngine` tái sử dụng trực tiếp `SecretRedactor`.
- `WorkspaceInitializer`: tạo bộ 5 file mẫu (`project.json`, `error-catalogue.json`, `.env.example`, `.gitignore`, `testcases/smoke.json` schema-v2) từ template nhúng trong code C# để chạy độc lập ở cả `dotnet tool` lẫn single-file binary.

**Files thay đổi:**
- `src/AutoTest.Core/WorkspaceProjectResolver.cs` — **Tạo mới**: `WorkspaceMode`, `WorkspaceResolutionRequest`, `ResolvedProjectWorkspace`, thuật toán phân giải 3 tầng BR-03 (dừng walk-up tại `.git` / root ổ đĩa), và helper `SafeResolveProjectInRoot` + `IsPathWithinDirectory`.
- `src/AutoTest.Core/SecretRedactor.cs` — **Tạo mới**: `SecretRedactor.Redact(string value, IEnvironmentStore env)` + kiểm tra tên key nhạy cảm.
- `src/AutoTest.Core/WorkspaceInitializer.cs` — **Tạo mới**: `WorkspaceInitializer.Initialize(string targetDirectory, string? projectName, bool force)` trả về `WorkspaceInitResult` (danh sách file đã tạo/bỏ qua, `ProjectName`, `WorkspaceDirectory`).
- `src/AutoTest.Core/RunnerEngine.cs` — **Sửa**: gọi `SecretRedactor.Redact(value, env)` thay vì nhân bản danh sách key cứng; bổ sung tùy chọn `Action<string>? log = null` (mặc định `Console.WriteLine`) để chế độ `--json-summary` không bị chèn dòng `[GIỮ DỮ LIỆU]` vào `stdout`.
- `tests/AutoTest.FrameworkTests/WorkspaceTests.cs` — **Tạo mới** & gọi từ `tests/AutoTest.FrameworkTests/Program.cs`.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* `AutoTest.Core` (ảnh hưởng gián tiếp `AutoTest.Runner`, `AutoTest.Web`, `AutoTest.FrameworkTests`).
- *Test Matrix (`WorkspaceTests.cs`):*
  1. **Resolution priority (BR-03):** `--project-dir` luôn thắng `./toolqc` ở CWD và thắng `--projects-root`.
  2. **Auto-walk up & `.git` boundary:** Từ `<repo>/src/Api` tự tìm thấy `<repo>/toolqc/project.json`; nhưng nếu `<outer>/toolqc/project.json` nằm NGOÀI `<repo>/.git`, không được vượt ranh giới `.git` để nhận nhầm.
  3. **Legacy fallback:** Khi không có `--project-dir` và không có `./toolqc`, phân giải đúng qua `--projects-root` / `TOOLQC_HOME/projects/<project>` / repo fallback.
  4. **Path traversal guard:** `SafeResolveProjectInRoot(root, "../outside")`, `SafeResolveProjectInRoot(root, "a/b")`, `IsPathWithinDirectory` với prefix giả mạo (`C:\ws2` vs `C:\ws`) đều bị chặn tuyệt đối.
  5. **WorkspaceInitializer idempotency & schema-v2 validity:** `Initialize` tạo đủ 5 file; chạy `SpecLoader.Project` + `SpecLoader.ErrorCatalogue` + `SpecLoader.Cases` + `TestcaseValidator.Validate(..., requireCompleteCoverage: true)` đạt **0 lỗi**; chạy lần 2 không `--force` ném/báo lỗi bảo vệ dữ liệu cũ không ghi đè; chạy lần 2 với `--force` ghi đè sạch.
  6. **SecretRedactor:** Che giấu giá trị `AUTH_TOKEN`, `AUTH_PASSWORD`, `DB_CONNECTION_STRING`, `CUSTOM_API_SECRET` trong chuỗi lỗi mà vẫn giữ nguyên nội dung nghiệp vụ.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 2B: CLI `toolqc` Subcommands (`init`, `list`, `preflight`, `run --json-summary`, `ui`) | Complex

**Mục tiêu:** Chuyển `runner/AutoTest.Runner/` thành CLI `toolqc` hoàn chỉnh với 5 lệnh chuẩn hóa, output JSON thân thiện cho AI Agent, exit code bất biến (`0`/`1`/`2`/`3`), và tương thích ngược 100% cờ CLI cũ.

**Ranh giới SOLID / Tái sử dụng:**
- `CliArguments.cs` (SRP): tách toàn bộ việc parse subcommand/flag khỏi `Program.cs`. Hỗ trợ cả cú pháp mới (`toolqc run --tags smoke --json-summary`) và cú pháp cũ không có subcommand (`dotnet run --project runner/AutoTest.Runner -- --project <name> --tags smoke --preflight-only`).
- `RunnerJsonSummaryWriter.cs` (SRP): chịu trách nhiệm duy nhất dựng payload JSON chuẩn cho `list --json`, `preflight --json`, và `run --json-summary`, luôn chạy `SecretRedactor.Redact` cho mọi thông điệp lỗi và excerpt phản hồi.
- `UiCommandLauncher.cs` (SRP): định vị host `AutoTest.Web` (sibling binary $\rightarrow$ `$env:TOOLQC_HOME` $\rightarrow$ repo fallback) và khởi chạy với `--workspace` / `--projects-root` + `--url http://127.0.0.1:<port>`.
- `Program.cs`: giữ mỏng, chỉ điều phối subcommand $\rightarrow$ service $\rightarrow$ exit code. Không còn bất kỳ fallback `"ops-service"` nào.

**Files thay đổi:**
- `runner/AutoTest.Runner/CliArguments.cs` — **Tạo mới**: parse `init`, `list`, `preflight`, `run`, `ui`, `--help`/`-h`, `--version`, các cờ `--project-dir`, `--projects-root`, `--project`, `--artifacts-dir`, `--tags`, `--case-ids`, `--testcase-directory`, `--sequential-chain`, `--preflight-only`, `--allow-incomplete-coverage`, `--json`, `--json-summary`, `--name`, `--force`, `--port`, `--no-browser`.
- `runner/AutoTest.Runner/RunnerJsonSummaryWriter.cs` — **Tạo mới**: serializer JSON thuần UTF-8 không BOM, có redaction và giới hạn độ dài `actualResponseExcerpt`.
- `runner/AutoTest.Runner/UiCommandLauncher.cs` — **Tạo mới**: tìm `AutoTest.Web` và chạy process kèm forwarding tín hiệu hủy (`Ctrl+C`).
- `runner/AutoTest.Runner/Program.cs` — **Sửa**: tái cấu trúc dùng `CliArguments`, `WorkspaceProjectResolver`, `WorkspaceInitializer`, `RunnerJsonSummaryWriter`, `UiCommandLauncher`; chuẩn hóa `ArtifactsDirectory` về `<workspace>/.artifacts/test-runs` (cho phép override bằng `--artifacts-dir` hoặc `TEST_RESULTS_DIR`).
- `tests/AutoTest.FrameworkTests/CliCommandTests.cs` — **Tạo mới** & gọi từ `tests/AutoTest.FrameworkTests/Program.cs` (thêm `<ProjectReference>` tới `AutoTest.Runner` hoặc chạy process `AutoTest.Runner.dll` đã build để kiểm thử thật exit code và `stdout`/`stderr`).

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* `AutoTest.Runner` CLI, `AutoTest.Web` (gọi `AutoTest.Runner.dll` ở `RunAsync` và `RunRunnerPreflightAsync`), `toolqc.ps1`, `.github/workflows/tool-qc.yml`.
- *Test Matrix (`CliCommandTests.cs` — chạy process thật vào temp dir):*
  1. **`toolqc init` + `preflight --json`:** Tạo workspace tại temp dir $\rightarrow$ `toolqc init --name demo-api` exit `0` $\rightarrow$ đứng tại thư mục con `src/sub` chạy `toolqc preflight --json` exit `0`, `stdout` parse thành JSON hợp lệ với `passed: true`, `issueCount: 0`.
  2. **`toolqc init` không ghi đè:** Chạy `init` lần 2 không `--force` exit `2` và giữ nguyên nội dung `project.json` đã sửa; có `--force` exit `0`.
  3. **`toolqc list --json`:** Trả về danh sách `id`, `name`, `tags`, `destructive`, `group`, `stepCount` đúng theo filter `--tags`.
  4. **`toolqc preflight --json` fail:** Xóa `coverage` khỏi `smoke.json` $\rightarrow$ exit code `3`, JSON có `passed: false` và mảng `issues` chứa `location` + `message`.
  5. **`toolqc run --json-summary` PASS & FAIL + Secret Redaction:** Dựng local `HttpStub` (hoặc `HttpListener` loopback), chạy 1 case PASS và 1 case FAIL có biến `AUTH_TOKEN=super-secret-xyz` + cleanup step $\rightarrow$ xác minh exit code `0` (pass) / `1` (fail), `stdout` là JSON hợp lệ duy nhất (không dính text `[GIỮ DỮ LIỆU]`), không xuất hiện chuỗi `super-secret-xyz` ở bất kỳ đâu trong JSON, file HTML & JUnit được ghi trong `<workspace>/.artifacts/test-runs/`.
  6. **Safety guard & Path traversal:** Chạy case `destructive: true` khi `ALLOW_DESTRUCTIVE_TESTS=false` $\rightarrow$ fail với exit code `1` và lý do bị chặn; truyền `--testcase-directory ../../outside` $\rightarrow$ exit code `2`.
  7. **Backward compatibility:** Chạy cú pháp cũ `--project project-template --preflight-only` từ repo root $\rightarrow$ exit code `0`.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 3A: Nâng cấp `AutoTest.Web` hỗ trợ Dual-Mode Workspace (`--workspace` & `--projects-root`) | Complex

**Mục tiêu:** Thay thế hoàn toàn logic quét cứng `Path.Combine(root, "projects")` trong `AutoTest.Web` bằng `WebWorkspaceContext` (tái sử dụng `WorkspaceProjectResolver`), hỗ trợ song song chế độ single-project workspace và multi-project root, đồng thời giữ nguyên toàn bộ rào chắn bảo mật.

**Ranh giới SOLID / Tái sử dụng:**
- `WebWorkspaceContext.cs` (SRP + DIP): tách rõ `InstallRoot` (tìm `AutoTest.Runner.dll`, `AutoTest.Generator.dll`, `.agents/skills/archify`) khỏi `ArtifactsRoot` (`<workspace>/.artifacts` hoặc `<projectsRoot-parent>/.artifacts`) và `SharedEnvironmentRoot`.
- Tái sử dụng `WorkspaceProjectResolver.SafeResolveProjectInRoot` và `IsPathWithinDirectory` thay vì viết lại hàm so sánh đường dẫn mới.
- Ở chế độ `SingleProjectWorkspace`, `SafeProjectDirectory(requestedProject)` chỉ chấp nhận đúng `SingleProjectName` (so khớp exact, chặn mọi project khác và mọi ký tự path traversal).

**Files thay đổi:**
- `runner/AutoTest.Web/WebWorkspaceContext.cs` — **Tạo mới**: phân giải `--workspace`, `--projects-root`, auto-detect `./toolqc` tại CWD, fallback `<installRoot>/projects`; cung cấp `ListProjects()`, `SafeProjectDirectory(project)`, `IsAllowedReportPath(path)`, `ResolveRunnerExecutable()`, `BuildRunnerWorkspaceArgs(projectDir)`.
- `runner/AutoTest.Web/Program.cs` — **Sửa**:
  - Khởi tạo `WebWorkspaceContext.Create(args, app.Environment.ContentRootPath, Directory.GetCurrentDirectory())`.
  - Thay mọi truy cập `Path.Combine(root, ".artifacts", ...)` bằng `Path.Combine(workspace.ArtifactsRoot, ...)` (`historyDirectory`, `ApiBuilderWorkspaceStore`, `UnitXWorkspaceStore`, `workbook-imports`, `generated-testcases`, `message-scans`, `archify`).
  - `/api/projects` gọi `workspace.ListProjects()`; mọi endpoint gọi `workspace.SafeProjectDirectory(project)`.
  - `/api/reports/{runId}` kiểm tra biên bằng `workspace.IsAllowedReportPath(reportPath)`.
  - `RunAsync` và `RunRunnerPreflightAsync` truyền `--project-dir <projectDir>` và `--artifacts-dir <workspace.ArtifactsRoot>` cho `AutoTest.Runner` (thay vì chỉ `--project`), đảm bảo chạy được testcase ngoài repo `Tool-QC`.
  - `ReadEnvironmentConfiguration` dùng `workspace.SharedEnvironmentRoot` (có thể `null` ở chế độ standalone workspace, khi đó chỉ đọc `<projectDir>/.env.example` và `<projectDir>/.env`).
- `runner/AutoTest.Web/UiSupport.cs` — **Sửa**: `SaveMessageScan`, `ReadMessageScan` nhận `artifactsRoot` trực tiếp; `CheckConnectionsAsync` chấp nhận `sharedEnvironmentRoot` nullable.
- `tests/AutoTest.FrameworkTests/WebWorkspaceTests.cs` — **Tạo mới** & gọi từ `tests/AutoTest.FrameworkTests/Program.cs`.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* Toàn bộ 20+ HTTP endpoints của `AutoTest.Web`, subprocess invocation sang `AutoTest.Runner` & `AutoTest.Generator`, Playwright E2E.
- *Test Matrix (`WebWorkspaceTests.cs`):*
  1. **Single-project `--workspace <dir>`:** `ListProjects()` trả về đúng 1 project khớp `project.json`; `ArtifactsRoot` là `<dir>/.artifacts`; `SafeProjectDirectory(name)` trả `<dir>`.
  2. **Single-project rejection & path traversal:** `SafeProjectDirectory("other")`, `SafeProjectDirectory("../other")`, `SafeProjectDirectory("a/b")` đều bị từ chối (`BadHttpRequestException` / `InvalidDataException`).
  3. **Multi-project `--projects-root <dir>`:** Liệt kê tất cả thư mục con có `project.json`, sắp xếp A–Z; chặn `../outside` ở `SafeProjectDirectory`.
  4. **Auto-detect `./toolqc`:** Khi không truyền cờ và CWD chứa `./toolqc/project.json`, tự bật `SingleProjectWorkspace`; ngược lại fallback sang `<installRoot>/projects`.
  5. **Report boundary guard:** `IsAllowedReportPath` chấp nhận report trong `<workspace.ArtifactsRoot>/test-runs/...`, từ chối file ngoài `ArtifactsRoot` (ví dụ `../.env` hoặc `C:\Windows\win.ini`).

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 3B: Tách E2E Fixtures khỏi `projects/` & Xác minh Playwright E2E | Simple

**Mục tiêu:** Đưa `api-builder-fixture` ra khỏi `projects/` về thư mục kiểm thử `tests/fixtures/projects/` để `projects/` chỉ còn duy nhất `project-template/`, cập nhật Playwright khởi chạy Web UI với `--projects-root tests/fixtures/projects` và bổ sung test E2E xác minh chế độ `--workspace`.

**Ranh giới SOLID / Tái sử dụng:**
- Tách bạch hoàn toàn thư mục mẫu sản phẩm (`projects/project-template/`) với dữ liệu fixture chỉ phục vụ kiểm thử tự động (`tests/fixtures/projects/`).
- Đảm bảo test tự dọn `project.local.json` tạo ra trong lúc chạy E2E (idempotent test hygiene).

**Files thay đổi:**
- `projects/api-builder-fixture/` $\rightarrow$ **Di chuyển sang** `tests/fixtures/projects/api-builder-fixture/` (chỉ giữ `project.json` và `openapi/openapi.json`, không có `project.local.json`).
- `tests/fixtures/projects/sample-e2e/project.json`, `error-catalogue.json`, `testcases/smoke.json` — **Tạo mới**: fixture E2E gọn nhẹ, schema-v2 chuẩn, không khai báo `apiBuilder` để kiểm thử đầy đủ chuyển đổi locale, selection và thông báo thiếu source local.
- `playwright.config.js` — **Sửa**: chạy `AutoTest.Web` với `--projects-root tests/fixtures/projects --url http://127.0.0.1:5094`.
- `tests/e2e/api-builder.spec.js` — **Sửa**: dùng `'sample-e2e'` và `path.resolve('tests/fixtures/projects/api-builder-fixture')`, thêm `test.afterAll` xóa `project.local.json` nếu phát sinh.
- `tests/e2e/workspace-mode.spec.js` — **Tạo mới**: kiểm tra khởi chạy một instance `AutoTest.Web --workspace tests/fixtures/projects/sample-e2e --url http://127.0.0.1:5095` hiển thị đúng 1 project `sample-e2e` trên UI và tải đúng testcase từ workspace đó.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* `playwright.config.js`, `tests/e2e/*`, thư mục `projects/`.
- *Test Matrix:*
  1. `projects/` chỉ còn duy nhất thư mục con `project-template/`.
  2. `tests/e2e/api-builder.spec.js` pass 100% ở chế độ `--projects-root tests/fixtures/projects`.
  3. `tests/e2e/workspace-mode.spec.js` pass 100% ở chế độ `--workspace` single-project (hiển thị đúng `sample-e2e`, không lộ project khác).
  4. Sau khi chạy `npm run test:e2e`, `git status` không bị bẩn bởi `project.local.json`.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
npm run test:e2e
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 4A: Đóng gói Antigravity/Orca Plugin & Chuyển thể Bộ Skills | Medium

**Mục tiêu:** Đóng gói `Tool-QC` thành một Plugin chuẩn (tương thích Antigravity/Orca, Claude Code, Codex) với `rules/AGENTS.md` siêu mỏng ($\le 40$ dòng) và 4 skill chuẩn trong `skills/toolqc-*` bảo tồn 100% nội dung adversarial từ 8 skill `.codex/skills/api-test-*`.

**Ranh giới SOLID / Tái sử dụng:**
- Tuân thủ đúng chuẩn manifest plugin đã xác minh từ hệ sinh thái `aiagent` (`.antigravity-plugin/plugin.json`, `.claude-plugin/plugin.json`, `.codex-plugin/plugin.json`, `rules/AGENTS.md`, `skills/*/SKILL.md`).
- Tách rõ trách nhiệm từng skill (SRP):
  - `skills/toolqc-init/SKILL.md`: hướng dẫn khởi tạo `./toolqc/` bằng `toolqc init`, cấu hình `.env.example`, `error-catalogue.json`, `safety.productionHosts`.
  - `skills/toolqc-run/SKILL.md`: kế thừa `api-test-reporting` — chạy `toolqc list --json`, `preflight --json`, `run --json-summary`, xử lý exit code `0/1/2/3`, vòng lặp tự sửa 4 nhóm lỗi (`TEST_SCRIPT_ERROR`, `TEST_DATA_ERROR`, `ENVIRONMENT_BLOCKER`, `BACKEND_BUG`), bảo toàn evidence & safety guards.
  - `skills/toolqc-author/SKILL.md`: kế thừa `api-test-orchestrator` — quy trình thiết kế/migrate testcase schema-v2 bắt buộc `coverage` manifest; kèm 6 tài liệu chuyên đề tại `skills/toolqc-author/references/{contract-validation,auth-scope,data-integrity,concurrency,query,lifecycle}.md` kế thừa nguyên vẹn từ 6 skill `.codex/skills/api-test-*`.
  - `skills/toolqc-tools/SKILL.md`: hướng dẫn dùng `toolqc ui`, `AutoTest.HttpStub`, `AutoTest.MessageScanner`, `AutoTest.Generator`.
- Gỡ bỏ `.codex/skills/` cũ sau khi chuyển thể để chỉ còn 1 nguồn sự thật duy nhất (`skills/`).

**Files thay đổi:**
- `.antigravity-plugin/plugin.json`, `.claude-plugin/plugin.json`, `.codex-plugin/plugin.json` — **Tạo mới**: metadata chuẩn (`name: "tool-qc"`, `version: "1.0.0"`, `skills: "./skills/"`, `suggestedPrompts`).
- `rules/AGENTS.md` — **Tạo mới**: $\le 40$ dòng, $\le 3$ KB, định tuyến nhanh sang `skills/toolqc-*` và ghim cứng 4 nguyên tắc an toàn (cấm đọc/in `.env`, cấm `ALLOW_PRODUCTION=true`, bảo toàn dữ liệu không cleanup, bắt buộc evidence thật).
- `skills/toolqc-init/SKILL.md`, `skills/toolqc-run/SKILL.md`, `skills/toolqc-author/SKILL.md`, `skills/toolqc-tools/SKILL.md` — **Tạo mới** (mỗi file $\le 21.000$ byte, có đủ frontmatter YAML, `## Done when:`, `## Next step:`).
- `skills/toolqc-author/references/` (`contract-validation.md`, `auth-scope.md`, `data-integrity.md`, `concurrency.md`, `query.md`, `lifecycle.md`) — **Tạo mới** (bảo toàn 100% quy tắc adversarial từ 6 skill cũ).
- `.codex/skills/` — **Xóa** toàn bộ 8 thư mục `api-test-*` cũ.
- `CLAUDE.md` — **Sửa**: cập nhật tham chiếu từ `.codex/skills/api-test-orchestrator/SKILL.md` sang `skills/toolqc-author/SKILL.md` và cập nhật lệnh mẫu sang `toolqc`.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* Plugin loading của Antigravity/Orca/Claude/Codex, hướng dẫn authoring trong `CLAUDE.md`.
- *Test Matrix (Automated PowerShell validation):*
  1. Tất cả 3 file `plugin.json` parse JSON hợp lệ, trỏ đúng `./skills/`.
  2. `rules/AGENTS.md` thỏa $\le 40$ dòng và $\le 3.072$ byte.
  3. Mọi `skills/*/SKILL.md` thỏa $\le 21.000$ byte, có frontmatter `name`/`description`, có `## Done when:` và `## Next step:`.
  4. Kiểm tra đủ 6 file trong `skills/toolqc-author/references/` tương ứng 6 chuyên đề adversarial và không có link chết.
  5. Không còn thư mục `.codex/skills/`, 0 tham chiếu tới `.codex/skills` hoặc tên dự án cũ.

**Verify bằng:**
```powershell
# Kiểm tra JSON manifest, giới hạn dòng/byte, link references và 0 tham chiếu cũ
Get-ChildItem skills -Filter SKILL.md -Recurse | Select-Object FullName, Length
(Get-Content rules/AGENTS.md).Count
# Nếu máy có CLI Antigravity: agy plugin validate .
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

### Phase 4B: Phân phối Dual Channel (`dotnet tool` + GitHub Actions Release) | Medium

**Mục tiêu:** Đóng gói `AutoTest.Runner` thành `dotnet tool` (`toolqc`) đồng thời thiết lập script cài đặt đa nền tảng và GitHub Actions CI/Release tự động xuất gói `.nupkg` + self-contained single-file binary (`win-x64`, `linux-x64`).

**Ranh giới SOLID / Tái sử dụng:**
- Giữ `AutoTest.Runner.csproj` hỗ trợ song song: `dotnet run` (dev), `dotnet pack` (`PackAsTool=true`, `ToolCommandName=toolqc`), và `dotnet publish --self-contained -p:PublishSingleFile=true`.
- **Lưu ý quan trọng .NET 8:** Giữ `<PublishTrimmed>false</PublishTrimmed>` vì `AutoTest.Abstractions` và `AutoTest.Core` dùng reflection-based `System.Text.Json` serialization — bật trimming sẽ gây lỗi runtime khi parse `project.json`/testcase JSON!

**Files thay đổi:**
- `runner/AutoTest.Runner/AutoTest.Runner.csproj` — **Sửa**: thêm metadata NuGet/Tool (`PackAsTool=true`, `ToolCommandName=toolqc`, `PackageId=ToolQc.Cli`, `Version=1.0.0`, `PublishTrimmed=false`, `Description`, `RepositoryUrl`).
- `scripts/install-cli.ps1` — **Tạo mới**: script Windows hỗ trợ cài `toolqc` từ GitHub Release zip (kèm verify SHA256 và thêm vào User PATH) hoặc fallback cài `dotnet tool`.
- `scripts/install-cli.sh` — **Tạo mới**: script Linux/macOS hỗ trợ cài `toolqc` từ GitHub Release tar.gz (kèm verify SHA256) vào `~/.local/bin` hoặc `dotnet tool`.
- `.github/workflows/tool-qc.yml` — **Sửa**: bổ sung trigger `push`/`pull_request` (giữ `workflow_dispatch`), chạy `dotnet build -c Release`, `AutoTest.FrameworkTests`, kiểm tra zero-legacy references, và Playwright E2E trên fixture sạch.
- `.github/workflows/release-cli.yml` — **Tạo mới**: kích hoạt khi push tag `v*` hoặc `workflow_dispatch`; chạy build + `AutoTest.FrameworkTests` gate $\rightarrow$ `dotnet pack` ra `ToolQc.Cli.<ver>.nupkg` $\rightarrow$ `dotnet publish` self-contained single-file cho `win-x64` và `linux-x64` $\rightarrow$ nén `.zip`/`.tar.gz` + `SHA256SUMS.txt` $\rightarrow$ publish GitHub Release.
- `README.md` — **Sửa**: cập nhật hướng dẫn cài đặt Dual Channel (`dotnet tool`, binary release, Antigravity Plugin) và luồng `toolqc init` $\rightarrow$ `preflight` $\rightarrow$ `run --json-summary` $\rightarrow$ `ui`.

**Gate 1 (`aiagent-test-crafting`) — Blast Radius & Test Matrix:**
- *Blast Radius:* Packaging `AutoTest.Runner.csproj`, CI/CD GitHub Actions pipelines, trải nghiệm cài đặt trên máy mới.
- *Test Matrix (Thực chứng local trên temp dir ngoài repo):*
  1. **`dotnet pack` & local tool install:** `dotnet pack` tạo `.nupkg`; cài vào temp `--tool-path` bằng `dotnet tool install --add-source`; chạy `<temp>/toolqc --help`, `init`, `preflight --json` đạt exit code `0`.
  2. **Self-contained single-file publish (`win-x64`):** `dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`; copy binary sang thư mục tạm hoàn toàn ngoài repo `Tool-QC`; chạy `toolqc.exe init --name smoke-demo`, `toolqc.exe list --json`, `toolqc.exe preflight --json` đạt exit code `0` (xác minh không còn phụ thuộc `projects/` hay reflection bị cắt hỏng).
  3. **YAML & Script syntax validation:** Parse hợp lệ `.github/workflows/tool-qc.yml` và `release-cli.yml`; kiểm tra cú pháp PowerShell của `scripts/install-cli.ps1` bằng `[System.Management.Automation.Language.Parser]::ParseFile`.
  4. **Final full-repo audit:** Chạy lại toàn bộ `dotnet build`, `AutoTest.FrameworkTests`, `npm run test:e2e`, và grep 0 kết quả tên dự án/đường dẫn cũ.

**Verify bằng:**
```powershell
dotnet build ApiAutoTest.sln -c Release
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release
npm run test:e2e
dotnet pack runner/AutoTest.Runner/AutoTest.Runner.csproj -c Release -o .artifacts/nupkg
dotnet publish runner/AutoTest.Runner/AutoTest.Runner.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .artifacts/publish/win-x64
# Smoke test thực tế binary vừa publish tại 1 thư mục temp ngoài repo
```

**Annotation space:**
<!-- Bạn có thể thêm ghi chú hoặc chỉnh sửa ở đây -->

---

## 7. Checklist hoàn thành

- [x] Phase 1A: Gỡ `AutoTest.ProjectAdapters.BeBooking`, cập nhật `ApiAutoTest.sln`, `WorkbookAdapterRegistry` rỗng & `WorkbookRegistryTests`
- [x] Phase 1B: Dọn sạch testcase/docs/logs nội bộ, làm sạch cấu hình & tài liệu, cập nhật `api-builder.spec.js` (0 kết quả grep legacy)
- [x] Phase 2A: `WorkspaceProjectResolver`, `SecretRedactor`, `WorkspaceInitializer` trong `AutoTest.Core` + `WorkspaceTests`
- [x] Phase 2B: CLI `toolqc` (`init`, `list`, `preflight`, `run --json-summary`, `ui`) + exit codes `0/1/2/3` + `CliCommandTests`
- [x] Phase 3A: `WebWorkspaceContext` & nâng cấp `AutoTest.Web` hỗ trợ `--workspace` và `--projects-root` + `WebWorkspaceTests`
- [x] Phase 3B: Di chuyển `api-builder-fixture` sang `tests/fixtures/projects/`, thêm `sample-e2e` & `workspace-mode.spec.js`
- [x] Phase 4A: Plugin manifests, `rules/AGENTS.md` ($\le 40$ dòng), 4 skills `skills/toolqc-*` + 6 references adversarial, xóa `.codex/skills/`
- [x] Phase 4B: `dotnet tool` (`ToolQc.Cli` / `toolqc`), `scripts/install-cli.{ps1,sh}`, workflows CI + Release, verify `pack` & `publish`
- [x] `dotnet build ApiAutoTest.sln -c Release`: 0 errors
- [x] `dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release`: 100% passed
- [x] `npm run test:e2e`: 100% passed
- [x] Grep kiểm tra `be-booking|ops-service|quanghau|sb_hau|BookingCampaign|D:\\works|C:\\Users`: 0 kết quả

---

## 8. Quyết định kiến trúc (Trade-Off & Design Choices)

| Quyết định | Lý do chọn | Thay vì |
|---|---|---|
| Đặt `WorkspaceProjectResolver`, `SecretRedactor`, `WorkspaceInitializer` vào `src/AutoTest.Core/` | Cả `AutoTest.Runner` và `AutoTest.Web` đã tham chiếu `AutoTest.Core`; chia sẻ trực tiếp không sinh project mới, không đảo dependency (DIP/YAGNI). | Tạo project mới `AutoTest.Workspace` (thêm overhead solution) hoặc nhân bản logic ở cả Runner và Web (vi phạm DRY/SRP). |
| Nhúng template starter của `toolqc init` trong `WorkspaceInitializer.cs` | Khi chạy từ `dotnet tool` toàn cục hoặc self-contained single-file binary, thư mục `projects/project-template/` không tồn tại trên ổ đĩa. | Đọc file từ `../../projects/project-template/` (chỉ chạy được trong repo checkout, gãy ngay trên máy cài binary). |
| Chặn auto-walk `./toolqc` tại ranh giới `.git` | Tránh trường hợp dev mở một repo chưa có `toolqc/` lại nhận nhầm `./toolqc/` nằm ở thư mục cha trên ổ đĩa. | Walk vô hạn lên tới gốc ổ đĩa `C:\` hoặc `/` (rủi ro chạy nhầm project khác). |
| Tách `InstallRoot` vs `ArtifactsRoot` trong `WebWorkspaceContext` và truyền `--project-dir` sang `AutoTest.Runner` | `AutoTest.Web` vừa phải tìm binary `AutoTest.Runner`/`AutoTest.Generator` tại nơi cài đặt Tool-QC, vừa phải ghi lịch sử/báo cáo vào `<target-repo>/toolqc/.artifacts/`. | Giữ 1 biến `root` duy nhất (làm gãy khả năng chạy Web UI trên dự án ngoài repo Tool-QC). |
| Di chuyển `api-builder-fixture` sang `tests/fixtures/projects/` và khởi chạy Playwright với `--projects-root` | Giữ `projects/` sạch tuyệt đối (chỉ còn `project-template/`) đồng thời kiểm thử thật chế độ `--projects-root` trong CI. | Để lẫn fixture test trong `projects/` như một dự án thật. |
| Đặt 6 chuyên đề adversarial làm `skills/toolqc-author/references/*.md` thay vì 8 top-level skills rời | Giữ index top-level gọn đúng 4 entrypoints (`init`, `run`, `author`, `tools`) như yêu cầu, mỗi `SKILL.md` nhỏ gọn ($\ll 21$ KB) nhưng bảo tồn 100% quy tắc kiểm thử sâu. | Nhồi toàn bộ 8 file vào 1 `SKILL.md` khổng lồ hoặc để song song `.codex/skills` gây trùng lặp nguồn sự thật. |
| Đặt `<PublishTrimmed>false</PublishTrimmed>` cho single-file publish | `AutoTest.Abstractions` / `AutoTest.Core` dùng reflection `System.Text.Json`; giữ không trim đảm bảo ổn định 100% mà không phải rewrite toàn bộ DTO sang source generator trong đợt này. | Bật trimming (rủi ro crash `JsonSerializer` ở runtime trên binary release). |
| Cung cấp đủ 3 manifest (`.antigravity-plugin/plugin.json`, `.claude-plugin/plugin.json`, `.codex-plugin/plugin.json`) | Đồng bộ chuẩn thực tế của plugin `aiagent` trong môi trường Antigravity/Orca, giúp cài 1 repo dùng được trên cả Antigravity, Claude Code và Codex. | Chỉ tạo 1 file lẻ không chuẩn hóa theo loader của từng IDE/Agent. |

---

## 9. Rủi ro, Quy tắc Git & Lưu ý vận hành

- **Quy tắc Git bắt buộc:**
  - Chỉ tạo branch refactor mới (ví dụ `git checkout -b refactor/workspace-plugin-cli`) ở đầu Phase 1A **sau khi user duyệt plan và yêu cầu implement**.
  - Tuyệt đối giữ nguyên nhánh gốc chứa `be-booking` và `ops-service`; không `git commit`, `git push`, hay force-push nếu user chưa yêu cầu rõ.
- **Rủi ro stdout ô nhiễm ở `--json-summary`:**
  - `RunnerEngine` hiện có `Console.WriteLine("[GIỮ DỮ LIỆU] ...")` khi testcase khai báo `cleanup`. Bắt buộc phải tiêm callback log (chuyển sang `Console.Error` hoặc im lặng khi `--json-summary` bật) để `stdout` luôn là 1 object JSON sạch duy nhất.
- **Rủi ro file lock trên Windows khi build/test:**
  - Nếu `AutoTest.Web` đang chạy ngầm trên cổng 5080/5094, `dotnet build` có thể gặp lỗi lock file DLL/EXE. Khi implement cần kiểm tra tiến trình `AutoTest.Web` trước khi build hoặc áp dụng quy trình `infra-dotnet-build-recovery`.
- **Rủi ro `toolqc ui` ở chế độ standalone binary:**
  - Bản phát hành `toolqc` CLI độc lập không nhúng toàn bộ ASP.NET Core `AutoTest.Web` trong cùng 1 EXE; `UiCommandLauncher` cần báo thông điệp rõ ràng (exit code `2`) hướng dẫn đặt `TOOLQC_HOME` nếu người dùng gọi `toolqc ui` mà chưa có `AutoTest.Web` kèm theo.
- **Vệ sinh fixture E2E:**
  - `ApiBuilderProjectConfiguration.SaveLocalSourcePath` ghi `project.local.json` vào thư mục dự án khi người dùng nạp local source. Test `api-builder.spec.js` bắt buộc dọn file này sau khi chạy và `.gitignore` cần ignore `tests/fixtures/**/project.local.json`.
- **Ràng buộc `project.json` tối thiểu cho `project-template`:**
  - `AutoTest.FrameworkTests` (dòng 38–41) đọc trực tiếp `projects/project-template/project.json` và kiểm tra `templateCatalogue.Entries.Count == 0`. Không được xóa `errorCatalogue` khỏi `project-template`.

---

## Pre-Implementation Gate

> **BẮT BUỘC.** `implement-agent` chỉ bắt đầu thực thi khi mọi mục dưới đây là `[x]`. Chỉ người dùng được tick; Plan Agent để trống khi mới ghi file.

- [x] Requirement `docs/requirements/toolqc-workspace-plugin-requirement.md` ở trạng thái `Approved` và không còn mục `OPEN (BLOCKING)` của `flow-spec-review`
- [x] Không còn câu hỏi tồn đọng chặn trong requirement
- [x] Data & Storage Contract Baseline (không thay đổi schema CSDL; đã chốt Workspace Layout, CLI JSON Contract, Exit Codes) đã được user duyệt
- [x] Gate 1 (`aiagent-test-crafting`): Blast Radius và ma trận test case cho cả 8 phase đã được user xem xét & chốt
- [x] User xác nhận phạm vi xóa sạch dữ liệu nghiệp vụ trên branch refactor mới (nhánh cũ giữ nguyên; không tự commit/push)
- [x] Plan đã được user review/annotate và đồng ý bắt đầu implement từ Phase 1A

---

*File này là output của Plan Agent.  
Bước tiếp theo: bạn review, annotate trực tiếp vào file, sau đó gọi implement-agent với file plan này.*
