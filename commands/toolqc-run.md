---
description: Chẩn đoán môi trường (toolqc doctor), chạy preflight và thực thi testcase API qua CLI toolqc với JSON summary, tự phân loại lỗi và chạy lại.
argument-hint: "[tags hoặc --url http://localhost:5000 | doctor | config]"
---

Kích hoạt skill `toolqc-run` để kiểm tra môi trường, chạy preflight và thực thi kiểm thử Tool-QC.
Yêu cầu: $ARGUMENTS

1. Đọc và tuân thủ `${CLAUDE_PLUGIN_ROOT}/skills/toolqc-run/SKILL.md` (hoặc `skills/toolqc-run/SKILL.md` trong thư mục plugin `tool-qc`).
2. Không đọc hoặc in giá trị thật từ `.env` / `~/.toolqc/config.json`; không tự bật `ALLOW_PRODUCTION=true`.
3. Chạy `toolqc run --json-summary` (hoặc `toolqc doctor` / `toolqc preflight --json`), phân loại lỗi chính xác và báo cáo kết quả thực chứng.
