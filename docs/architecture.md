# Tool-QC architecture

Tool-QC separates project-specific test data from reusable execution modules.

## Dependency direction

```text
AutoTest.Runner
  -> AutoTest.Core (suite orchestration, safety, variables, authentication)
  -> AutoTest.Http
  -> AutoTest.PostgreSql
  -> AutoTest.Mqtt
  -> AutoTest.HttpStub
  -> AutoTest.Redis
  -> AutoTest.Reporting.Html
  -> AutoTest.TestValidation

All modules depend on AutoTest.Abstractions (public contracts and execution results).

`AutoTest.TestValidation` performs a no-network preflight before execution so malformed
or ambiguous testcase contracts fail before any fixture or backend state is changed.

`AutoTest.MessageScanner` is an independent static-analysis/reporting module. Its CLI
accepts any source directory and emits an XLSX message catalog without coupling the
test runner or shared step-executor contract to a specific backend.

`AutoTest.LoadTesting` is the reusable load-diagnostic module. It owns timing records,
statistics, `Server-Timing` parsing, masking/hashing, JSONL compatibility and Markdown
comparison. A project-specific load adapter owns routes, payloads and fixtures; shared
load code must not branch on a project name.

`AutoTest.Workbooks` is the reusable XLSX boundary. It validates the Open XML package,
applies ZIP/resource guards, reads workbook primitives and emits fingerprinted models.
It does not know project-specific sheet names, routes or business rules. Project-specific
interpretation belongs in external adapter implementations registered into `WorkbookAdapterRegistry`;
the generator and Web UI both call the same adapter registry and generation pipeline.
```

Each project workspace (`./toolqc/` or `projects/<project-name>/`) contains only configuration and declarative test cases.
No reusable module may branch on a project name or contain a business-service route,
database table, credential, or business rule.

## Extension model

Each tool implements `ITestStepExecutor`. The registry selects exactly one executor
for a step. Adding Redis, Kafka, gRPC, telemetry, or another provider therefore adds
a module and one registration at the composition root without changing testcase
orchestration.

Assertions owned by a transport stay in that transport module. Reports consume the
common `RunResult` model and have no transport dependency.

`runner/AutoTest.HttpStub` hiện là compatibility CLI cho Integration Host. Profile nằm tại
`projects/<project>/integrations/<name>/integration.json`; HTTP là transport provider đầu
tiên. Host quản lý start/status/stop, hỗ trợ chạy foreground hoặc background và lưu từng
request/response thật vào `.artifacts/integration-runs/`. Contract profile dùng trường `transport`
để provider Redis Streams, Kafka hoặc công nghệ khác có thể được thêm độc lập mà không đổi
testcase orchestration hay business profile hiện có.

Mỗi transport mới phải sở hữu lifecycle, capture model và assertion riêng, nhưng xuất
evidence về một cấu trúc chung gồm session, request/event nhận được, phản hồi/ack đã gửi và
metadata đã che secret. Không thêm nhánh theo tên project trong shared host.

HTTP implementation được chia thành `AutoTest.Integration.Abstractions`,
`AutoTest.Integration.Http` và `AutoTest.Integration.Artifacts`. CLI chỉ parse command,
quản lý ownership và compose provider. HTTP provider sở hữu route matching, response
sequence, timeout/delay, payload limit và capture; artifact module sở hữu JSON/HTML.

## Compatibility

The current JSON contract and CLI support both project-local workspaces (`./toolqc/`) and multi-project directories (`projects/<project-name>/testcases/**/*.json`).

Workbook imports generate schema-v2 drafts when a project registers an `IWorkbookProjectAdapter` in `WorkbookAdapterRegistry`. Invalid or missing selections remain individually blocked while valid cases continue. Source workbooks are temporary inputs and are not retained in the repository; only metadata and SHA-256 fingerprints cross the shared boundary.


## Khả năng vận hành

Web UI chỉ truyền danh sách testcase ID chính xác tới runner, lưu snapshot lịch sử dưới `.artifacts/ui-runs`, hỗ trợ dừng process tree và mở lại báo cáo. Runner có thể chạy case song song theo `MAX_PARALLEL_CASES` và xuất cả HTML/JUnit. `AutoTest.Generator` quét controller .NET hoặc nhập workbook qua adapter để tạo bản nháp schema v2; các coverage chưa xác minh luôn ở trạng thái blocked. Analyze/generate workbook không gọi backend. Activation chạy preflight, preview trạng thái file và yêu cầu xác nhận kèm fingerprint trước khi overwrite.
