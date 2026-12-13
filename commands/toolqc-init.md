---
description: Khởi tạo workspace Tool-QC sạch Git (~/.toolqc/workspaces/<project>) hoặc --shared (./toolqc/) và cấu hình môi trường cho dự án hiện tại.
argument-hint: "[--name <ten-du-an>] [--shared] [--url <http://localhost:5000>]"
---

Kích hoạt skill `toolqc-init` để khởi tạo hoặc chẩn đoán workspace Tool-QC cho dự án hiện tại.
Yêu cầu: $ARGUMENTS

1. Đọc và tuân thủ `${CLAUDE_PLUGIN_ROOT}/skills/toolqc-init/SKILL.md` (hoặc `skills/toolqc-init/SKILL.md` trong thư mục plugin `tool-qc`).
2. Mặc định dùng `toolqc init` để giữ repo Git sạch 100% (chỉ dùng `--shared` khi người dùng yêu cầu commit `./toolqc/` vào repo).
3. Chạy `toolqc doctor` và `toolqc preflight --json` để xác nhận sẵn sàng trước khi kết thúc.
