# MF03-022 ? Frontend Admin ph?n c?ng v? l?ch c?ng t?c

Ng?y: **18/11/2026**. Ph?m vi: FE Admin scheduling; d?ng ch? review.

## Thay ??i

- ServiceJobsPage c? ch? ?? All service jobs / Waiting for assignment cho Admin; job ch?a ph?n c?ng hi?n th? Not scheduled, kh?ng gi? l?p l?ch.
- TechnicianSchedulePicker nh?p gi? Vi?t Nam: ng?y ??n b?t bu?c, ?i/v? t?y ch?n, completion m?c ??nh +2 gi?. Ki?m tra th? t?, ng?y t??ng lai v? kho?ng t?i ?a 366 ng?y tr??c khi g?i API.
- Availability g?i arrival/end c?ng departureAt/returnAt v? excludeType=SERVICE/excludeId. Thay b?t k? m?c gi? n?o s? x?a l?a ch?n Technician v? t?i l?i ?ng vi?n.
- Ch? cho g?i khi l?a ch?n c? trong k?t qu? availability m?i nh?t. Hi?n th? loading/error/retry/empty v? ID ng??i t?ng t? ch?i t? backend; kh?ng d?ng danh s?ch to?n b? Technician ?? ph?n c?ng.
- Xem l?ch MF-02/MF-03 trong kho?ng c?ng t?c, c? tr?ng th?i, gi? ?i/??n/xong/v?; c? n?t refresh. Danh s?ch l?ch l? th?ng tin ??i chi?u, API availability v?n quy?t ??nh ng??i ?? ?i?u ki?n v?i ??m 30 ph?t.
- 409 gi? n?i dung v? m?c gi? b?n nh?p, kh?a submit; Admin ch? ??ng reload job/revision v? availability, ch?n l?i ng??i r?i m?i g?i. Kh?ng t? g?i l?i quy?t ??nh tr?n revision m?i.
- ServiceAssignmentHistory hi?n th? c?c l?n giao vi?c, ph?n h?i/l? do v? snapshot l?ch.
- Maintenance schedule ghi r? Technician ch? l? g?i ? t?y ch?n; ??n h?n t?o job ch? Admin ph?n c?ng.
- S?a fixture test c? theo h?p ??ng API hi?n h?nh: availability tr? technicians, start y?u c?u ACCEPTED, maintenance technician l? optional, c?c catalog/supply d?ng ??ng response shape. Kh?ng ??i gate backend ?? l?m test pass.

## File s?a/t?o

- `src/components/app/ServiceJobAssignmentForm.jsx`
- `src/components/app/TechnicianSchedulePicker.jsx` (m?i)
- `src/components/app/ServiceAssignmentHistory.jsx` (m?i)
- `src/utils/serviceSchedule.js` (m?i)
- `src/pages/app/ServiceJobsPage.jsx`
- `src/components/app/MaintenanceScheduleForm.jsx`
- `src/pages/app/MaintenanceSchedulesPage.jsx`
- `tests/service-jobs.test.jsx`, `tests/maintenance-schedules.test.jsx`
- `tests/technician-schedule.test.jsx` (m?i)
- `package.json`: ??a test scheduling m?i v?o l?nh test:credentials hi?n c?.

## Ki?m ch?ng

- **18 component test pass**, 4 file: service jobs, technician schedule, maintenance schedules, maintenance history.
- Ki?m tra ng?y gi?/travel query, x?a l?a ch?n khi ??i gi?, empty availability, 409 gi? draft + revision m?i, ??c ?? c?c trang cho queue, non-admin kh?ng c? queue, maintenance kh?ng ch?n Technician.
- `npm run build`: pass; c?nh b?o bundle l?n h?n 500 kB v?n c?n.
- `npm run lint`: exit 0; hai c?nh b?o hi?n c? trong DataTable.jsx v? PaperEvidence.jsx, kh?ng s?a ngo?i task.
- `git diff --check`: pass (Git nh?c chu?n h?a LF/CRLF, kh?ng c? whitespace error).
- Log: `.local/mf03-022-tests.log`.

```powershell
npx vitest run tests/service-jobs.test.jsx tests/maintenance-schedules.test.jsx tests/technician-schedule.test.jsx tests/maintenance-history.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
npm run lint
npm run build
```

## Gi?i h?n

- API service-jobs hi?n ch?a h? tr? l?c status. Queue d?ng listAll ??c ?? trang, l?c UNASSIGNED r?i ph?n trang UI; kh?ng l?c ri?ng trang ??u l?m m?t job. V?i d? li?u l?n c?n b? sung filter backend ?? gi?m t?i.
- Availability ch?a tr? l? do lo?i chi ti?t cho t?ng ng??i b?n/inactive; UI gi?i th?ch quy t?c chung v? ch? n?u blacklist m? backend tr? v?, kh?ng suy ?o?n danh t?nh ng??i b? lo?i.
- L?ch ??i chi?u t?i theo kho?ng ?ang nh?p; kh?ng x?y m?n calendar t?ng qu?t m?i.
- Test d?ng API mock; ch?a ch?y browser E2E v?i backend th?t, kh?ng tuy?n b? to?n h? th?ng h?t l?i.
- Kh?ng s?a BE, migration ho?c database v?n h?nh trong task n?y.
- Ti?p theo khi ???c y?u c?u: **MF03-023 ? Frontend Admin b?o h?nh, b?o gi? v? c?p v?t t?**.
