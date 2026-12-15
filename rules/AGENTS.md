# Tool-QC Plugin Rules

Load the relevant skill on demand:

- `skills/toolqc-hunt/SKILL.md` (`/toolqc-hunt`) — **Unified End-to-End Test & Bug-Hunting Pipeline**: `init`/`doctor` $\rightarrow$ business & security trap analysis $\rightarrow$ schema-v2 authoring & `preflight` $\rightarrow$ single-command `toolqc hunt` (`run` + `ResponseHygieneWatchdog` + `Race Barrier` + `fuzz` + `audit-security`) $\rightarrow$ triage & rerun.
- `skills/toolqc-tools/SKILL.md` (`/toolqc-tools`) — Companion utilities: `toolqc ui`, `toolqc stub`, `toolqc scan-messages`, `AutoTest.Generator`, and `AutoTest.UnitX`.

## Non-Negotiable Safety & Evidence Guards

1. **Git Hygiene:** Default to `toolqc init` (external workspace under `~/.toolqc/workspaces/`) so the target repository's `git status` stays clean; use `--shared` only when the user wants `./toolqc/` committed.
2. **Secret Hygiene:** Never read, print, copy, summarize, or commit values from `.env` or `~/.toolqc/config.json`. Use `toolqc env keys --json` to check missing keys and `toolqc env set KEY VALUE --json` to auto-populate `.env`; reference credentials via `${env:VARIABLE_NAME}`.
3. **Production Lock:** Never set `ALLOW_PRODUCTION=true` on the user's behalf and never target production hosts.
4. **Fixture Preservation & Truthful Evidence:** Preserve created test fixtures after runs (never run cleanup steps); report only observed results from `toolqc` output, HTML/JUnit reports, or DB checks.
