# MF03-019 ? Y?u c?u quay l?i do thi?u/h?ng thi?t b?

Ng?y: **18/11/2026**. Ph?m vi: backend t?o/??c y?u c?u; d?ng ch? review.

## Thay ??i v? t?i s? d?ng

- Th?m FluentValidation cho revision, l? do v? b?ng ch?ng; ch?n revision v??t gi?i h?n tr??c khi t?ng l?ch s?.
- API ??c tr? th?m `originalJobRevision` ?? ??i chi?u snapshot l?ch g?c.
- T?i s? d?ng workflow hi?n c?: Technician ???c giao, job ?ang m?, th?i ?i?m s?m nh?t trong m?t n?m, b?ng ch?ng ?nh, ch? m?t y?u c?u pending.
- Gi? nguy?n l?ch ch?nh th?c khi g?i y?u c?u; l?u snapshot ?i???n?v?, history, th?ng b?o Admin/Owner trong transaction.
- T?i s? d?ng request receipt v? kh?a chung ?? x? l? retry v? request c?nh tranh.
- Thi?t b? li?n quan l?y theo job; chi ti?t thi?u/h?ng m? t? trong reason v? ?nh. Ch?a th?m danh m?c ch?n ri?ng thi?t b? cho y?u c?u quay l?i.

## File review

Trong `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/JobRescheduleContracts.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/JobRescheduleWorkflow.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03RescheduleRequestTests.cs` (m?i)
- `API.md`, `BUSINESS_RULES.md`

## Ki?m ch?ng

- Release build: **0 warning, 0 error**.
- **10 PostgreSQL integration test pass**: 6 request test (3 k?ch b?n ? 2 lo?i job), 4 acceptance regression test.
- Retry c?ng key ??ng th?i: m?t request, m?t history; c?ng key kh?c payload: 409.
- Hai request kh?c nhau c?nh tranh: m?t th?nh c?ng, m?t 409.
- Snapshot v? revision g?c gi? ??ng; l?ch ch?nh th?c kh?ng ??i; th?ng b?o Admin ???c t?o.
- Admin, Owner, Technician kh?c kh?ng ???c g?i thay; thi?u b?ng ch?ng/l? do, revision sai mi?n, ng?y qu? kh? b? ch?n; stale revision v? job ??ng tr? 409.
- Acceptance regression ti?p t?c ki?m tra pending visit ch?n nghi?m thu.
- Log: `BE/.local/mf03-019-reschedule.log`.
- TRX: `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-18_01_42_09_net10.0.trx`.

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03RescheduleRequestTests|FullyQualifiedName~Mf03AcceptanceTests' -LogName mf03-019-reschedule.log
```

## Gi?i h?n v? b??c sau

- Kh?ng th?m migration ho?c thay database v?n h?nh. PostgreSQL test ri?ng ?? d?ng.
- Ch?a ch?y browser E2E ho?c to?n b? regression MF-02; kh?ng tuy?n b? to?n h? th?ng h?t l?i.
- G?i ? l?ch, Admin duy?t v? t?ch h?p ??y ?? MF-02 v?n thu?c MF03-020/021. UI thu?c c?c task FE sau.
- Ti?p theo khi ???c y?u c?u: **MF03-020 ? g?i ? l?ch v? Admin ph? duy?t**.
