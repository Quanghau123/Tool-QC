# Báo Cáo Giao Việc: Tool-QC Project-Local Workspace, CLI `toolqc` & Antigravity Plugin - 2026-12-10

## Metadata

- **File:** `docs/report/toolqc-workspace-plugin-delivery-report-2026-12-10.md`
- **Artifact group slug:** `toolqc-workspace-plugin`
- **Ngày tạo:** `2026-12-10`
- **Ngày cập nhật:** `2026-12-10`
- **Status:** `Done`
- **Task/phase:** `Phase 1A – Phase 4B (Full Implementation)`
- **Repo/module:** `Tool-QC` (`AutoTest.Core`, `AutoTest.Runner`, `AutoTest.Web`, `AutoTest.Generator`, `AutoTest.FrameworkTests`, `tests/e2e`, Plugin bundle, CI/Release)
- **Người đọc nên tiếp tục từ:** Xem diff trên nhánh `refactor/workspace-plugin-cli`, quyết định commit/push hoặc tách repo GitHub lịch sử sạch nếu xuất bản công khai.

## 1. Trạng Thái Tổng Quan

- **Mục tiêu:** Làm sạch toàn bộ dữ liệu testcase/adapter nghiệp vụ khỏi `Tool-QC`, chuyển sang mô hình **Project-Local Workspace (`./toolqc/`)**, xây dựng CLI `toolqc` (`init`, `list`, `preflight`, `run --json-summary`, `ui`), nâng cấp `AutoTest.Web` theo workspace, và đóng gói Antigravity/Orca/Claude/Codex Plugin kèm phân phối Dual Channel (`dotnet tool` + GitHub Releases self-contained binary).
- **Kết quả hiện tại:** `Done` — hoàn thành đủ 8/8 phase trên nhánh mới `refactor/workspace-plugin-cli`, giữ nguyên hoàn toàn nhánh `main`; toàn bộ build, framework tests, live-process CLI tests, Web workspace tests, Playwright E2E, `dotnet pack` + `dotnet tool install`, `dotnet publish` single-file `win-x64`, `agy plugin validate` và zero-legacy grep audit đều đạt 100%.
- **Phần quan trọng đã xong:** Dọn sạch 100% dữ liệu nghiệp vụ và coupling; xây 3 shared core boundaries (`WorkspaceProjectResolver`, `SecretRedactor`, `WorkspaceInitializer`); hoàn thiện CLI `toolqc` và `WebWorkspaceContext`; tách fixture E2E ra khỏi `projects/`; đóng gói plugin + 4 skills + 6 references adversarial; cấu hình Dual Channel distribution + CI/Release workflows.
- **Phần còn thiếu/blocker:** `N/A` (không tự `git commit` / `git push` theo quy tắc an toàn).
- **Khuyến nghị bước tiếp theo:** Rà soát `git status` trên nhánh `refactor/workspace-plugin-cli`; nếu xuất bản lên GitHub công khai/share ngoài nhóm, tạo repo sạch không mang theo lịch sử git của nhánh `main` cũ.

## 2. Nguồn Đã Dùng

| Nguồn | Vai trò | Đã đọc/xác minh | Ghi chú |
|---|---|---|---|
| `docs/requirements/toolqc-workspace-plugin-requirement.md` | Requirement | Có | Approved, 9 Business Rules (BR-01..BR-09) |
| `docs/plans/toolqc-workspace-plugin-plan.md` | Plan | Có | Approved, 8 phases + Gate 1 test matrices |
| `CLAUDE.md` & `AGENTS.md` | Repo rules | Có | Code quality, SOLID, evidence integrity, safety guards |
| `src/AutoTest.Core/*`, `runner/AutoTest.Runner/*`, `runner/AutoTest.Web/*`, `runner/AutoTest.Generator/*` | Code | Có | Verified before reuse & refactored along SRP/DIP boundaries |
| `.codex/skills/api-test-*` | Legacy skills | Có | Đã chuyển thể 100% sang `skills/toolqc-*` + `references/` và xóa bản cũ |

## 3. Phạm Vi Task/Phase

- **Mục tiêu:** Chuyển `Tool-QC` thành bộ công cụ kiểm thử độc lập, sạch dữ liệu nghiệp vụ, cài 1 lần dùng cho mọi dự án đích.
- **Acceptance criteria / expected outcome:** `LEGACY_HITS=0`, `dotnet build` 0 errors/0 warnings, `AutoTest.FrameworkTests` pass 100%, `npm run test:e2e` pass 2/2, `dotnet pack` & `dotnet publish` smoke test pass ở thư mục tạm ngoài repo, `agy plugin validate` pass.
- **Trong scope:** Phase 1A, 1B, 2A, 2B, 3A, 3B, 4A, 4B theo plan đã duyệt.
- **Ngoài scope:** Xây dựng MCP Server; di chuyển testcase `be-booking`/`ops-service` sang repo backend; thay đổi giao thức transport core; `git commit`/`git push`.
- **Assumption đã dùng:** `N/A` (tất cả 4 quyết định phạm vi đã được user xác nhận trước khi lập plan).

## 4. Công Việc Đã Hoàn Thành

| Hạng mục | Task/AC liên quan | File/module đã đổi | Verify riêng | Ghi chú |
|---|---|---|---|---|
| Phase 1A: Gỡ `BeBooking` adapter & giữ lõi `Workbooks` | BR-01, BR-07 | Xóa `src/AutoTest.ProjectAdapters.BeBooking/`, cập nhật `ApiAutoTest.sln`, `AutoTest.Generator`, `WorkbookAdapterRegistry`, `WorkbookImportService`, thêm `WorkbookRegistryTests.cs` | Pass | `dotnet build` 0 errors, `FrameworkTests` pass |
| Phase 1B: Dọn sạch dữ liệu nghiệp vụ, logs & docs | BR-01, BR-09 | Xóa `projects/be-booking`, `projects/ops-service`, `docs/{BA,defects,tdq,test-*,workinglog}`, `.tdq-worktrees`, logs/bak; làm sạch `.env.example`, `.gitignore`, `package.json`, `toolqc.ps1`, `index.html`, docs | Pass | `LEGACY_HITS=0`, `project-template` preflight 8/8 |
| Phase 2A: Core workspace & redaction boundaries | BR-02, BR-03, BR-04 | Thêm `WorkspaceProjectResolver.cs`, `SecretRedactor.cs`, `WorkspaceInitializer.cs`; sửa `Configuration.cs`, `RunnerEngine.cs`; thêm `WorkspaceTests.cs` | Pass | Chặn vượt `.git`, path traversal & mask cả secret động |
| Phase 2B: CLI `toolqc` subcommands & JSON summary | BR-04, BR-05 | Thêm `CliArguments.cs`, `RunnerJsonSummaryWriter.cs`, `UiCommandLauncher.cs`; sửa `runner/AutoTest.Runner/Program.cs`; thêm `CliCommandTests.cs` | Pass | Verify bằng process thật + loopback `HttpListener` |
| Phase 3A: Workspace-aware `AutoTest.Web` | BR-02, BR-03, BR-04 | Thêm `WebWorkspaceContext.cs`; sửa `runner/AutoTest.Web/Program.cs`, `UiSupport.cs`; thêm `WebWorkspaceTests.cs` | Pass | Hỗ trợ `--workspace` & `--projects-root`, fix `ResolveWebContentRoot()` |
| Phase 3B: Tách fixture E2E khỏi `projects/` | BR-01, BR-02 | Dời `api-builder-fixture` sang `tests/fixtures/projects/`, thêm `sample-e2e`, sửa `playwright.config.js` & `api-builder.spec.js`, thêm `workspace-mode.spec.js` | Pass | `projects/` chỉ còn duy nhất `project-template/`; E2E `2 passed` |
| Phase 4A: Đóng gói Plugin & chuyển thể Skills | BR-06 | Thêm `.{antigravity,claude,codex}-plugin/plugin.json`, `rules/AGENTS.md` (15 dòng / 1.288 byte), 4 `skills/toolqc-*/SKILL.md`, 6 `references/*.md`; xóa `.codex/skills/` | Pass | `agy plugin validate` pass (4 skills, 1 rule) |
| Phase 4B: Phân phối Dual Channel & CI/Release | BR-08 | Cập nhật `AutoTest.Runner.csproj` (`ToolQc.Cli`/`toolqc`), thêm `scripts/install-cli.{ps1,sh}`, sửa `.github/workflows/tool-qc.yml`, thêm `release-cli.yml`, cập nhật `README.md` | Pass | `dotnet tool` & single-file `win-x64` EXE pass ở thư mục tạm ngoài repo |

## 5. Công Việc Chưa Hoàn Thành

| Hạng mục còn thiếu | Lý do | Cần bổ sung gì để hoàn tất | Ai/điều kiện phụ thuộc | Mức độ |
|---|---|---|---|---|
| `git commit` / `git push` / phát hành tag `v1.0.0` | Quy tắc an toàn: không tự commit/push khi user chưa yêu cầu | User kiểm tra diff, commit trên nhánh mới hoặc đẩy sang repo GitHub sạch | User | Low |

## 6. Build/Test Đã Chạy

| Command | Kết quả | Evidence/lỗi chính | Ghi chú |
|---|---|---|---|
| `dotnet build ApiAutoTest.sln -c Release` | Pass | `Build succeeded. 0 Warning(s), 0 Error(s)` | Toàn bộ 22 project |
| `dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release --no-build` | Pass | `Framework tests passed: 80` (+ `WorkbookRegistryTests`, `WorkspaceTests`, `CliCommandTests`, `WebWorkspaceTests`) | Chạy kèm process thật `AutoTest.Runner.dll` + loopback HTTP |
| `npm run test:e2e` | Pass | `2 passed (9.3s)` (`workspace-mode.spec.js`, `api-builder.spec.js`) | Kiểm chứng cả `--projects-root` và `--workspace` |
| `dotnet pack` + `dotnet tool install --tool-path <temp> ToolQc.Cli` + `toolqc init/list/preflight --json` | Pass | `DOTNET_TOOL_SMOKE=OK`, `passed: true`, `issueCount: 0` | Chạy cô lập tại temp dir ngoài repo |
| `dotnet publish -r win-x64 --self-contained -p:PublishSingleFile=true` + `toolqc.exe init/preflight --json` | Pass | `SINGLE_FILE_BINARY_SMOKE=OK`, `passed: true`, `issueCount: 0` | Chạy cô lập tại temp dir ngoài repo |
| `agy plugin validate D:\works\projects\Tool-QC` | Pass | `skills 4 · rules 1 · Validation passed` (2 cảnh báo thông tin về `.mcp.json` và `AGENTS.md` ở root dành cho local dev) | Plugin schema hợp lệ |
| PowerShell AST check `scripts/install-cli.ps1` | Pass | `POWERSHELL_AST=OK` | 0 parse errors |
| Legacy grep audit toàn repo | Pass | `FINAL_LEGACY_HITS=0` | 0 kết quả cho tên dự án & đường dẫn cũ |

## 7. Manual Verification

| Test case | Bước đã chạy | Kết quả | Evidence | Còn thiếu |
|---|---|---|---|---|
| Standalone CLI experience ngoài repo | Cài `ToolQc.Cli` vào temp dir & copy `toolqc.exe` single-file sang temp dir, chạy `init`, `list --json`, `preflight --json` | Pass | JSON hợp lệ, exit code `0`, `passed: true` | N/A |
| Web UI single-project `--workspace` | Khởi chạy `AutoTest.Web.dll --workspace tests/fixtures/projects/sample-e2e` qua Playwright | Pass | `#project` chỉ có đúng 1 option `sample-e2e` và hiện đúng testcase | N/A |

## 8. Unit Test / Coverage Note

- **Unit test thêm/sửa:**
  - `tests/AutoTest.FrameworkTests/WorkbookTests/WorkbookRegistryTests.cs`
  - `tests/AutoTest.FrameworkTests/WorkspaceTests.cs`
  - `tests/AutoTest.FrameworkTests/CliCommandTests.cs`
  - `tests/AutoTest.FrameworkTests/WebWorkspaceTests.cs`
  - `tests/e2e/workspace-mode.spec.js` & `tests/e2e/api-builder.spec.js`
- **Business rule đã cover:** BR-01..BR-08 (workspace priority, `.git` boundary, path traversal, prefix spoofing, init idempotency, schema-v2 starter preflight, exit codes `0/1/2/3`, JSON stdout hygiene, secret redaction cho key tĩnh & động, destructive guard, Web dual-mode & report boundary guard, dual-channel packaging).
- **Logic chưa cover:** `linux-x64` binary runtime execution chưa chạy trực tiếp trên host Windows (chỉ chạy cấu hình workflow `release-cli.yml` trên `ubuntu-latest` khi đẩy tag).
- **Lý do không thêm test nếu không có:** `N/A`.

## 9. Migration / Schema Note

- **Có đổi schema/entity/ORM config không:** `Không`
- **Migration file do agent tạo:** `Không`
- **User cần tự chạy migration:** `N/A`
- **Verify phụ thuộc migration:** `Không`

## 10. Rủi Ro Và Ảnh Hưởng Hệ Thống

| Rủi ro/ảnh hưởng | Khu vực bị ảnh hưởng | Mức độ | Bằng chứng | Cách giảm thiểu |
|---|---|---|---|---|
| Lịch sử Git nhánh `main` vẫn chứa commit cũ của `be-booking`/`ops-service` | Xuất bản GitHub public | Medium | `git branch -a` | Nếu đẩy lên repo GitHub công khai/share ngoài nhóm, tạo repo mới (hoặc orphan branch) từ trạng thái sạch hiện tại thay vì push lịch sử nhánh `main`. |
| `toolqc ui` ở bản standalone single-file binary không nhúng `AutoTest.Web` | Trải nghiệm `toolqc ui` | Low | `UiCommandLauncher.cs` | Đã trả thông điệp rõ ràng + exit code `2` hướng dẫn cấu hình `TOOLQC_HOME`. |

### Cảnh Báo Hàm / Logic Tái Sử Dụng Có Vấn Đề Tiềm Ẩn (Reused Code Latent Issues)

| File / Class / Method | Vấn đề tiềm ẩn / Bug logic phát hiện | Phạm vi ảnh hưởng (Caller mới & cũ) | Trạng thái xử lý | Khuyến nghị tiếp theo |
|---|---|---|---|---|
| `src/AutoTest.Http/HttpStepExecutor.cs::ctor` | Gọi `environment.Require(project.BaseUrlVariable)` ngay trong constructor kể cả khi chỉ chạy no-network preflight (`--preflight-only`), làm crash preflight trên workspace mới chưa có `.env`. | `AutoTest.Runner` (preflight) | Đã bọc `PreflightEnvironmentStore` cục bộ cho pha preflight tĩnh trong `runner/AutoTest.Runner/Program.cs` | Cân nhắc hỗ trợ no-network validation constructor trong `HttpStepExecutor` ở đợt refactor sâu hơn nếu cần. |
| `runner/AutoTest.Web/Program.cs::CreateBuilder` | Dùng mặc định `ContentRootPath = CWD` khiến `wwwroot` trả 404 khi gọi `dotnet AutoTest.Web.dll` từ thư mục khác (như `toolqc ui` đứng từ repo backend). | `AutoTest.Web` & `toolqc ui` | Đã sửa trực tiếp bằng `WebWorkspaceContext.ResolveWebContentRoot()` và kiểm chứng bằng `tests/e2e/workspace-mode.spec.js` | Đã xử lý triệt để. |
| `src/AutoTest.Core/RunnerEngine.cs::RunAsync` | Ghi `Console.WriteLine("[GIỮ DỮ LIỆU]...")` trực tiếp ra `stdout`, có thể làm hỏng JSON output khi chạy chế độ `--json-summary`. | `AutoTest.Runner --json-summary` | Đã tiêm optional `Action<string>? log = null` vào `RunnerEngine` và kiểm chứng bằng `CliCommandTests` | Đã xử lý triệt để. |

## 11. Artifact Liên Quan Đã Cập Nhật

| Artifact | Path | Trạng thái | Ghi chú |
|---|---|---|---|
| BA | `N/A` | Not needed | Không có tài liệu BA nghiệp vụ riêng |
| Brainstorm | `N/A` | Not needed | Đã chốt trực tiếp trong hội thoại |
| Requirement | `docs/requirements/toolqc-workspace-plugin-requirement.md` | Updated | Approved, BR-01..BR-09 |
| Plan | `docs/plans/toolqc-workspace-plugin-plan.md` | Updated | Đã tick đủ 8/8 phase & checklist |
| Delivery Report | `docs/report/toolqc-workspace-plugin-delivery-report-2026-12-10.md` | Updated | File hiện tại |

## 12. Artifact Consistency / Clarification Sync

| Check | Kết quả | Evidence | Ghi chú |
|---|---|---|---|
| Requirement/plan cùng slug đã sync | Pass | `toolqc-workspace-plugin` | Khớp 100% slug và phạm vi 4 phase / 8 sub-phases |
| Không còn stale field/route/AC cũ | Pass | `FINAL_LEGACY_HITS=0` | 0 tham chiếu tới dự án/đường dẫn cũ |
| Report phản ánh decision mới nhất | Pass | 4 quyết định A1–A4 | Nhánh refactor mới, giữ `AutoTest.Workbooks` rỗng, làm trọn gói cả `AutoTest.Web`, Dual Channel distribution |
| User clarification đã được ghi lại | Pass | `docs/requirements/toolqc-workspace-plugin-requirement.md` | Ghi đầy đủ trong Business Context & Business Rules |

## 13. Git Status Tóm Tắt

```text
Current branch: refactor/workspace-plugin-cli (main untouched)
Total changed/untracked entries: 106 (xóa dữ liệu nghiệp vụ/adapter cũ + thêm Core workspace, CLI toolqc, Web workspace, fixtures sạch, Plugin bundle, scripts/workflows & docs)
```

## 14. Kết Luận Và Bước Tiếp Theo

1. Kiểm tra lại `git status` / `git diff --stat` trên nhánh `refactor/workspace-plugin-cli` và quyết định commit.
2. Cài thử cục bộ trên máy bằng `.\scripts\install-cli.ps1 -Method local-source`, sau đó mở 1 repo backend và chạy `toolqc init --name <service>` $\rightarrow$ `toolqc preflight --json` $\rightarrow$ `toolqc ui`.
3. Khi sẵn sàng đưa lên GitHub để chia sẻ cho người khác: tạo repo mới sạch (hoặc orphan commit không mang lịch sử nhánh `main` chứa testcase nội bộ) rồi đẩy tag `v1.0.0` để kích hoạt `.github/workflows/release-cli.yml`.

### Retrospective & Agent Pitfalls
- **Pitfall ghi nhận:** Khi `dotnet run --project <subproject>` chạy từ repo root, CWD của process con có thể đổi về thư mục project khiến đường dẫn tương đối (`--projects-root tests/fixtures/projects`) bị lệch; đồng thời `WebApplication.CreateBuilder(args)` cần đặt `ContentRootPath` rõ ràng để phục vụ `wwwroot` khi chạy từ thư mục dự án khác. Cả hai đã được xử lý triệt để và khóa bằng test E2E `workspace-mode.spec.js`.
- **Action item cho phase sau:** Nếu sau này muốn phát hành `AutoTest.Web` đi kèm `toolqc` binary để chạy `toolqc ui` hoàn toàn không cần `TOOLQC_HOME`, có thể đóng gói zip bundle gồm cả `toolqc` + `AutoTest.Web`.

## 15. Checklist Trước Khi Lưu

- [x] Tên file đúng `docs/report/toolqc-workspace-plugin-delivery-report-2026-12-10.md`.
- [x] Dùng cùng `artifact-group-slug` (`toolqc-workspace-plugin`) với requirement và plan.
- [x] Status `Done` phản ánh đúng thực tế verify toàn phần.
- [x] Artifact consistency/clarification sync đã pass.
- [x] Git status đã ghi tóm tắt rõ ràng, không tự commit/push.
- [x] Có next steps cụ thể.
