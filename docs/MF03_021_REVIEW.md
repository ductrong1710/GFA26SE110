# MF03-021 ? Adapter MF-02 v? ch?ng c?p ph?t ch?o

Ng?y: **18/11/2026**. Ph?m vi: backend; d?ng ch? review.

## Thay ??i

- DTO danh s?ch, chi ti?t v? l?ch s? installation tr? th?m scheduledEndAt, departureAt, returnAt; gi? t??ng th?ch c?c tr??ng c?.
- Kh?ng cho ??i assignment tr?c ti?p khi y?u c?u quay l?i pending. Admin ph?i review y?u c?u tr??c.
- Assignment MF-02 d?ng quy t?c l?ch ?i???n?xong?v? t?i ?a 366 ng?y; ki?m tra gi? tr? c?c ??i v? revision tr??c khi t?ng.
- Installation report d?ng c?ng kh?a workflow v?i reschedule; pending visit ???c ki?m tra tr??c x? l? h? s? ?? kh?ng n?p ho?n th?nh khi ch?a ???c duy?t l?ch.
- C?p ph?t MF-02 ki?m tra c? RentalDeviceAssignment ch?a tr?, ngo?i reservation installation v? supply MF-03 ?? c?. Kh?ng c?p thi?t b? ?ang ???c thu? d? allocation c? ?? ???c gi?i ph?ng.
- Duy?t l?ch gi? nguy?n job ID, allocation ID v? history. Technician b?t ??u l?i job ASSIGNED tr??c khi n?p report; kh?ng t?o job m?i.

## File review

Trong `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/Installations/InstallationJobService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationJobRepository.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationDeviceRepository.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/InstallationReportRepository.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03SupplyWorkflowTests.cs` ? partial ?? t?i s? d?ng fixture.
- `tests/FarmMonitoring.IntegrationTests/Mf03InstallationAdapterTests.cs` ? 3 test m?i.
- `API.md`, `BUSINESS_RULES.md`.

## Ki?m ch?ng

- Release build: **0 warning, 0 error**.
- **21 PostgreSQL integration test pass** qua hai l??t: 20 test supply/reschedule/adapter v? 1 regression installation ??y ??.
- Race allocation MF-02 v?i supply approval MF-03 cho c?ng serial: ??ng m?t b?n th?nh c?ng; t?ng reservation b?ng m?t.
- Thi?t b? ?ang thu? b? ch?n ngay c? khi allocation c? ?? gi?i ph?ng.
- Lu?ng installation: allocate ? start ? b?o thi?u ? ch?n direct assignment/report ? Admin duy?t l?ch nhi?u ng?y ? gi? job/allocation/history ? start ? report th?nh c?ng.
- Regression c? installation ? Owner handover ? Admin approval ? rental contract v?n pass.
- Log: `BE/.local/mf03-021-installation-adapter.log`, `BE/.local/mf03-021-installation-regression.log`.
- TRX: `bao09_BILLY_2026-11-18_01_49_45_net10.0.trx` v? `bao09_BILLY_2026-11-18_12_28_56_net10.0.trx` trong `BE/tests/FarmMonitoring.IntegrationTests/TestResults/`.
- `git diff --check` c? hai repo pass. PostgreSQL test ri?ng ?? d?ng.

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03SupplyWorkflowTests|FullyQualifiedName~Mf03RescheduleRequestTests' -LogName mf03-021-installation-adapter.log
./scripts/Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Installation_uses_paper_contract_next_day_rental_and_admin_can_change_busy_technician' -LogName mf03-021-installation-regression.log
```

## Gi?i h?n

- Ch?a ch?y browser E2E ho?c full suite; log test v?n c? c?nh b?o TestServer request-size v? EF multiple-collection query hi?n c?.
- Kh?ng th?m migration, kh?ng thay database v?n h?nh ho?c m? r?ng kho t?ng qu?t.
- Dependency MF-02: DTO c? th?m tr??ng v? direct assignment b? ch?n khi pending visit; c?n ng??i ph? tr?ch MF-02 review tr??c merge. Ch?a merge/publish.
- C?c thay ??i FE theo k? ho?ch ch?a n?m trong task n?y.
- Ti?p theo khi ???c y?u c?u: **MF03-022 ? Frontend Admin ph?n c?ng v? l?ch c?ng t?c**.
