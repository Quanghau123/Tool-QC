
# Agent instructions

Additional repository guidance lives in [`CLAUDE.md`](CLAUDE.md). Read that file
completely before inspecting, changing, generating, or running tests in this
repository.

## Mandatory code-quality guard

Apply the Code quality, maintainability, and SOLID rules in `CLAUDE.md` to every
change. Keep a single clear owner for each responsibility, reuse an existing
narrow boundary instead of duplicating or leaking dependencies, preserve caller
contracts, and avoid speculative abstractions. Every behavioral, error-path,
concurrency, or contract change needs focused evidence from an observable,
deterministic check; never weaken a test or bypass a guard merely to obtain a
passing result.

## BA status

- Tool-QC là framework dùng chung và không lưu tài liệu BA hay dữ liệu testcase nghiệp vụ của dự án cụ thể. Tài liệu nghiệp vụ và testcase của từng dự án đích nằm trong workspace `toolqc/` của dự án đó.

## Testcase naming and ordering

- Name every newly authored testcase in `cases[].name` as `Testcase X: N`, where `N` is a clear Vietnamese testcase title. Calculate `X` separately for each testcase directory as one greater than the larger of the number of existing case objects in that directory and the highest `X` already used there. Count case objects across JSON files directly in that directory. Do not renumber existing cases when adding a new one.
- Keep testcase files alphabetized by title `N`: name each new JSON file from `N` without a numeric prefix, so sorting filenames A–Z follows the testcase title. If one JSON file contains multiple case objects, keep those entries alphabetized by `N` as well. Do not rename existing files solely to apply this rule.
