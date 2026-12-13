---
description: Run the unified Tool-QC end-to-end pipeline (init/doctor, threat & business logic plan, schema-v2 authoring, and `toolqc hunt` E2E + Watchdog + fuzz + security audit + race barrier)
---

Read and follow `skills/toolqc-hunt/SKILL.md` end-to-end as one unified workflow: initialize or verify the workspace (`toolqc init` / `toolqc doctor`), inspect backend code for the 6 business logic & security traps, author/update schema-v2 testcases (`toolqc preflight`), execute `toolqc hunt --json-summary`, triage failures, fix any testcase defects and rerun, then report all observed results and confirmed backend bugs.
