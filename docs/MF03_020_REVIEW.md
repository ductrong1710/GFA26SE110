# MF03-020 ? G?i ? l?ch v? Admin ph? duy?t

Ng?y: **18/11/2026**. Ph?m vi: backend suggestions/review; d?ng ch? review.

## Thay ??i

- G?i ? t?i ?a ba slot, l?m tr?n l?n m?c 30 ph?t UTC, t?m trong 30 ng?y; gi? th?i l??ng s?a v? ?? l?ch ?i/v?. D?ng calendar chung v? ??m 30 ph?t hi?n c?.
- Kh?ng g?i ? Technician inactive, m?t role ho?c t?ng t? ch?i c?ng service job; tr? danh s?ch r?ng k?m l? do.
- Ch?n g?i ?/duy?t khi ng??i ???c giao ho?c l?ch g?c ?? ??i. Admin v?n c? th? t? ch?i y?u c?u c?, sau ?? t?o y?u c?u m?i.
- Validator y?u c?u revision h?p l?, l? do, ng?y ??n khi duy?t; ki?m tra l?ch ?i???n?xong?v? t?i ?a 366 ng?y v? gi?i h?n gi? tr? th?i gian.
- Khi duy?t, ki?m tra l?i quy?n, eligibility v? xung ??t MF-02/MF-03 trong transaction hi?n c?. Slot g?i ? kh?ng gi? ch?.
- T?i s? d?ng assignment, receipt, history v? notifications. Duy?t service t?o assignment m?i ph?i accept l?i; t? ch?i gi? l?ch ch?nh th?c. Snapshot l?ch c? ???c gi? nguy?n.
- Approval t?ng revision job hai l?n theo ki?n tr?c hi?n c?: assignment v? review history; client c?n ??c revision m?i t? job.

## File review

Trong `B:/KY9/GFA26SE110-backend/`:

- `src/FarmMonitoring.Application/Features/TechnicalSupport/JobRescheduleContracts.cs`
- `src/FarmMonitoring.Application/Features/TechnicalSupport/OperationsService.cs`
- `src/FarmMonitoring.Infrastructure/Persistence/Repositories/JobRescheduleWorkflow.cs`
- `tests/FarmMonitoring.IntegrationTests/Mf03RescheduleRequestTests.cs` ? chuy?n partial ?? d?ng chung fixture.
- `tests/FarmMonitoring.IntegrationTests/Mf03RescheduleReviewTests.cs` ? 8 test m?i.
- `API.md`, `BUSINESS_RULES.md`.

## Ki?m ch?ng

- Release build: **0 warning, 0 error**.
- **18 PostgreSQL integration test pass**: 8 review/suggestion, 6 request, 4 acceptance regression.
- C? hai lo?i job: g?i ? gi? kho?ng ?i/v? nhi?u ng?y, ch? Admin truy c?p; approve retry c?ng key ch? ??i l?ch m?t l?n.
- Slot b? chi?m sau g?i ? tr? 409; transaction rollback gi? request pending, kh?ng l?u reviewer gi?.
- Hai quy?t ??nh reject ??ng th?i ch? m?t th?nh c?ng; l?ch ch?nh th?c gi? nguy?n.
- Ng??i ???c giao thay ??i, d? li?u l?ch sai, revision ngo?i mi?n ??u b? ch?n.
- Kh?ng c? slot trong c?a s? tr? r?ng; inactive ho?c blacklist kh?ng ???c g?i ?/duy?t.
- Fixture blacklist c? ? t?o tr?ng th?i legacy kh?ng nh?t qu?n ?? x?c minh blacklist v?n ?u ti?n; kh?ng ph?i ???ng UI h?p l?.
- `git diff --check` c? hai repo: pass.
- Log: `BE/.local/mf03-020-reschedule-review.log`.
- TRX: `BE/tests/FarmMonitoring.IntegrationTests/TestResults/bao09_BILLY_2026-11-18_01_46_05_net10.0.trx`.

```powershell
./scripts/Test-Postgres.ps1 -PostgresBin 'C:\Program Files\PostgreSQL\18\bin' -Configuration Release -NoRestore -Filter 'FullyQualifiedName~Mf03RescheduleRequestTests|FullyQualifiedName~Mf03AcceptanceTests' -LogName mf03-020-reschedule-review.log
```

## Gi?i h?n v? b??c sau

- Ch?a ch?y browser E2E ho?c to?n b? suite. Kh?ng s?a FE/schema, kh?ng ?p d?ng migration l?n database v?n h?nh.
- PostgreSQL test ri?ng ?? d?ng.
- Ki?m tra hai lo?i job ? ??y ch? cho request/suggestion/review. Ch?a x?c nh?n ??y ?? MF-02 allocation/report/ti?p t?c thi c?ng sau ??i l?ch.
- Ti?p theo khi ???c y?u c?u: **MF03-021 ? adapter MF-02 v? ch?ng c?p ph?t ch?o**.
