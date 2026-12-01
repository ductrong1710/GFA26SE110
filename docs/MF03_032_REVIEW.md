# MF03-032 — Tài liệu, rollout, demo và bàn giao

Ngày: 23/11/2026. Hoàn thành gói tài liệu và rehearsal local; **chưa nghiệm thu phát hành toàn bộ MF-03**.

## Kết quả

- `MF03_DEMO.md`: cách chạy demo cô lập, route ba role, tài khoản fixture, sáu tình huống, kết quả lỗi mong đợi và giới hạn.
- `MF03_ROLLOUT.md`: điều kiện phát hành, preflight baseline, dừng ghi, migration toàn chuỗi, smoke test, rollback bằng backup và checklist ký nhận.
- BE `API.md`, `DATABASE.md`, `BUSINESS_RULES.md`, `FRONTEND_API_INTEGRATION.md`: bổ sung mục bàn giao, hợp nhất cách hiểu các checkpoint theo thời gian, ghi rõ scope/quyền/version và liên kết tài liệu FE.
- `MF03_IMPLEMENTATION_PLAN.md`: cập nhật bằng chứng test và trạng thái có điều kiện; không đánh dấu đã rollout.

## Kiểm chứng

Ngày 23/11/2026 chạy lại từ BE:

```powershell
.\scripts\Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -NoRestore -Filter 'FullyQualifiedName~Mf03MigrationTests|FullyQualifiedName~ServiceJobMigrationTests' -LogName mf03-032-upgrade.log
```

**6/6 integration test pass**; build thành công, runner exit code 0. Log: `BE/.local/mf03-032-upgrade.log`, runner `BE/.local/mf03-032-upgrade-runner.log`. TRX: `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-23_16_20_36_net10.0.trx`. PostgreSQL tạm đã dừng.

Kiểm tra gồm upgrade nhiều plan/version không tạo ngược acceptance, cutover không an toàn không đổi schema/dữ liệu, bảo toàn closed job/report, database trống và regression migration service job. Kết quả browser sạch ở task 031 là **5/5 pass** ngày 23/11/2026, không cần chạy lại vì task này chỉ đổi tài liệu.

Các bằng chứng trước: **122 integration + 33 unit** ở task 030; **355 FE + 37 regression sau sửa** ở task 031. Không cộng những lần chạy trùng thành số ca kiểm thử duy nhất.

## Tiêu chí hoàn thành và việc chưa làm

| Hạng mục | Trạng thái |
|---|---|
| DB schema/constraints và rehearsal legacy mô phỏng | Đã kiểm chứng trong test |
| Backend workflow, quyền, concurrency theo nhóm MF-03 | Đã kiểm chứng trong task 030 |
| FE ba role, MF-02 return visit và nghiệm thu | Đã kiểm chứng theo 5 browser scenarios task 031 |
| Tài liệu/demo/runbook | Đã bàn giao trong task 032 |
| Owner incident chưa xác định thiết bị → Admin chọn thiết bị qua UI → job | **Chưa hoàn tất**: BE có payload hỗ trợ, UI Admin chưa có picker |
| Browser trên bản restore dữ liệu vận hành đã nâng cấp | **Chưa chạy**; upgrade fixtures và browser sạch là hai bằng chứng riêng |
| Backup/restore vận hành, cutover, deploy | **Chưa thực hiện** |
| UAT/ký nhận người phụ trách | **Chưa thực hiện** |

Do đó task 032 hoàn thành phần tài liệu và rehearsal local, không được dùng như giấy xác nhận đã release hoặc mọi nhánh MF-03 đều hoàn thành. Không đổi API/source nghiệp vụ, không chạy migration trên DB vận hành trong task này.

## Đề nghị bước tiếp theo để review

Ưu tiên bổ sung UI Admin xác định rental device cho incident unknown-device, kèm API scope và browser test nhánh này; sau đó rehearsal trên bản restore được chuẩn bị riêng và UAT. Các công việc này chưa tự triển khai trong lượt bàn giao tài liệu. Dừng để người phụ trách review và chọn bước tiếp theo.
