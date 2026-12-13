---
description: Săn lỗi logic nghiệp vụ, lỗ hổng bảo mật (IDOR/BOLA, Mass Assignment, Missing Auth), Race Condition và crash biên qua bộ probe tự động của Tool-QC.
argument-hint: "[tên module, controller hoặc tags cần săn lỗi]"
---

Kích hoạt skill `toolqc-hunt` để phân tích tử huyệt trong code backend và chạy các đòn săn lỗi tự động bằng Tool-QC.
Yêu cầu: $ARGUMENTS

1. Đọc và tuân thủ `${CLAUDE_PLUGIN_ROOT}/skills/toolqc-hunt/SKILL.md` (hoặc `skills/toolqc-hunt/SKILL.md` trong thư mục plugin `tool-qc`).
2. Quét source mục tiêu theo 6 bẫy nghiệp vụ & bảo mật (IDOR/BOLA, BFLA, Mass Assignment, Numeric/Rounding Abuse, Workflow Bypass, TOCTOU Race Condition).
3. Tận dụng `toolqc fuzz --json`, `toolqc audit-security --json`, và `useBarrier` + `maxSuccessCount` để máy tự bắn phá ở mức 0 tốn token, sau đó báo cáo các lỗ hổng thực chứng.
