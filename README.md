# Tool-QC — Framework Kiểm Thử API Đa Giao Thức & Săn Lỗi Tự Động

**Tool-QC** là framework kiểm thử API tự động theo dữ liệu (khai báo JSON schema-v2, không cần viết code test C# cho từng dự án), đóng gói thành **CLI `toolqc`**, **Web UI theo workspace**, và **Plugin AI Agent** cho **Antigravity/Orca**, **Claude Code** và **Codex**.

---

## 1. Giới Thiệu Tổng Quan

Thay vì ôm cứng testcase vào một repo trung tâm hoặc chỉ dừng ở gọi API kiểm tra status `200`, Tool-QC tách thành **2 phần rõ ràng**:

- **Lõi thực thi & Plugin dùng chung (`Tool-QC`):** Cài 1 lần trên máy; cung cấp engine đa giao thức (HTTP, PostgreSQL, Redis, Elasticsearch, MQTT, HTTP Stub), Watchdog chống lộ secret, bộ Fuzzing/Security Audit không tốn LLM token và 5 AI skills.
- **Workspace cô lập theo từng dự án (`~/.toolqc/workspaces/<tên>`):** Lưu riêng `project.json`, `.env`, `testcases/`, báo cáo HTML/JUnit mà **không làm bẩn `git status`** của repo backend (tùy chọn `--shared` nếu team muốn commit `./toolqc/` vào repo).

---

## 2. Hệ Thống Có Gì? (Thành Phần Cốt Lõi)

- **5 Kỹ Năng & 5 Slash Commands (`skills/`, `commands/`):**
  - `toolqc-init` (`/toolqc-init`): Khởi tạo workspace sạch Git hoặc `--shared` tại repo backend.
  - `toolqc-run` (`/toolqc-run`): Chạy `doctor`, `preflight`, `run --json-summary`, đọc failure và phân loại nguyên nhân.
  - `toolqc-author` (`/toolqc-author`): Thiết kế/chỉnh sửa testcase schema-v2 kèm coverage manifest.
  - `toolqc-hunt` (`/toolqc-hunt`): Kết hợp phân tích nghiệp vụ + chạy `fuzz`, `audit-security`, `useBarrier` để săn lỗi IDOR, Mass Assignment, Race Condition, boundary crash.
  - `toolqc-tools` (`/toolqc-tools`): Điều phối Web UI (`toolqc ui`), HTTP Stub (`toolqc stub`), Message Scanner (`toolqc scan-messages`), UnitX và Generator.
- **Luật Nền Luôn Bật (`rules/AGENTS.md`):**
  - Bảo vệ sạch Git (`~/.toolqc/workspaces/` mặc định), che giấu secret (`${env:...}`), khóa cứng production (`ALLOW_PRODUCTION=false`), giữ fixture sau khi chạy và báo cáo đúng kết quả thực chứng.
- **CLI `toolqc` (`runner/AutoTest.Runner`):**
  - Điều phối toàn bộ lệnh `init`, `doctor`, `config`, `list`, `preflight`, `run`, `fuzz`, `audit-security`, `stub`, `scan-messages`, `ui`.
- **Engine Đa Giao Thức & Bổ Trợ (`src/`):**
  - `AutoTest.Http` (+ `ResponseHygieneWatchdog`), `AutoTest.PostgreSql`, `AutoTest.Redis`, `AutoTest.Elasticsearch`, `AutoTest.Mqtt`, `AutoTest.Integration.Http` (HTTP Stub), `AutoTest.Reporting.Html` (HTML + JUnit + JSON summary), `AutoTest.MessageScanner`, `AutoTest.UnitX`, `AutoTest.LoadTesting`.

---

## 3. Sơ Đồ Luồng Hoạt Động (System Flow)

### 3.0. Sơ Đồ Tổng Thể Luồng Vận Hành & Ánh Xạ Thành Phần

```mermaid
flowchart TD
    U["Người dùng / AI Agent tại repo backend"] --> R0["Tầng Luật Nền (rules/AGENTS.md)"]
    R0 --> INIT{"Đã có workspace?"}

    INIT -->|"Chưa có"| W_INIT["toolqc init (/toolqc-init)\nTạo ~/.toolqc/workspaces/<tên>\n(Sạch Git repo backend)"]
    INIT -->|"Đã có"| DOC["toolqc doctor\nKiểm tra API / DB / Redis"]
    W_INIT --> DOC

    DOC --> MODE{"Chọn chế độ kiểm thử"}

    MODE -->|"1. Soạn / Kiểm chuẩn testcase"| AUTH["toolqc-author + toolqc preflight\nKiểm tra schema-v2 & coverage"]
    MODE -->|"2. Chạy E2E đa giao thức"| RUN["toolqc run (/toolqc-run)\nHTTP + DB + Redis + ES + MQTT + Stub"]
    MODE -->|"3. Săn lỗi bảo mật & logic"| HUNT["/toolqc-hunt\nFuzz + Security Audit + Race Barrier"]
    MODE -->|"4. Công cụ bổ trợ"| TOOLS["toolqc ui | stub | scan-messages\nWeb UI, Mock 3rd-party, Quét i18n"]

    AUTH --> RUN
    RUN --> WATCH["ResponseHygieneWatchdog\nTự động bắt stack trace, field mật, list > 500"]
    HUNT --> FUZZ["toolqc fuzz\nĐột biến boundary/SQLi/XSS (0 token)"]
    HUNT --> SEC["toolqc audit-security\nMissing Auth, BOLA/IDOR, Mass Assignment"]
    HUNT --> RACE["Race Barrier (useBarrier + maxSuccessCount)\nTaskCompletionSource nổ đồng thời"]

    WATCH --> RPT["Xuất Báo Cáo & Che Bí Mật (SecretRedactor)\nHTML + JUnit XML + --json-summary"]
    FUZZ --> RPT
    SEC --> RPT
    RACE --> RPT
```

#### Chú thích ánh xạ từng khối trên sơ đồ sang thành phần của Tool-QC:

| Khối trên sơ đồ | Thành phần trong `Tool-QC` | Vai trò cụ thể |
| :--- | :--- | :--- |
| **Tầng Luật Nền** | `rules/AGENTS.md` | Nạp tự động khi cài plugin; khóa an toàn production, bảo vệ secret và giữ `git status` sạch |
| **Khởi tạo & Sức khỏe** | `WorkspaceInitializer`, `toolqc init`, `toolqc doctor`, `toolqc config` | Tách dữ liệu testcase ra `~/.toolqc/workspaces/<tên>`, kiểm tra kết nối API/DB/Redis và cấu hình tập trung |
| **Kiểm chuẩn Schema-v2** | `AutoTest.TestValidation`, `toolqc preflight`, `skills/toolqc-author` | Xác thực cú pháp step, biến `${var}`, `ErrorCatalogue` và coverage manifest trước khi chạy |
| **Engine Đa Giao Thức** | `RunnerEngine`, `AutoTest.Http`, `PostgreSql`, `Redis`, `Elasticsearch`, `Mqtt` | Thực thi tuần tự (`--sequential-chain`) hoặc song song, truyền biến `save`, retry bất đồng bộ và assert DB/Cache/Index thật |
| **ResponseHygieneWatchdog** | `src/AutoTest.Http/ResponseHygieneWatchdog.cs` | Tự động chặn mọi HTTP response làm lộ stack trace, trường nhạy cảm (`passwordHash`, `password_hash`, `connectionString`...) hoặc mảng `> 500` phần tử |
| **Zero-Token Fuzzing** | `ApiFuzzMutator`, `FuzzCommandHandler` (`toolqc fuzz`) | Sinh biến thể boundary/type/injection có gắn auth, bỏ qua bước destructive trừ khi bật cờ, bắt lỗi HTTP `5xx` và hygiene leak |
| **Security Audit** | `SecurityAuditCommandHandler` (`toolqc audit-security`) | Tự động probe `MISSING_AUTH`, `INVALID_TOKEN_ACCEPTED`, `POTENTIAL_BOLA_IDOR` (`--alt-token-env`) và `POTENTIAL_MASS_ASSIGNMENT` |
| **Race Condition Barrier** | `RunnerEngine.RunConfiguredStepAsync` (`useBarrier`, `maxSuccessCount`) | Pre-warm auth token rồi khóa đồng bộ bằng `TaskCompletionSource` để ép các request nổ cùng thời điểm bắt TOCTOU / double-spend |
| **Báo cáo & Công cụ** | `AutoTest.Reporting.Html`, `SecretRedactor`, `AutoTest.Web`, `HttpStub`, `MessageScanner` | Xuất HTML/JUnit/`--json-summary` đã che mật khẩu; cung cấp Web UI, mock 3rd-party và quét key `Mes.*` ra Excel |

---

### 3.1. Luồng Săn Lỗi & Kiểm Chứng Đa Tầng (Bug-Hunting Pipeline)

```text
                       ┌───────────────────────────────────────────────────┐
                       │         SEED TESTCASES (JSON Schema-v2)           │
                       └─────────────────────────┬─────────────────────────┘
                                                 │
         ┌───────────────────────┬───────────────┴───────────────┬───────────────────────┐
         ▼                       ▼                               ▼                       ▼
┌─────────────────┐    ┌───────────────────┐          ┌───────────────────┐    ┌──────────────────┐
│   toolqc run    │    │    toolqc fuzz    │          │  audit-security   │    │  Race Barrier    │
│  (E2E chuẩn)    │    │  (0-token mutate) │          │  (Auth & Payload) │    │  (Concurrent)    │
└────────┬────────┘    └─────────┬─────────┘          └─────────┬─────────┘    └────────┬─────────┘
         │                       │                              │                       │
         │  HttpStepExecutor     │  Boundary / SQLi / XSS       │  No token / Alt token │  TaskCompletionSource
         │  + DB/Redis/ES/MQTT   │  + Auth header               │  + isAdmin/role/bal   │  + Pre-warm token
         ▼                       ▼                              ▼                       ▼
┌─────────────────────────────────────────────────────────────────────────────────────────────────┐
│                    LỚP BẢO VỆ CHUNG: ResponseHygieneWatchdog + SecretRedactor                   │
│   • Chặn HTTP 5xx / Unhandled Exception   • Bắt lộ stack trace / passwordHash / password_hash   │
│   • Bắt danh sách không phân trang (>500) • Ép invariant minSuccessCount / maxSuccessCount      │
└────────────────────────────────────────────────────────┬────────────────────────────────────────┘
                                                         ▼
                                      HTML Report + JUnit XML + --json-summary
```

---

### 3.2. Kiến Trúc Module & Thứ Tự Ưu Tiên Cấu Hình

```text
runner/AutoTest.Runner (CLI `toolqc`)  ──►  src/AutoTest.Core (Workspace, Config, SecretRedactor, RunnerEngine)
runner/AutoTest.Web    (Web UI)        ──┘    ├── src/AutoTest.Abstractions (Contracts & Templates)
runner/AutoTest.Generator (Roslyn/AI)         ├── src/AutoTest.TestValidation (Preflight schema-v2)
                                              ├── src/AutoTest.Http (+ ResponseHygieneWatchdog)
                                              ├── src/AutoTest.PostgreSql / Redis / Elasticsearch / Mqtt
                                              ├── src/AutoTest.Integration.Http (HTTP Stub Host)
                                              ├── src/AutoTest.MessageScanner (Quét message -> Excel)
                                              ├── src/AutoTest.Reporting.Html (HTML + JUnit)
                                              └── src/AutoTest.UnitX / LoadTesting / Workbooks
```

**Thứ tự ưu tiên cấu hình (Cascading Config):**
`Cờ CLI (--url, --tags)` $\rightarrow$ `Biến môi trường OS/CI` $\rightarrow$ `.env` của workspace $\rightarrow$ `~/.toolqc/config.json` $\rightarrow$ Giá trị mặc định an toàn.

---

## 4. Cài Đặt & Sử Dụng Nhanh (Quick Start)

### 4.1. Cài 1 lần trên máy

- **Cài Plugin cho AI Agent:** Cài repo này vào Antigravity/Orca (`agy plugin install <path-or-git-url>`), Claude Code hoặc Codex.
- **Cài CLI `toolqc`:**
  ```powershell
  # Có .NET 8 SDK (từ source local):
  .\scripts\install-cli.ps1 -Method local-source
  # Linux/macOS: ./scripts/install-cli.sh --method local-source

  # Không cần .NET SDK (tải self-contained binary từ GitHub Releases):
  .\scripts\install-cli.ps1 -Method release -Repo "Quanghau123/Tool-QC"
  ```

### 4.2. Lệnh dùng hằng ngày tại bất kỳ repo backend nào

```powershell
cd /path/to/your-backend-repo

# 1. Khởi tạo workspace sạch Git (thêm --shared nếu muốn lưu ./toolqc/ vào repo)
toolqc init --name your-service

# 2. Kiểm tra kết nối API / DB / Redis
toolqc doctor --url http://localhost:5000

# 3. Chạy kiểm thử E2E (+ Watchdog tự động)
toolqc run --url http://localhost:5000 --json-summary
toolqc preflight --json
toolqc run --strict --tags smoke --json-summary

# 4. Săn lỗi bảo mật & biên (Fuzzing + IDOR/Auth/Mass Assignment)
toolqc fuzz --url http://localhost:5000 --max-mutations 40 --json-summary
toolqc audit-security --url http://localhost:5000 --alt-token-env ALT_AUTH_TOKEN --json-summary

# 5. Công cụ bổ trợ (Stub, Quét message i18n, Web UI)
toolqc stub list --json
toolqc scan-messages --source . --json
toolqc ui --port 5080
```

> Hoặc gõ trực tiếp **`/toolqc-hunt`** trong khung chat AI Agent để agent tự đọc code nghiệp vụ và điều phối các lệnh săn lỗi trên.

---

## 5. An Toàn & Nguyên Tắc Vận Hành

1. **Production Lock:** Mặc định chặn mọi host nằm trong `productionHosts` hoặc `TEST_ENV=production` (`ALLOW_PRODUCTION=false`).
2. **Git Hygiene:** Workspace mặc định nằm ngoài repo (`~/.toolqc/workspaces/<tên>`), không sinh file rác trong repo backend.
3. **Secret Hygiene:** Mọi credential trong `.env` được nạp qua `${env:VAR}` và che sạch bằng `SecretRedactor` trước khi ghi log/HTML/JSON.
4. **Destructive Guard:** Các testcase đánh dấu `"destructive": true` bị bỏ qua ở cả `run` lẫn `fuzz` trừ khi bật `ALLOW_DESTRUCTIVE_TESTS=true`.

---

## 6. Tài Liệu Chuyên Sâu & Phát Triển

- **Tham chiếu đầy đủ (.env, Schema-v2 JSON, Nhập XLSX):** [`docs/REFERENCE.md`](docs/REFERENCE.md)
- **Kiến trúc & Quy tắc mở rộng transport:** [`docs/architecture.md`](docs/architecture.md)
- **Hướng dẫn Load Testing (JMeter):** [`docs/load-testing.md`](docs/load-testing.md)

**Phát triển & kiểm thử trên chính repo `Tool-QC`:**

```powershell
npm run setup                                                               # Khởi tạo lần đầu (.NET + Node + Playwright)
dotnet build ApiAutoTest.sln -c Release                                     # Build toàn solution
dotnet run --project tests/AutoTest.FrameworkTests/AutoTest.FrameworkTests.csproj -c Release --no-build
npm run test:e2e                                                            # Chạy Playwright E2E cho Web UI
agy plugin validate .                                                       # Kiểm tra tính hợp lệ của plugin
```
