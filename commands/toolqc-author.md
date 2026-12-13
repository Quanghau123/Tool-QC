---
description: Thiết kế, bổ sung hoặc migrate bộ testcase API chuẩn schema-v2 với coverage manifest và bao phủ adversarial đa chiều.
argument-hint: "[controller, endpoint hoặc đường dẫn file testcase cần viết/sửa]"
---

Kích hoạt skill `toolqc-author` để thiết kế và kiểm chứng testcase schema-v2 theo source code thực tế của backend.
Yêu cầu: $ARGUMENTS

1. Đọc và tuân thủ `${CLAUDE_PLUGIN_ROOT}/skills/toolqc-author/SKILL.md` cùng các tài liệu chuyên đề bắt buộc trong `references/`.
2. Kiểm tra route, DTO, validator, DB mapping hiện tại trong source backend trước khi viết testcase; không suy đoán từ báo cáo cũ.
3. Chạy `toolqc preflight --json` và chuyển sang `toolqc-run` để thực thi xác minh đến khi PASS hoặc xác nhận blocker.
