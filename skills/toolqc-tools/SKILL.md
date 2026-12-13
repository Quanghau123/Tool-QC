---
name: toolqc-tools
description: Guide usage of companion Tool-QC utilities including workspace Web UI (toolqc ui), HTTP Stub integration host, Source Message Scanner, Roslyn/AI Draft Generator, and UnitX decision tables.
---

# Tool-QC Companion Tools

Use the companion tools alongside `toolqc` CLI when interactive inspection, third-party HTTP stubbing, i18n message auditing, or contract-driven draft generation is needed.

## 1. Workspace Web UI (`toolqc ui`)

Launch the browser UI bound directly to the current repository's `./toolqc/` workspace:

```powershell
# Inside a backend repository with ./toolqc/project.json
toolqc ui --port 5080

# Or target a specific workspace / multi-project root explicitly
toolqc ui --workspace ./toolqc --port 5080 --no-browser
toolqc ui --projects-root ./projects --port 5080
```

- Requires `AutoTest.Web` binaries next to `toolqc` or via `TOOLQC_HOME`.
- All UI run history, API Builder workspaces, UnitX drafts, and reports stay isolated under `<workspace>/.artifacts/`.

## 2. HTTP Stub Integration Host (`toolqc stub`)

Simulate external HTTP dependencies and capture real outbound requests from the backend under test (works in standalone `toolqc` CLI without requiring `TOOLQC_HOME`):

```powershell
# Manage named integration profile in <workspace>/integrations/<name>/integration.json
toolqc stub list --json
toolqc stub start <integration> --background --json
toolqc stub status <integration> --json
toolqc stub inspect <integration> --json
toolqc stub stop <integration> --json
```

- Asserts captured requests directly inside testcase JSON via `request.httpStub` and `expect.httpStub`.

## 3. Source Message Scanner (`toolqc scan-messages`)

Scan backend repositories read-only for localization keys (`Mes.<Module>.*`), missing `vi`/`en` translations, unregistered error codes, and hard-coded messages (works in standalone `toolqc` CLI):

```powershell
toolqc scan-messages --source "/path/to/your-service" --json
# Or pass an explicit project catalogue:
toolqc scan-messages --source "/path/to/your-service" --catalogue "./toolqc/project.json" --output "./messages.xlsx"
```

- Auto-detects `./toolqc/project.json` when `--catalogue` is omitted and exports Excel workbook (`Messages` + `Audit` sheets) to `<workspace>/.artifacts/message-scans/`. Never modifies source code or reads `.env`.

## 4. Draft Generator & API Builder (`AutoTest.Generator` / Web UI)

- **CLI Roslyn/AI Generator:** Generates schema-v2 drafts from .NET controllers or Cobertura coverage gaps (`toolqc.ps1 generate` / `toolqc.ps1 coverage`). Unverified coverage items stay `blocked` until reviewed and validated.
- **Web API Builder:** Reads local OpenAPI 3.1 contracts or .NET controllers (read-only) to compose chained steps with typed variable bindings, then compiles into schema-v2 drafts routed through preflight before activation.
- **UnitX Decision Tables:** Evaluates deterministic decimal rule tables (`add`, `subtract`, `multiply`, `divide`, `round`, `ifGreaterThan`) without executing arbitrary code.

## Done when:
- The chosen companion tool has produced its verified artifact (UI session, captured stub requests, Excel audit report, or preflight-ready draft) without mutating backend source code or leaking secrets.

## Next step:
- Validate any generated draft via `toolqc preflight --json` and execute it through `toolqc-run`.
