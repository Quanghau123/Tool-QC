# Tool-QC Project-Local Workspace, CLI & Antigravity Plugin

**Ngày tạo:** 2026-12-10
**Tác giả:** BA / Architect
**Artifact group slug:** `toolqc-workspace-plugin`
**Trạng thái:** Approved (đã chốt 4 quyết định kiến trúc với người dùng)

---

## 1. Business Context

### Vấn đề đang giải quyết
Hiện tại `Tool-QC` đang trộn lẫn giữa **framework/công cụ kiểm thử dùng chung** với **dữ liệu testcase nghiệp vụ nội bộ** (`projects/be-booking`, `projects/ops-service`, `src/AutoTest.ProjectAdapters.BeBooking`, `docs/BA`, working logs, các file log/backup local). Ngoài ra, cả CLI runner lẫn Web UI đều giả định cứng thư mục dự án phải nằm trong `<tool-root>/projects/<name>`. Điều này gây ra 4 hạn chế lớn:
1. Khó chia sẻ `Tool-QC` lên GitHub hoặc cài sang máy khác vì dính chặt dữ liệu nghiệp vụ nội bộ.
2. AI Agent đang làm việc trên các repository backend (`ops-service`, `be-booking`, ...) không thể gọi `Tool-QC` mượt mà theo mô hình project-local mà phải phụ thuộc đường dẫn cứng ngoài workspace.
3. Testcase tách khỏi repository mã nguồn backend nên dễ lệch contract mỗi khi API thay đổi.
4. Output console của runner chưa có chế độ JSON tóm tắt cho AI Agent, buộc phải đọc file báo cáo HTML nặng khi chẩn đoán lỗi.

### Mục tiêu kinh doanh
Chuyển `Tool-QC` thành một **bộ công cụ kiểm thử độc lập, sạch dữ liệu nghiệp vụ** theo mô hình **Project-Local Workspace** (tương tự Playwright/k6/Bruno), đóng gói kèm **CLI `toolqc`**, **Web UI theo workspace**, và **Antigravity/Orca Plugin** để cài 1 lần từ GitHub và dùng cho mọi dự án trên mọi máy.

### Phạm vi

**Trong scope:**
1. **Làm sạch triệt để repository (trên branch refactor mới):**
   - Gỡ bỏ toàn bộ dữ liệu testcase nghiệp vụ (`projects/be-booking`, `projects/ops-service`), adapter nghiệp vụ riêng (`src/AutoTest.ProjectAdapters.BeBooking` và bộ test riêng của nó), tài liệu/log nội bộ (`docs/BA`, `docs/defects`, `docs/tdq`, `docs/test-plans`, `docs/test-report`, `docs/test-reports`, `docs/workinglog`, `.tdq-worktrees`, các file `.log`/`.bak` ở root).
   - Giữ lại khung `src/AutoTest.Workbooks` dùng chung với registry rỗng (mở rộng được cho adapter tương lai).
   - Bảo toàn toàn bộ shared engine, `project-template`, và fixture kiểm thử chung (`api-builder-fixture` được tách/chuẩn hóa sạch, không phụ thuộc `ops-service`).
2. **Mô hình Project-Local Workspace & CLI `toolqc`:**
   - Hỗ trợ khởi tạo thư mục `toolqc/` trực tiếp trong bất kỳ repository dự án nào (`toolqc init`).
   - Hỗ trợ tự nhận diện workspace `./toolqc` từ thư mục làm việc hiện tại hoặc qua `--project-dir <path>`, đồng thời giữ fallback tương thích với `--projects-root` / `TOOLQC_HOME` nếu cần.
   - Bổ sung đầy đủ lệnh CLI cốt lõi cho cả người và AI Agent: `init`, `list`, `preflight`, `run` (có `--json-summary`), và `ui`.
3. **Nâng cấp Web UI (`AutoTest.Web`):**
   - Chạy được theo chế độ single-project workspace (`--workspace ./toolqc`) bên cạnh chế độ thư mục nhiều project (`--projects-root`) để dùng trực tiếp trên từng dự án đích.
4. **Đóng gói Antigravity/Orca Plugin & Phân phối qua GitHub:**
   - Bổ sung cấu trúc plugin chuẩn (`plugin.json`, `rules/AGENTS.md` tối giản, bộ `skills/toolqc-*` kế thừa và chuẩn hóa 8 skill từ `.codex/skills/api-test-*`).
   - Hỗ trợ đóng gói & phân phối CLI `toolqc` theo cả hai kênh: **`dotnet tool`** (gọn nhẹ với .NET 8 SDK) và **GitHub Actions Release** xuất **self-contained binary** (chạy độc lập trên máy không cài .NET SDK).
5. **Làm sạch tài liệu & quy chuẩn hướng dẫn:**
   - Cập nhật `README.md`, `CLAUDE.md`, `AGENTS.md`, `package.json`, `toolqc.ps1`, `.gitignore`, `.github/workflows/` để không còn tham chiếu tới `ops-service`, `be-booking`, hoặc đường dẫn local của cá nhân.

**Ngoài scope:**
- Không xây dựng MCP Server cho `Tool-QC` trong đợt này (giữ sẵn điểm mở rộng `mcp_config.json` trong cấu trúc plugin nếu tương lai cần).
- Không di chuyển hay tích hợp sẵn testcase `be-booking` / `ops-service` vào các repository backend khác (người dùng tự quyết định thời điểm mang sang từ branch cũ).
- Không thay đổi giao thức thực thi core của HTTP / PostgreSQL / Redis / Elasticsearch / MQTT / HttpStub / UnitX / LoadTesting trừ các phần đọc đường dẫn workspace và xuất JSON tóm tắt.
- Không tự ý commit, push lên remote hoặc tạo pull request nếu người dùng chưa yêu cầu.

---

## 2. Actors

| Actor | Vai trò | Quyền hạn |
| --- | --- | --- |
| **Developer / QC Engineer** | Người cài `toolqc`, khởi tạo `toolqc/` trong dự án đích, viết và chạy regression/UI | Khởi tạo workspace, chỉnh `project.json`/`testcases/*.json`/`.env` local, chạy CLI hoặc Web UI trên môi trường local/test |
| **AI Agent (Antigravity / Orca / Codex / Claude)** | Tác nhân tự động đọc skill từ Plugin, chạy `list`/`preflight`/`run --json-summary`, viết/sửa testcase schema-v2 | Gọi CLI `toolqc`, đọc JSON tóm tắt đã redact secret; bị cấm đọc/in giá trị `.env` và bị cấm bật `ALLOW_PRODUCTION=true` |
| **CI/CD Runner (GitHub Actions)** | Tự động build, kiểm thử framework và phát hành gói `dotnet tool` + self-contained binary | Chạy build/test framework trên môi trường sạch không phụ thuộc dữ liệu nội bộ, đăng tải release artifacts khi có tag |

---

## 3. Business Rules

| Mã | Quy tắc | Ví dụ |
| --- | --- | --- |
| BR-01 | **Zero Business Data in Tool Repo:** Repository `Tool-QC` không được chứa testcase, tài liệu BA, adapter riêng, tên dự án nội bộ (`be-booking`, `ops-service`), hay đường dẫn máy cá nhân (`D:\works\...`, `C:\Users\...`). | Mọi kiểm tra tìm kiếm `be-booking`, `ops-service`, `C:\Users\quanghau` trên mã nguồn và docs đều trả về 0 kết quả (trừ tài liệu lịch sử nếu có chỉ định riêng). |
| BR-02 | **Project-Local Isolation:** Mọi file cấu hình, testcase, error catalogue, `.env` và báo cáo (`.artifacts/`) của một dự án đích phải nằm gọn bên trong thư mục workspace của dự án đó (mặc định `./toolqc/`). | Chạy `toolqc run` tại `repo-backend/` sẽ đọc `./toolqc/project.json`, `./toolqc/.env` và xuất báo cáo tại `./toolqc/.artifacts/test-runs/`. |
| BR-03 | **Deterministic Workspace Resolution:** Thứ tự phân giải thư mục project luôn là: (1) `--project-dir <path>` tường minh $\rightarrow$ (2) `./toolqc/project.json` từ CWD (hoặc đi ngược lên tối đa đến repo root) $\rightarrow$ (3) `--projects-root` / `$env:TOOLQC_HOME/projects/<--project>`. | Khi đứng trong `repo-backend/src/Api`, chạy `toolqc list` tự tìm thấy `repo-backend/toolqc/project.json`. |
| BR-04 | **Secret Redaction & Safety Guards Preserved:** Mọi cơ chế bảo vệ sẵn có (`ALLOW_PRODUCTION=false`, `ALLOW_DESTRUCTIVE_TESTS=false`, `productionHosts`, ưu tiên OS env > `.env`, che giấu token/password/connection string) phải được giữ nguyên 100% ở cả chế độ CLI thường, `--json-summary` và Web UI. | Output `--json-summary` tuyệt đối không chứa `Authorization` header, login password hay chuỗi kết nối DB/Redis. |
| BR-05 | **Machine-Readable Contract & Stable Exit Codes:** Lệnh CLI chuẩn hóa exit code: `0` = Thành công/PASS, `1` = Có testcase FAIL, `2` = Lỗi cấu hình/không tìm thấy workspace hoặc case, `3` = Lỗi preflight schema-v2/catalogue. | Khi preflight thiếu `coverage`, `toolqc preflight --json` trả về JSON danh sách lỗi và exit code `3`. |
| BR-06 | **Plugin Context Discipline:** File `rules/AGENTS.md` của Plugin phải giữ dung lượng siêu gọn ($\le 40$ dòng, $\le 3$ KB), chỉ định tuyến sang skills và nhắc safety guard; toàn bộ quy trình chi tiết nằm trong `skills/*/SKILL.md` (mỗi `SKILL.md` $\le 21.000$ byte). | Khi mở một hội thoại không liên quan đến test, plugin chỉ nạp rule mỏng thay vì 448 dòng hướng dẫn. |
| BR-07 | **Preserved Shared Extensibility:** Giữ lại `AutoTest.Workbooks` cùng interface `IWorkbookProjectAdapter` và `WorkbookAdapterRegistry` rỗng; khi không có adapter phù hợp cho project thì trả thông báo lỗi rõ ràng, không crash ứng dụng. | Gọi `WorkbookAdapterRegistry.Resolve("demo")` trả `InvalidOperationException` có thông điệp rõ ràng. |
| BR-08 | **Dual Distribution Channel:** Phải hỗ trợ đồng thời cài CLI qua `dotnet tool` (`toolqc`) và tải self-contained binary từ GitHub Releases (tối thiểu `win-x64` và `linux-x64`). | Máy có .NET 8 SDK cài bằng `dotnet tool install -g`; máy CI/QC không có .NET SDK tải `toolqc-win-x64.zip` chạy trực tiếp. |
| BR-09 | **Safe Branching & Clean History Readiness:** Mọi thao tác xóa sạch được thực hiện trên một branch refactor mới trong repo hiện tại để branch cũ vẫn lưu toàn bộ testcase `be-booking` và `ops-service` làm tham chiếu. | Nhánh gốc không bị sửa đổi; nhánh mới sau refactor build và pass 100% test framework. |

---

## Phase 1 — Làm sạch Repository & Gỡ Coupling Nghiệp vụ

**Status:** Approved
**Spec Review:** Resolved

### Description
Tạo không gian sạch hoàn toàn khỏi dữ liệu và mã nguồn gắn với dự án nghiệp vụ (`be-booking`, `ops-service`), bảo toàn test safety net cho toàn bộ shared engine.

### Feature 1: Dọn sạch Testcase, Docs nội bộ và File rác Local
Loại bỏ toàn bộ thư mục/file thuộc các dự án nghiệp vụ cụ thể và rác vận hành local khỏi repository `Tool-QC` trên branch refactor mới. Giữ lại `project-template` làm mẫu duy nhất cho dự án mới, và đưa fixture phục vụ E2E UI test (`api-builder-fixture`) về vị trí fixture kiểm thử rõ ràng thay vì lẫn như một dự án nghiệp vụ.

**Output data:**
- Cây thư mục repository sạch, không còn dữ liệu dự án nội bộ, logs tạm, hay `.env` backup.
- Danh mục kiểm chứng không còn tham chiếu `be-booking` / `ops-service` / đường dẫn máy cá nhân trong mã nguồn, cấu hình và tài liệu.

**Acceptance Criteria:**
- [ ] Các thư mục `projects/be-booking`, `projects/ops-service`, `docs/BA`, `docs/defects`, `docs/tdq`, `docs/test-plans`, `docs/test-report`, `docs/test-reports`, `docs/workinglog`, `.tdq-worktrees` và các file log/backup local không còn tồn tại trên branch mới.
- [ ] Các file cấu hình và tài liệu (`README.md`, `CLAUDE.md`, `AGENTS.md`, `package.json`, `toolqc.ps1`, `.github/workflows/tool-qc.yml`) không còn tên dự án nghiệp vụ hay đường dẫn cục bộ cá nhân.
- [ ] `tests/e2e/api-builder.spec.js` không còn tham chiếu `ops-service` mà dùng template/fixture sạch và chạy xanh.

**Dependencies:**
- Người dùng đồng ý tạo branch refactor mới (hoặc thực hiện bước tạo branch ở đầu giai đoạn implement).

### Feature 2: Gỡ `AutoTest.ProjectAdapters.BeBooking` & Giữ lõi `AutoTest.Workbooks`
Loại bỏ project `src/AutoTest.ProjectAdapters.BeBooking`, các bộ test và fixture gắn cứng với `be-booking`, cập nhật `ApiAutoTest.sln`, `AutoTest.Generator`, và `AutoTest.FrameworkTests` để giữ nguyên khung `AutoTest.Workbooks` chung với registry rỗng.

**Output data:**
- Solution `ApiAutoTest.sln` sạch, không còn project adapter riêng của một doanh nghiệp/dự án.
- Bộ unit/framework test cập nhật cho hành vi `WorkbookAdapterRegistry` rỗng và `WorkbookOutputFiles` dùng chung.

**Acceptance Criteria:**
- [ ] `dotnet build ApiAutoTest.sln -c Release` đạt 0 errors.
- [ ] `dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release` pass 100% mà không cần file workbook hay dữ liệu của `be-booking`.
- [ ] Gọi `WorkbookAdapterRegistry.Resolve("<any>")` ném lỗi rõ ràng khi chưa có adapter đăng ký.

**Dependencies:**
- Feature 1.

---

## Phase 2 — Chuẩn hóa Project-Local Workspace & CLI `toolqc`

**Status:** Approved
**Spec Review:** Resolved

### Description
Chuyển `AutoTest.Runner` thành CLI `toolqc` hoạt động độc lập ở bất kỳ thư mục dự án nào với đầy đủ lệnh `init`, `list`, `preflight`, `run --json-summary`, và `ui`.

### Feature 3: Workspace Resolver & Lệnh `toolqc init`
Xây dựng cơ chế phân giải workspace theo thứ tự ưu tiên (BR-03) và lệnh `toolqc init [path] [--name <project-name>]` để tạo nhanh thư mục `./toolqc/` chuẩn từ `project-template` embedded/bundled trong bất kỳ repository đích nào, đồng thời tự cấu hình `.gitignore` an toàn cho `.env` và `.artifacts/`.

**Output data:**
- Thư mục `<target>/toolqc/` gồm `project.json`, `error-catalogue.json`, `.env.example`, `.gitignore` cục bộ và `testcases/smoke.json` (schema-v2 hợp lệ preflight).

**Acceptance Criteria:**
- [ ] Chạy `toolqc init` trong một thư mục trống tạo đủ bộ file mẫu và chạy `toolqc preflight` ngay sau đó đạt exit code `0`.
- [ ] Chạy `toolqc init` lần thứ 2 trên thư mục đã có `project.json` không ghi đè dữ liệu hiện có trừ khi có cờ `--force`.
- [ ] Tự động tìm thấy `./toolqc/project.json` khi chạy từ thư mục gốc dự án hoặc thư mục con bên trong dự án.

**Dependencies:**
- Phase 1 hoàn tất.

### Feature 4: Lệnh `toolqc list`, `toolqc preflight`, `toolqc run --json-summary`
Chuẩn hóa giao diện dòng lệnh `toolqc` phục vụ trực tiếp cho AI Agent và CI/CD: liệt kê testcase không cần grep tay, kiểm tra preflight có output JSON, và chạy suite có cờ `--json-summary` trả về kết quả rút gọn (tổng số pass/fail/skipped, danh sách lỗi theo case/step đã redact secret, đường dẫn báo cáo HTML/JUnit).

**Output data:**
- JSON chuẩn hóa trên stdout khi bật `--json` / `--json-summary` và báo cáo HTML/JUnit trong `<workspace>/.artifacts/test-runs/`.

**Acceptance Criteria:**
- [ ] `toolqc list --json` trả về danh sách `id`, `name`, `tags`, `destructive`, `group`, `stepCount` đúng theo filter `--tags`.
- [ ] `toolqc preflight --json` trả về danh sách lỗi có `location`, `message` và exit code `3` khi vi phạm schema-v2 hoặc `ErrorCatalogue`.
- [ ] `toolqc run --json-summary` giữ nguyên mọi guard an toàn (`ALLOW_PRODUCTION`, `ALLOW_DESTRUCTIVE_TESTS`, redact secrets) và chỉ xuất thông tin chi tiết bước thất bại (status, expected/actual, error, report paths) với exit code chuẩn (`0`/`1`/`2`/`3`).
- [ ] Tương thích ngược với các tham số cũ (`--project`, `--tags`, `--case-ids`, `--sequential-chain`, `--preflight-only`).

**Dependencies:**
- Feature 3.

---

## Phase 3 — Nâng cấp Web UI (`AutoTest.Web`) theo Workspace Dự án

**Status:** Approved
**Spec Review:** Resolved

### Description
Mở rộng `AutoTest.Web` để có thể mở giao diện quản lý/chạy testcase trực tiếp trên `./toolqc` của dự án hiện tại (qua `toolqc ui` hoặc `--workspace <path>`), không còn phụ thuộc thư mục `projects/` cố định trong repo `Tool-QC`.

### Feature 5: Workspace-Aware Web UI & Lệnh `toolqc ui`
Thay cơ chế quét cứng `Path.Combine(root, "projects")` trong `AutoTest.Web` bằng một resolver tập trung hỗ trợ hai chế độ: single-project workspace (`--workspace <path>`, mặc định tự dò `./toolqc`) và multi-project root (`--projects-root <path>`). Lưu lịch sử chạy và workspace tạm (API Builder, UnitX) tại `<workspace>/.artifacts/`.

**Output data:**
- Web UI chạy tại `http://127.0.0.1:<port>` hiển thị đúng project của thư mục hiện tại, chạy được testcase, xem được lịch sử/báo cáo HTML, dùng được API Builder / Generator / UnitX / MessageScanner.

**Acceptance Criteria:**
- [ ] Mở `AutoTest.Web --workspace <project-toolqc-dir>` hiển thị đúng project đó ở `/api/projects`, nạp đúng testcases ở `/api/projects/{project}/tests` và ghi artifact vào `<project-toolqc-dir>/.artifacts/`.
- [ ] Path traversal protection (`SafeProjectDirectory` / boundary checks) vẫn chặn tuyệt đối truy cập ngoài workspace được cấp phép.
- [ ] `npm run test:e2e` pass 100% với fixture sạch.

**Dependencies:**
- Phase 2 (dùng chung Workspace Resolver).

---

## Phase 4 — Đóng gói Antigravity/Orca Plugin & Phân phối GitHub

**Status:** Approved
**Spec Review:** Resolved

### Description
Đóng gói `Tool-QC` thành một Antigravity/Orca Plugin chuẩn cài trực tiếp từ GitHub, kèm bộ kênh phân phối CLI `toolqc` qua `dotnet tool` và GitHub Actions self-contained releases.

### Feature 6: Cấu trúc Plugin chuẩn & Chuyển thể Bộ Skills
Tạo `plugin.json`, `rules/AGENTS.md` siêu mỏng và tổ chức bộ skills chuẩn trong `skills/`:
- `skills/toolqc-run/SKILL.md`: chạy `list`/`preflight`/`run --json-summary`, đọc kết quả, vòng lặp phân loại 4 nhóm lỗi (`TEST_SCRIPT_ERROR`, `TEST_DATA_ERROR`, `ENVIRONMENT_BLOCKER`, `BACKEND_BUG`).
- `skills/toolqc-init/SKILL.md`: khởi tạo `toolqc/` cho dự án mới, thiết lập `.env.example`, `error-catalogue.json`, smoke test.
- `skills/toolqc-author/SKILL.md`: điều phối thiết kế & migrate testcase schema-v2, kế thừa toàn bộ nội dung chuyên sâu từ 8 skill `.codex/skills/api-test-*` (đặt các chuyên đề con làm tài liệu tham chiếu/skills chuẩn dưới `skills/`).
- `skills/toolqc-tools/SKILL.md`: hướng dẫn dùng `AutoTest.Web`, `AutoTest.HttpStub`, `AutoTest.MessageScanner`, `AutoTest.Generator`.

**Output data:**
- Plugin bundle hoàn chỉnh có thể cài thẳng từ GitHub vào `~/.gemini/config/plugins/tool-qc` hoặc `.agents/plugins/tool-qc`.

**Acceptance Criteria:**
- [ ] `plugin.json` hợp lệ chuẩn Antigravity; `rules/AGENTS.md` $\le 40$ dòng; mỗi `SKILL.md` $\le 21.000$ byte và có đủ `Done when` / `Next step`.
- [ ] Toàn bộ 8 chuyên đề kiểm thử adversarial từ `.codex/skills/api-test-*` được bảo tồn đầy đủ, không rơi rụng quy tắc schema-v2 hay safety guard.
- [ ] Không còn phụ thuộc thư mục riêng `.codex/skills` trùng lặp hoặc đường dẫn hardcoded.

**Dependencies:**
- Phase 2 & Phase 3.

### Feature 7: Phân phối Dual Channel (`dotnet tool` + GitHub Releases Binary)
Cấu hình đóng gói `AutoTest.Runner` thành `dotnet tool` (`toolqc`), cung cấp script cài đặt nhanh cho máy mới (`scripts/install-cli.ps1` và `scripts/install-cli.sh`), và thiết lập GitHub Actions workflow tự động build, chạy `AutoTest.FrameworkTests`, pack `.nupkg` và phát hành self-contained binary (`win-x64`, `linux-x64`) lên GitHub Releases theo tag phiên bản.

**Output data:**
- Package `dotnet tool` (`toolqc`), script cài đặt cross-platform và workflow `.github/workflows/release-cli.yml`.

**Acceptance Criteria:**
- [ ] `dotnet pack runner/AutoTest.Runner/AutoTest.Runner.csproj -c Release` tạo thành công gói `.nupkg` có thể cài đặt local (`dotnet tool install --global --add-source ...`) và gọi lệnh `toolqc --help`.
- [ ] `dotnet publish` tạo được self-contained single-file binary cho `win-x64` chạy độc lập trên thư mục tạm ngoài repo.
- [ ] Workflow CI/Release hợp lệ cú pháp YAML, tự động chạy framework test trước khi phát hành artifacts.

**Dependencies:**
- Phase 2, Phase 3, Feature 6.

---

## Câu hỏi còn tồn đọng

*(Không còn câu hỏi tồn đọng hay mục `OPEN (BLOCKING)` nào — cả 4 quyết định phạm vi/kiến trúc đã được người dùng xác nhận.)*
