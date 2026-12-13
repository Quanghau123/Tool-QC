---
description: Sử dụng các công cụ phụ trợ của Tool-QC gồm HTTP Stub (toolqc stub), cào message Excel (toolqc scan-messages), Web UI (toolqc ui) và UnitX.
argument-hint: "[stub | scan-messages | ui | generator | unitx]"
---

Kích hoạt skill `toolqc-tools` để thao tác với các công cụ bổ trợ của Tool-QC.
Yêu cầu: $ARGUMENTS

1. Đọc và tuân thủ `${CLAUDE_PLUGIN_ROOT}/skills/toolqc-tools/SKILL.md` (hoặc `skills/toolqc-tools/SKILL.md` trong thư mục plugin `tool-qc`).
2. Ưu tiên dùng `toolqc stub` và `toolqc scan-messages` trực tiếp từ CLI khi thao tác ở repo backend.
3. Không sửa mã nguồn backend hoặc lộ bí mật `.env` khi chạy công cụ quét hoặc stub.
