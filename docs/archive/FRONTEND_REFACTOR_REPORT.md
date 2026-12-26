# Báo cáo tiếp quản và xác minh refactor Frontend

Ngày đối chiếu: 09/12/2026. Phân biệt **handover lịch sử**, **xác minh trong phiên này** và **thay đổi mới**. Không cộng các lượt browser khác nhau thành 78/78. Đây là báo cáo bằng chứng, không thay thế đặc tả Backend.

## 1. Trạng thái tổng thể

**PARTIAL PASS**. Source, migration, static integrity và CI đúng published commit đã được xác minh. Browser chọn lọc có kết quả ở mục 17; paid workflows, MF02/MF03 với Backend thật và phần cứng chưa được nghiệm thu toàn bộ.

## 2. Git HEAD và baseline

- Baseline: `5b26f88051336afb77e449820d293767842670d1`.
- Published refactor và HEAD tiếp quản: `9762b4ffd82882aafb50aaf97a17b44469847d9e`, nhánh `FrontEnd`.
- Working tree sạch khi bắt đầu. Hai tài liệu README dẫn chưa tồn tại.
- Không commit/push/merge. CI dưới đây chỉ áp dụng cho đúng source đã chạy; sửa tài liệu trong phiên này không được gọi là đã chạy CI. Nếu source tiếp tục thay đổi, cần bằng chứng mới tương ứng.

## 3. Trạng thái tiếp quản từ máy cũ

| Hạng mục | Trạng thái | Căn cứ |
| --- | --- | --- |
| Migration 22 feature | COMPLETED_WITH_EVIDENCE | Source tree và Git diff |
| 303 tệp chuyển vị trí | COMPLETED_WITH_EVIDENCE | 296 Git rename + 7 delete/add đã đối chiếu symbol |
| Chín module ưu tiên đã tách | COMPLETED_WITH_EVIDENCE | Import/export, declaration và source baseline; phụ lục B |
| Lint/unit/build published HEAD | COMPLETED_WITH_EVIDENCE | GitHub logs đúng SHA |
| Static integrity | COMPLETED_WITH_EVIDENCE | Kiểm tra lại source cuối, số liệu mục 9 |
| 78 ca Edge và 11/12 ảnh lịch sử | REQUIRES_RECHECK | Thiếu artifact gốc và ảnh sau CSS cuối |
| Hai tài liệu thiếu | COMPLETED | Bổ sung trong phiên này |
| Paid/MF02/MF03 thật và phần cứng | UNVERIFIED | Không suy từ fixture/static/unit |

## 4. Artifact tìm thấy và bị thiếu

Có Git history, source/specs/tests và GitHub Actions metadata/logs. Tìm TEMP không thấy artifact `sf-*` cũ; manifest `sf-arch-map.json`, log 78 ca và bộ ảnh baseline/post-refactor từ máy trước chưa khôi phục được. Khác máy không phải bằng chứng migration lỗi. Mapping được tái dựng từ Git và symbol, không chạy lại migration/split script.

Bằng chứng static mới lưu ngoài Git tại `D:/Learning/SEP/.codex-static-evidence/static.json` và `mapping.json`; đây là artifact phiên này, không phải log từ máy cũ. Phương pháp và số liệu quan trọng được ghi ngay trong báo cáo để không phụ thuộc file tạm.

## 5. Công việc cũ được tái sử dụng

Giữ migration, phần tách module, route registry và CSS đã có ở HEAD. Tái sử dụng CI đã xác minh cùng SHA. Không chạy lại Phase 0–9, không thay API/nghiệp vụ hoặc thêm đợt refactor kiến trúc. [Architecture guide](../FRONTEND_ARCHITECTURE.md) mô tả cấu trúc thực và các phụ thuộc ngược còn tồn tại.

## 6. File mới sửa trong phiên này

- `docs/FRONTEND_ARCHITECTURE.md`: 22 feature, app/shared, routing/providers/API/state/CSS/lazy loading và ngoại lệ.
- `docs/FRONTEND_REFACTOR_REPORT.md`: báo cáo, mapping và traceability.
- `docs/geographic-boundaries.md`: sửa đường dẫn Frontend viết rút gọn, giữ nguyên nghiệp vụ.

Phiên tiếp quản không sửa mã ứng dụng Frontend, Backend, Raspberry Pi, ESP8266 hoặc database. Không đưa credentials, logs hay screenshots tạm vào Git.

## 7. Phase 10 — kiểm thử và ổn định

CI đúng baseline và published HEAD được xác minh. Static/API/storage/graph và lint delta đã kiểm tra lại. Browser được báo cáo riêng từng lượt ở mục 17; không dùng 564 unit/component tests để suy ra mọi browser workflow đã pass.

## 8. Phase 11 — tài liệu và truy vết Backend

Đã tạo hai tài liệu thiếu và sửa các path Farm maps, FarmOwnerDashboard, useFarmWorkspace và test files. Backend đối chiếu read-only tại HEAD `79544adae40201ead7cb2e707e4ee50c425df3ec`:

| Tài liệu Backend | Phần đã đọc/đối chiếu | Giới hạn |
| --- | --- | --- |
| `docs/business/MF01_BUSINESS_WORKFLOWS.md` | UC-004 Farm/Zone: draft/revision, boundary, xác minh online/onsite; danh mục UC-005/006/007/011/013/015/019/021/023/028 nối proposal, kho, hợp đồng, lắp đặt, kích hoạt, CropFlex và MF03 | Truy vết module, không phải live acceptance toàn bộ UC |
| `docs/business/BUSINESS_RULES.md` | Site-visit progress, điều kiện onsite, Draft → Pending → Approved/Returned và measurement identity | Ràng buộc cần bảo toàn |
| `docs/api/API.md` | B9.4.2 payment lifecycle, checkout/reconcile/notification và CropFlex/conversion API | Contract/quyền; không gọi PayOS thật |
| `docs/devices/HANDOVER_MF02_BACKEND_DELTA.md` | Gateway registration, configuration ACK, InstallationTest/Operational, entitlement và giới hạn mission/hardware | Fixture không chứng minh thiết bị thật |
| `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md` | Mục 1–4: phạm vi, vai trò, quan hệ MF01/MF02 và trạng thái triển khai | Không nâng DESIGNED/PENDING thành TESTED |

Các tài liệu trên truy cập được. Refactor nội bộ không thiết kế luồng, payload, quyền, giá hoặc chuyển trạng thái mới, nên không sửa đặc tả nghiệp vụ Backend và không sao chép MF01 sang Frontend. Việc đọc các mục này không chứng minh toàn bộ đặc tả đã được audit end-to-end.

## 9. Phase 12 — review cuối và compatibility

Static audit phiên này dùng 303 mapping, 461 node JS/JSX/CSS và 1984 cạnh local import/re-export/dynamic import: **0 broken imports, 0 casing mismatch, 0 cycle, 0 nonliteral dynamic import**. CSS URL local không thiếu; ba literal public assets kiểm tra đều tồn tại. Phạm vi là tham chiếu static trong source, không chứng minh URL được API trả về hoặc dịch vụ map từ xa luôn truy cập được.

**API:** 197 literal riêng biệt, 301 lần xuất hiện, multiset baseline/HEAD bằng nhau. **Storage:** 7 literal riêng biệt, 14 lần xuất hiện, multiset bằng nhau. Các key gồm home-scroll template, recovery, incident/material draft, access token, user info và API session. Phương pháp: trên src JS/JSX/CSS, lấy string/template literal bắt đầu `/api/` với delimiter đóng khớp mở, so Counter raw text gồm interpolation (không runtime-expand). Storage chọn prefix smartfarm hoặc smartFarmHomeScroll, kiểm consumer get/set/remove và loại CSS class smartfarm-breadcrumb. Không sửa code để ép số khớp handover.

16 critical modules do lượt này chọn rõ ràng được xác minh chỉ đổi import; handover không nêu tên 16 module cũ nên không nhận là cùng một tập. API literal parity không tự chứng minh mọi HTTP method/payload/status transition của phần extraction; import-only checks, tests và browser evidence phải được đọc cùng nhau. Phương pháp import-only: bỏ toàn bộ import declarations, chuẩn hóa CRLF rồi so phần còn lại byte-for-byte. Tập 16 hiện tại: `src/shared/api/apiClient.js`, `src/shared/api/adapters.js`, `src/shared/api/authStorage.js`, `src/shared/api/session.js`, `src/app/config/permissions.js`, `src/app/config/backendPermissions.js`, `src/app/config/navigation.js`, `src/app/routes/appRoutes.js`, `src/app/providers/AuthProvider.jsx`, `src/app/providers/ApiManagementProvider.jsx`, `src/app/providers/ApiOperationsProvider.jsx`, `src/features/missions/api/planning.js`, `src/features/missions/api/telloPlanning.js`, `src/features/devices/api/gatewayCredentials.js`, `src/shared/hooks/useApiQuery.js`, `src/app/routes/ProtectedRoute.jsx`. Các logic pricing/draft được đọc cùng extraction và CI, không thuộc tất cả 16 module này.

Giữ các ngoại lệ: 4 shared→feature edges (adapters 2, mapTiles 1, GoogleMapLinkInput CSS 1) và 3 shared→app edges (index 1, PageHeader 2). Đây là technical debt, không phải lý do mở rộng refactor.

EOL: `git check-attr text eol` không override ba file; `core.autocrlf=true`, working tree dùng UTF-8/CRLF. Đã kiểm tra 5 local link trong README (4 đích riêng biệt): tất cả tồn tại. `git check-ignore -v` không match hai file mới (exit 1 đúng nghĩa không bị ignore); không đổi ignore rules. `git ls-files --eol` và `--others --exclude-standard --eol` xác nhận cả ba file w/crlf; kiểm byte UTF-8 không có ký tự replacement hoặc LF đơn. `git diff --check` và staged diff check sạch. Các path trong phần Frontend của geographic-boundaries đều tồn tại. Review cần gồm baseline→HEAD, staged, unstaged và untracked, không chỉ `git diff` mặc định.

## 10. Farm/Zone

**PASS trong phạm vi fixture đã chạy**: 15 ca có sẵn kiểm tra địa chỉ ONLINE/ON_SITE, polygon đang vẽ, Farm/Zone, lưu/mở draft, reload/back/forward, chỉnh báo cáo, validation responsive và phản hồi 401/403/409. Hai ca bổ sung gõ liên tiếp Farm/Zone tại 1440 và 390px đạt sau khi sửa fixture về bước đầu (draftStep là zero-based). Focus và giá trị chưa lưu được giữ. Không sửa component ứng dụng hoặc assertion của test có sẵn.

## 11. Regression CSS lịch khảo sát

**PASS**: Edge 158.0.4370.61, DPR 1, fixture giống nhau trên baseline và HEAD. Dialog đo được 366px tại viewport 390; 721,90625px tại 768; 960px tại 1366/1440/1920. Cả ca hiện tại và ca baseline kiểm tra đủ năm viewport đều đạt. Giữ `management.css` trước `consultation-detail.css`, không hardcode width hoặc sửa CSS mới.

## 12. FarmOwner visual comparison

Ảnh gốc thiếu nên nguyên nhân khác biệt lịch sử vẫn **UNVERIFIED**. Đã tái tạo màn phân quyền FarmOwner `/app/payments/rental-deposits/42/7` ở 1440×850, cùng Edge, DPR 1, locale vi-VN, timezone Asia/Ho_Chi_Minh, fixture, fonts.ready và tắt animation. Baseline/HEAD trùng byte: SHA256 `BD0D6304FE17A143DEC0491452EECC6823BC3E526FFB241DD796E36E2FF7C568`; không có vùng pixel khác ở cặp mới. Đây là một cặp ảnh mới, không phải xác nhận lại toàn bộ 12 ảnh cũ hay dashboard FarmOwner đầy đủ.

## 13. Paid workflows, MF02, MF03 và MF04

| Nhóm | Trạng thái |
| --- | --- |
| Paid / PayOS / hợp đồng | UNVERIFIED Backend thật phiên này; không giao dịch thật |
| MF02 mission/gateway/telemetry | UNVERIFIED end-to-end/hardware; unit/static không thay ACK/firmware thật |
| MF03 incidents/service jobs/maintenance | UNVERIFIED live workflow phiên này |
| MF04 Browser Acceptance | COMPLETED_WITH_EVIDENCE: đúng published HEAD, 1 pass / 36,9s; không mở rộng sang MF01–03 |

Các test unit/component liên quan đã xác minh trong log CI (đều nằm trong 426 Vitest, không phải lượt chạy bổ sung):

- Paid: electronic-rentals 7, rental-contracts 5, rental-deposit-payment 15, payos 21, payos-return 10.
- MF02: gateway-credentials 16, gateway-types 5, dynamic-sensor 4, ground-mission 13, mission-monitoring 8.
- MF03: device-incidents 28, service-jobs 7, service-material-request 13, service-plan 5, service-reports 5, service-replacement 1, maintenance-schedules 6 và maintenance-history 1.

Đây là **TESTED unit/component**, cùng tồn tại với **UNVERIFIED real API/hardware** ở bảng trên.

## 14. So sánh lint

| Phiên bản / bằng chứng CI đã đọc | Errors | Warnings |
| --- | ---: | ---: |
| Baseline `5b26f880` | 0 | 102 |
| Published HEAD `9762b4f` | 0 | 110 |
| Chênh lệch | 0 | +8 |

Cả hai số đã đọc log CI trong phiên này và chạy lại bằng cùng oxlint 1.86.0/config trên baseline và HEAD: 102 → 110, 0 errors. Raw diff có 27 warning mới/19 warning mất; sau map đường dẫn/symbol/re-export còn đúng tăng ròng 8:

| Warning tăng ròng | Vị trí HEAD | Đánh giá |
| --- | --- | --- |
| only-export-components | `app/routes/applicationPages.jsx:118` | Registry xuất hàm cùng lazy component; hạn chế Fast Refresh |
| only-export-components | `features/consultations/components/VisitSchedule.jsx:11` | Hằng theme cùng component |
| only-export-components | `features/payments/components/PayOsDetailsDialog.jsx:13` | Hằng trạng thái cùng component |
| only-export-components (2) | `features/consultations/components/SurveyReportFields.jsx:3,12` | Hằng/utility cùng component |
| only-export-components | `features/consultations/components/ConsultationHistory.jsx:33` | Utility cùng component |
| exhaustive-deps (2) | `features/consultations/hooks/useSurveyDeviceMarkers.js:6,14` | `mapRef` trở thành tham số hook |

Rule totals: only-export-components 34 → 40, exhaustive-deps 19 → 21; các rule khác không đổi số lượng. Hai marker effects giữ nguyên body và dependency arrays so với baseline sau chuẩn hóa whitespace; caller truyền ref ổn định từ `useRef`. Cảnh báo boundary-layer cũ cũng có wording rộng hơn do refs thành parameters nhưng không thêm count. Giữ các cảnh báo như technical debt: không thấy regression runtime được chứng minh, không đổi lifecycle/polling/listener hoặc chia module thêm chỉ để giảm warning. Không disable lint rules. Artifact chi tiết ngoài Git: `.codex-static-evidence/lint-delta.json`.

## 15. So sánh bundle/build

| Entry | Baseline kB | HEAD kB | Baseline gzip kB | HEAD gzip kB |
| --- | ---: | ---: | ---: | ---: |
| JavaScript | 2265,26 | 2562,63 | 639,39 | 722,76 |
| CSS | 296,62 | 378,70 | 56,95 | 73,64 |

Cả hai production build PASS theo log CI đúng commit được đọc trong phiên này. Chunk-size warning còn tồn tại. Không tuyên bố bundle đã tối ưu hoặc thay lazy loading để ép số mục tiêu.

## 16. Automated tests

Đã đọc GitHub metadata/logs, kiểm `head_sha` và conclusion success:

- [Baseline CI 48163723807](https://github.com/ductrong1710/GFA26SE110/actions/runs/48163723807), job `147822827003`: 138 Node + 426 Vitest, lint/build pass.
- [Frontend CI 48273161317](https://github.com/ductrong1710/GFA26SE110/actions/runs/48273161317), job `148195955469`: **138/138 Node + 426/426 Vitest (60 files) = 564/564**, lint/build pass.
- [MF04 CI 48273161962](https://github.com/ductrong1710/GFA26SE110/actions/runs/48273161962), job `148195957277`: **1 browser test passed**, 36,9s.

Đây là CI xác minh lại, không phải full suite mới chạy trên máy này; không áp dụng cho source mới chưa kiểm thử. Không chạy full Playwright E2E suite.

## 17. Browser tests

| Lượt | Kết quả | Giới hạn |
| --- | --- | --- |
| Edge fixture lịch sử trước CSS cuối | Handover 71/78 pass, 7 fail | Thiếu artifact gốc, không coi 78/78 |
| Dialog lịch sử sau sửa | Handover pass 5 viewport | Không phải full 78 cases |
| MF04 CI đúng HEAD | 1 pass / 36,9s | Chỉ job/spec đã chạy |
| P0 hiện tại (`current-p0`) | 15 pass, 3 fail / 18 | 15 ca có sẵn đạt; 3 ca bổ sung sai fixture, không phải kết luận regression |
| Baseline scheduling + visual ban đầu | 1 pass, 1 fail / 2 | Scheduling đủ 5 viewport đạt; visual sai auth fixture |
| Baseline visual sửa fixture | 1/1 pass | Auth response không gắn pagination |
| Current corrected | 1 pass, 2 fail / 3 | Visual đạt; focus seed draftStep=1 mở bước 2 nên không có input Farm |
| Current focus final | 2/2 pass | Seed draftStep=0, giữ nguyên assertion focus/value, 1440 và 390px |
| Current smoke | 7/7 pass | Hợp đồng 2, thanh toán 2, dynamic sensor 2, service navigation 1 |
| Baseline known tại 1440px | 2 pass, 2 fail / 4 | Hai failure mô tả mục 18; không chạy lại cả sáu biến thể lịch sử |
| Current known tại 1440px | 0 pass, 2 fail / 2 | Cùng assertion thất bại như baseline |

Lượt khởi động khi npm ci chưa xong đã dừng vì thiếu module: lỗi môi trường, không tính vào kết quả ứng dụng. Lượt P0 không được gọi là 18/18 sau khi cộng các lần sửa fixture. Kết quả JSON/log/screenshot nằm trong `.local/refactor-browser/` và `test-results/refactor-*`, đều bị ignore; không thêm vào Git. Các ca bổ sung chỉ là harness tạm, không sửa test chính thức. Không chạy full 78 ca.

Lượt browser chọn lọc dùng harness fixture-only fail-closed riêng: package.json test:e2e trỏ `../BE/GFA26SE110`, Backend harness giả định `../frontend`/`../../FE`, trong khi checkout là `Code/FrontEnd` và `Code/BackEnd`. Đây là lệch layout hiện hữu, không phải refactor regression. Không sửa harness dự án; fixture runner trả 599 cho API fallback, không proxy, chặn external traffic, không chạy API/database và không giả isolation marker. Kết quả từ harness này không được gọi là real Backend acceptance.

## 18. Baseline failures

Đã đối chiếu hai ca đại diện ở 1440px trên cả baseline và HEAD, cùng lỗi tại cùng assertion (**BASELINE_FAILURE**):

- `b913-field-placement.spec.js:266`, `technician keeps an unsaved placement draft through browser history`: sau Back → Forward, selector `Ghi chú` không tồn tại; các assertion lý do điều chỉnh, điểm AE, tọa độ và GPS gốc trước đó đạt. Không kết luận toàn bộ draft bị mất. Source FieldDialog chỉ hiện ghi chú cho type setup/report; cần tác vụ riêng điều tra ngữ cảnh type sau điều hướng.
- `inventory-firmware.spec.js:102`, `Admin selects SKU firmware, retries safely and inherits it for serials`: sau mở Nhập kho → Nhập thủ công, không thấy thông báo lỗi danh mục trình điều khiển mà test kỳ vọng. Chưa kết luận backend registry hoặc firmware thật hỏng; cần điều tra riêng UI/fixture và thời điểm request.

Hai ca baseline khác trong cùng lượt (đối chiếu vị trí/confirm và workbook preview) đạt. Không chạy lại biến thể 390/768, nên không tuyên bố đã tái xác minh cả sáu lỗi handover. Không sửa nghiệp vụ cũ, skip hoặc giảm assertion để làm xanh.

## 19. Regression đã khắc phục

CSS import order đã thuộc published refactor; kiểm tra lại dialog năm viewport đạt. Phiên tiếp quản không phát hiện regression ứng dụng mới có đủ bằng chứng cần sửa; giữ nguyên source tại HEAD. Các lỗi fixture bổ sung được sửa riêng trong harness tạm, không thay production.

## 20. BLOCKED / UNVERIFIED

- Artifact 78 ca và ảnh gốc không tìm thấy; không thể chứng minh lại khác biệt gốc chỉ từ handover.
- Paid/MF02/MF03 Backend thật, PayOS thật, firmware và phần cứng: UNVERIFIED; không chuyển sang Backend nghiệp vụ để thử ghi.
- Không chạy lại toàn bộ 78 ca hoặc mọi biến thể lỗi lịch sử ở 390/768px. Lint delta đã đối chiếu và giữ lại có lý do ở mục 14.

## 21. Rủi ro còn lại

Bundle lớn, dependency ngược và global CSS xuyên feature. Focus và bản nháp đã kiểm tra chọn lọc; source map có cleanup observer/map/listener/layer và address search AbortController/timer. Chưa stress-test mọi chu kỳ mount/unmount. Unit xanh không bảo đảm tất cả backend integration/responsive/physical device behavior. Các giới hạn MF02/MF03 trong Backend không biến thành hoàn thành nhờ đổi thư mục.

## 22. Mức sẵn sàng demo

Published HEAD có bằng chứng unit/component, build và MF04 CI thành công. Demo dựa trên các luồng đã xác minh cụ thể; chưa tuyên bố 100% MF01–MF04/paid/hardware sẵn sàng. Không commit/push tự động.

## Phụ lục A — Mapping khôi phục từ Git

Lệnh `git diff --name-status -M 5b26f880 9762b4f` trả 296 rename. Bảy source cũ còn lại thành delete/add do chia nhỏ; đối chiếu basename, declaration/export và nội dung để phục hồi tổng 303 vị trí. Similarity là heuristic Git, không chứng minh behavior tương đương. Đây không phải manifest TEMP cũ.

| Old path | Current path | Căn cứ |
| --- | --- | --- |
| `src/config/api.js` | `src/app/config/api.js` | `R100` |
| `src/config/backendPermissions.js` | `src/app/config/backendPermissions.js` | `R100` |
| `src/config/navigation.js` | `src/app/config/navigation.js` | `R100` |
| `src/config/permissions.js` | `src/app/config/permissions.js` | `R100` |
| `src/config/roles.js` | `src/app/config/roles.js` | `R100` |
| `src/layouts/AppShell.jsx` | `src/app/layouts/AppShell.jsx` | `R090` |
| `src/components/app/AppSidebar.jsx` | `src/app/layouts/AppSidebar.jsx` | `R097` |
| `src/components/app/AppTopbar.jsx` | `src/app/layouts/AppTopbar.jsx` | `R094` |
| `src/layouts/PublicLayout.jsx` | `src/app/layouts/PublicLayout.jsx` | `R060` |
| `src/styles/app-shell.css` | `src/app/layouts/styles/app-shell.css` | `R100` |
| `src/context/ApiManagementProvider.jsx` | `src/app/providers/ApiManagementProvider.jsx` | `R091` |
| `src/context/ApiOperationsProvider.jsx` | `src/app/providers/ApiOperationsProvider.jsx` | `R095` |
| `src/context/AuthContext.jsx` | `src/app/providers/AuthContext.jsx` | `R100` |
| `src/context/AuthProvider.jsx` | `src/app/providers/AuthProvider.jsx` | `R093` |
| `src/context/ManagementContext.jsx` | `src/app/providers/ManagementContext.jsx` | `R100` |
| `src/context/ManagementProvider.jsx` | `src/app/providers/ManagementProvider.jsx` | `R100` |
| `src/context/OperationsContext.jsx` | `src/app/providers/OperationsContext.jsx` | `R100` |
| `src/context/OperationsProvider.jsx` | `src/app/providers/OperationsProvider.jsx` | `R100` |
| `src/components/app/AppPageBoundary.jsx` | `src/app/routes/AppPageBoundary.jsx` | `R094` |
| `src/components/app/ProtectedRoute.jsx` | `src/app/routes/ProtectedRoute.jsx` | `R081` |
| `src/components/RouteScroll.jsx` | `src/app/routes/RouteScroll.jsx` | `R100` |
| `src/config/appRoutes.js` | `src/app/routes/appRoutes.js` | `R099` |
| `src/components/app/InstallationFieldWork.jsx` | `src/features/installations/components/InstallationFieldWork.jsx` | Delete/add; declaration `InstallationFieldWork`, `PageHeading` |
| `src/components/app/InventoryManagement.jsx` | `src/features/inventory/components/InventoryManagement.jsx` | Delete/add; declaration `InventoryManagement` |
| `src/components/app/SiteVisitPanel.jsx` | `src/features/consultations/components/SiteVisitPanel.jsx` | Delete/add; declaration `SiteVisitActions`, `SiteVisitPanel` |
| `src/components/app/StockPreparation.jsx` | `src/features/inventory/components/StockPreparation.jsx` | Delete/add; declaration `StockPreparation` |
| `src/pages/app/AlertsPage.jsx` | `src/features/alerts/pages/AlertsPage.jsx` | `R092` |
| `src/components/AccountLayout.jsx` | `src/features/auth/components/AccountLayout.jsx` | `R100` |
| `src/components/AuthHomeLink.jsx` | `src/features/auth/components/AuthHomeLink.jsx` | `R091` |
| `src/components/PasswordField.jsx` | `src/features/auth/components/PasswordField.jsx` | `R100` |
| `src/pages/app/AccessDeniedPage.jsx` | `src/features/auth/pages/AccessDeniedPage.jsx` | `R086` |
| `src/pages/AccountPage.jsx` | `src/features/auth/pages/AccountPage.jsx` | `R097` |
| `src/pages/PasswordPage.jsx` | `src/features/auth/pages/PasswordPage.jsx` | `R095` |
| `src/pages/RecoveryPage.jsx` | `src/features/auth/pages/RecoveryPage.jsx` | `R098` |
| `src/styles/auth-entry.css` | `src/features/auth/styles/auth-entry.css` | `R100` |
| `src/styles/password-recovery.css` | `src/features/auth/styles/password-recovery.css` | `R100` |
| `src/services/passwordPolicy.js` | `src/features/auth/utils/passwordPolicy.js` | `R100` |
| `src/components/app/ConsultationAssignmentDialog.jsx` | `src/features/consultations/components/ConsultationAssignmentDialog.jsx` | `R096` |
| `src/components/app/ConsultationBinding.jsx` | `src/features/consultations/components/ConsultationBinding.jsx` | `R090` |
| `src/components/app/ConsultationDraftGuard.jsx` | `src/features/consultations/components/ConsultationDraftGuard.jsx` | `R097` |
| `src/components/app/ConsultationReportMap.jsx` | `src/features/consultations/components/ConsultationReportMap.jsx` | `R066` |
| `src/components/app/OnlineConsultationReport.jsx` | `src/features/consultations/components/OnlineConsultationReport.jsx` | `R056` |
| `src/components/app/ProposalPanel.jsx` | `src/features/consultations/components/ProposalPanel.jsx` | `R098` |
| `src/components/app/SiteVisitRouteMap.jsx` | `src/features/consultations/components/SiteVisitRouteMap.jsx` | `R098` |
| `src/components/app/SiteVisitWorkProgressPanel.jsx` | `src/features/consultations/components/SiteVisitWorkProgressPanel.jsx` | `R098` |
| `src/components/app/SurveyPanel.jsx` | `src/features/consultations/components/SurveyPanel.jsx` | `R095` |
| `src/components/app/SurveyVerification.jsx` | `src/features/consultations/components/SurveyVerification.jsx` | `R095` |
| `src/pages/app/ConsultationSurveyPage.jsx` | `src/features/consultations/pages/ConsultationSurveyPage.jsx` | `R052` |
| `src/pages/app/OwnerConsultationsPage.jsx` | `src/features/consultations/pages/OwnerConsultationsPage.jsx` | `R093` |
| `src/pages/app/SiteVisitCalendarPage.jsx` | `src/features/consultations/pages/SiteVisitCalendarPage.jsx` | `R094` |
| `src/pages/app/SiteVisitOfficesPage.jsx` | `src/features/consultations/pages/SiteVisitOfficesPage.jsx` | `R093` |
| `src/styles/consultation-detail.css` | `src/features/consultations/styles/consultation-detail.css` | `R099` |
| `src/styles/consultation-list.css` | `src/features/consultations/styles/consultation-list.css` | `R100` |
| `src/styles/online-consultation-report.css` | `src/features/consultations/styles/online-consultation-report.css` | `R100` |
| `src/styles/site-visit-calendar.css` | `src/features/consultations/styles/site-visit-calendar.css` | `R100` |
| `src/styles/site-visit-offices.css` | `src/features/consultations/styles/site-visit-offices.css` | `R100` |
| `src/styles/site-visit-route.css` | `src/features/consultations/styles/site-visit-route.css` | `R100` |
| `src/components/app/consultationSatelliteLayer.js` | `src/features/consultations/utils/consultationSatelliteLayer.js` | `R100` |
| `src/utils/siteVisitTime.js` | `src/features/consultations/utils/siteVisitTime.js` | `R100` |
| `src/utils/surveySubmission.js` | `src/features/consultations/utils/surveySubmission.js` | `R098` |
| `src/pages/app/CropFlexPolicies.jsx` | `src/features/crop-management/components/CropFlexPolicies.jsx` | `R096` |
| `src/components/app/CropReportForm.jsx` | `src/features/crop-management/components/CropReportForm.jsx` | `R094` |
| `src/components/app/CropSeasonComparison.jsx` | `src/features/crop-management/components/CropSeasonComparison.jsx` | `R081` |
| `src/components/app/CropSeasonCompletion.jsx` | `src/features/crop-management/components/CropSeasonCompletion.jsx` | `R097` |
| `src/components/app/CropSeasonForm.jsx` | `src/features/crop-management/components/CropSeasonForm.jsx` | `R094` |
| `src/components/app/CropSupportDetail.jsx` | `src/features/crop-management/components/CropSupportDetail.jsx` | `R095` |
| `src/components/app/CropSupportEvidence.jsx` | `src/features/crop-management/components/CropSupportEvidence.jsx` | `R095` |
| `src/components/app/CultivationLog.jsx` | `src/features/crop-management/components/CultivationLog.jsx` | `R091` |
| `src/pages/app/CropSeasonsPage.jsx` | `src/features/crop-management/pages/CropSeasonsPage.jsx` | `R087` |
| `src/pages/app/CropSupportPage.jsx` | `src/features/crop-management/pages/CropSupportPage.jsx` | `R084` |
| `src/utils/cropFlex.js` | `src/features/crop-management/utils/cropFlex.js` | `R100` |
| `src/utils/reportCropFlex.js` | `src/features/crop-management/utils/reportCropFlex.js` | `R097` |
| `src/services/api/dashboard.js` | `src/features/dashboard/api/dashboard.js` | `R098` |
| `src/components/app/DashboardOperations.jsx` | `src/features/dashboard/components/DashboardOperations.jsx` | `R089` |
| `src/services/api/useDashboard.js` | `src/features/dashboard/hooks/useDashboard.js` | `R082` |
| `src/pages/app/AdminDashboard.jsx` | `src/features/dashboard/pages/AdminDashboard.jsx` | `R090` |
| `src/pages/app/DashboardPage.jsx` | `src/features/dashboard/pages/DashboardPage.jsx` | `R082` |
| `src/pages/app/EngineerDashboard.jsx` | `src/features/dashboard/pages/EngineerDashboard.jsx` | `R090` |
| `src/pages/app/FarmOwnerDashboard.jsx` | `src/features/dashboard/pages/FarmOwnerDashboard.jsx` | `R092` |
| `src/styles/farm-owner-dashboard.css` | `src/features/dashboard/styles/farm-owner-dashboard.css` | `R100` |
| `src/services/api/gatewayCredentials.js` | `src/features/devices/api/gatewayCredentials.js` | `R093` |
| `src/components/app/AssetHistoryDialog.jsx` | `src/features/devices/components/AssetHistoryDialog.jsx` | `R080` |
| `src/components/app/AssetMetadata.jsx` | `src/features/devices/components/AssetMetadata.jsx` | `R089` |
| `src/components/app/GatewayCredentialDialog.jsx` | `src/features/devices/components/GatewayCredentialDialog.jsx` | `R095` |
| `src/components/app/GatewayDetailDialog.jsx` | `src/features/devices/components/GatewayDetailDialog.jsx` | `R081` |
| `src/pages/app/DevicesPage.jsx` | `src/features/devices/pages/DevicesPage.jsx` | `R090` |
| `src/components/app/FarmAccess.jsx` | `src/features/farms/components/FarmAccess.jsx` | `R090` |
| `src/components/app/FarmMonitoringMap.jsx` | `src/features/farms/components/FarmMonitoringMap.jsx` | `R098` |
| `src/components/app/FarmOverviewMap.jsx` | `src/features/farms/components/FarmOverviewMap.jsx` | `R100` |
| `src/components/app/FarmRecordDialog.jsx` | `src/features/farms/components/FarmRecordDialog.jsx` | `R097` |
| `src/components/app/FarmSurveys.jsx` | `src/features/farms/components/FarmSurveys.jsx` | `R090` |
| `src/components/app/FarmZoneMap.jsx` | `src/features/farms/components/FarmZoneMap.jsx` | `R100` |
| `src/components/app/GeographicFarmMap.jsx` | `src/features/farms/components/GeographicFarmMap.jsx` | `R097` |
| `src/services/api/useFarmWorkspace.js` | `src/features/farms/hooks/useFarmWorkspace.js` | `R079` |
| `src/pages/app/FarmSurveyDetailPage.jsx` | `src/features/farms/pages/FarmSurveyDetailPage.jsx` | `R079` |
| `src/pages/app/FarmsPage.jsx` | `src/features/farms/pages/FarmsPage.jsx` | `R092` |
| `src/pages/app/farmSelection.js` | `src/features/farms/utils/farmSelection.js` | `R100` |
| `src/pages/app/DeviceIncidentsPage.jsx` | `src/features/incidents/components/IncidentForm.jsx` | `R059` |
| `src/pages/app/incidentDraft.js` | `src/features/incidents/utils/incidentDraft.js` | `R097` |
| `src/services/api/installationHardware.js` | `src/features/installations/api/installationHardware.js` | `R084` |
| `src/components/app/InstallationAcceptanceTile.jsx` | `src/features/installations/components/InstallationAcceptanceTile.jsx` | `R079` |
| `src/components/app/InstallationAssignmentOverview.jsx` | `src/features/installations/components/InstallationAssignmentOverview.jsx` | `R097` |
| `src/components/app/InstallationBoundaries.jsx` | `src/features/installations/components/InstallationBoundaries.jsx` | `R081` |
| `src/components/app/InstallationBoundaryMap.jsx` | `src/features/installations/components/InstallationBoundaryMap.jsx` | `R098` |
| `src/components/app/InstallationConnections.jsx` | `src/features/installations/components/InstallationConnections.jsx` | `R097` |
| `src/components/app/InstallationDeviceAllocation.jsx` | `src/features/installations/components/InstallationDeviceAllocation.jsx` | `R093` |
| `src/components/app/InstallationDossiers.jsx` | `src/features/installations/components/InstallationDossiers.jsx` | `R090` |
| `src/components/app/InstallationPlacementMap.jsx` | `src/features/installations/components/InstallationPlacementMap.jsx` | `R096` |
| `src/components/app/InstallationRemediation.jsx` | `src/features/installations/components/InstallationRemediation.jsx` | `R094` |
| `src/components/app/InstallationReportForm.jsx` | `src/features/installations/components/InstallationReportForm.jsx` | `R093` |
| `src/components/app/InstallationReports.jsx` | `src/features/installations/components/InstallationReports.jsx` | `R092` |
| `src/components/app/InstallationSurveyModal.jsx` | `src/features/installations/components/InstallationSurveyModal.jsx` | `R096` |
| `src/components/app/InstallationSurveySnapshot.jsx` | `src/features/installations/components/InstallationSurveySnapshot.jsx` | `R094` |
| `src/components/app/InstallationTests.jsx` | `src/features/installations/components/InstallationTests.jsx` | `R080` |
| `src/components/app/JobAssignmentForm.jsx` | `src/features/installations/components/JobAssignmentForm.jsx` | `R097` |
| `src/components/app/PaidInstallationDossier.jsx` | `src/features/installations/components/PaidInstallationDossier.jsx` | `R095` |
| `src/pages/app/InstallationAcceptancePage.jsx` | `src/features/installations/pages/InstallationAcceptancePage.jsx` | `R095` |
| `src/pages/app/InstallationAdminPages.jsx` | `src/features/installations/pages/InstallationAdminPages.jsx` | `R096` |
| `src/pages/app/InstallationJobsPage.jsx` | `src/features/installations/pages/InstallationJobsPage.jsx` | `R094` |
| `src/pages/app/InstallationRequestsPage.jsx` | `src/features/installations/pages/InstallationRequestsPage.jsx` | `R096` |
| `src/styles/installation-assignment-overview.css` | `src/features/installations/styles/installation-assignment-overview.css` | `R100` |
| `src/styles/installation-field-workspace.css` | `src/features/installations/styles/installation-field-workspace.css` | `R100` |
| `src/styles/installation-request-detail.css` | `src/features/installations/styles/installation-request-detail.css` | `R100` |
| `src/styles/installation-survey-modal.css` | `src/features/installations/styles/installation-survey-modal.css` | `R100` |
| `src/utils/installationPlacement.js` | `src/features/installations/utils/installationPlacement.js` | `R100` |
| `src/components/app/installationPlacementDraft.js` | `src/features/installations/utils/installationPlacementDraft.js` | `R091` |
| `src/components/app/CatalogProductImage.jsx` | `src/features/inventory/components/CatalogProductImage.jsx` | `R087` |
| `src/components/app/FirmwareDriverField.jsx` | `src/features/inventory/components/FirmwareDriverField.jsx` | `R096` |
| `src/components/app/InventoryWorkbookImport.jsx` | `src/features/inventory/components/InventoryWorkbookImport.jsx` | `R097` |
| `src/pages/app/InventoryPage.jsx` | `src/features/inventory/pages/InventoryPage.jsx` | `R077` |
| `src/pages/app/StockRequestsPage.jsx` | `src/features/inventory/pages/StockRequestsPage.jsx` | `R094` |
| `src/styles/installation-quantity-request.css` | `src/features/inventory/styles/installation-quantity-request.css` | `R100` |
| `src/styles/installation-stock-pickup.css` | `src/features/inventory/styles/installation-stock-pickup.css` | `R100` |
| `src/styles/stock-quantity-review.css` | `src/features/inventory/styles/stock-quantity-review.css` | `R100` |
| `src/components/app/MaintenanceHistory.jsx` | `src/features/maintenance/components/MaintenanceHistory.jsx` | `R081` |
| `src/components/app/MaintenanceScheduleForm.jsx` | `src/features/maintenance/components/MaintenanceScheduleForm.jsx` | `R096` |
| `src/pages/app/MaintenanceSchedulesPage.jsx` | `src/features/maintenance/pages/MaintenanceSchedulesPage.jsx` | `R089` |
| `src/services/api/planning.js` | `src/features/missions/api/planning.js` | `R099` |
| `src/services/api/telloPlanning.js` | `src/features/missions/api/telloPlanning.js` | `R100` |
| `src/components/app/GroundMissionForm.jsx` | `src/features/missions/components/GroundMissionForm.jsx` | `R097` |
| `src/components/app/MissionLaunchPanel.jsx` | `src/features/missions/components/MissionLaunchPanel.jsx` | `R095` |
| `src/components/app/MissionMonitoringMap.jsx` | `src/features/missions/components/MissionMonitoringMap.jsx` | `R097` |
| `src/components/app/MissionNoteImages.jsx` | `src/features/missions/components/MissionNoteImages.jsx` | `R073` |
| `src/components/app/MissionRouteMap.jsx` | `src/features/missions/components/MissionRouteMap.jsx` | `R098` |
| `src/components/app/UavServiceCreateForm.jsx` | `src/features/missions/components/UavServiceCreateForm.jsx` | `R091` |
| `src/components/app/UavServiceForms.jsx` | `src/features/missions/components/UavServiceForms.jsx` | `R097` |
| `src/components/app/WaypointEditor.jsx` | `src/features/missions/components/WaypointEditor.jsx` | `R095` |
| `src/pages/app/CreateMissionPage.jsx` | `src/features/missions/pages/CreateMissionPage.jsx` | `R094` |
| `src/pages/app/MissionDetailPage.jsx` | `src/features/missions/pages/MissionDetailPage.jsx` | `R094` |
| `src/pages/app/MissionsPage.jsx` | `src/features/missions/pages/MissionsPage.jsx` | `R091` |
| `src/pages/app/UavServicesPage.jsx` | `src/features/missions/pages/UavServicesPage.jsx` | `R093` |
| `src/styles/mission-monitoring.css` | `src/features/missions/styles/mission-monitoring.css` | `R100` |
| `src/styles/missions.css` | `src/features/missions/styles/missions.css` | `R100` |
| `src/services/api/analytics.js` | `src/features/monitoring/api/analytics.js` | `R100` |
| `src/services/api/monitoring.js` | `src/features/monitoring/api/monitoring.js` | `R093` |
| `src/components/app/EnvironmentalChart.jsx` | `src/features/monitoring/components/EnvironmentalChart.jsx` | `R097` |
| `src/components/app/UnresolvedReadings.jsx` | `src/features/monitoring/components/UnresolvedReadings.jsx` | `R080` |
| `src/components/app/ZoneComparison.jsx` | `src/features/monitoring/components/ZoneComparison.jsx` | `R089` |
| `src/services/api/useAnalytics.js` | `src/features/monitoring/hooks/useAnalytics.js` | `R085` |
| `src/services/api/useReadingQuery.js` | `src/features/monitoring/hooks/useReadingQuery.js` | `R090` |
| `src/pages/app/SensorDataPage.jsx` | `src/features/monitoring/pages/SensorDataPage.jsx` | `R094` |
| `src/pages/app/SerialTimeReviews.jsx` | `src/features/monitoring/pages/SerialTimeReviews.jsx` | `R094` |
| `src/pages/app/SyncPage.jsx` | `src/features/monitoring/pages/SyncPage.jsx` | `R089` |
| `src/styles/analytics.css` | `src/features/monitoring/styles/analytics.css` | `R100` |
| `src/styles/sync.css` | `src/features/monitoring/styles/sync.css` | `R100` |
| `src/components/app/NotificationsPanel.jsx` | `src/features/notifications/components/NotificationsPanel.jsx` | `R098` |
| `src/services/api/useNotifications.js` | `src/features/notifications/hooks/useNotifications.js` | `R096` |
| `src/pages/app/NotificationsPage.jsx` | `src/features/notifications/pages/NotificationsPage.jsx` | `R072` |
| `src/components/app/RentalPaymentLink.jsx` | `src/features/payments/components/RentalPaymentLink.jsx` | `R096` |
| `src/pages/PayOsReturnPage.jsx` | `src/features/payments/pages/PayOsReturnPage.jsx` | `R098` |
| `src/pages/app/PaymentsPage.jsx` | `src/features/payments/pages/PaymentsPage.jsx` | `R089` |
| `src/pages/app/RentalDepositPaymentPage.jsx` | `src/features/payments/pages/RentalDepositPaymentPage.jsx` | `R090` |
| `src/styles/payos-return.css` | `src/features/payments/styles/payos-return.css` | `R100` |
| `src/components/ConsultationButton.jsx` | `src/features/public/components/ConsultationButton.jsx` | `R092` |
| `src/components/app/EquipmentDialog.jsx` | `src/features/public/components/EquipmentDialog.jsx` | `R096` |
| `src/components/FeatureSection.jsx` | `src/features/public/components/FeatureSection.jsx` | `R098` |
| `src/components/FloatingContactDock.jsx` | `src/features/public/components/FloatingContactDock.jsx` | `R092` |
| `src/components/HeroSection.jsx` | `src/features/public/components/HeroSection.jsx` | `R094` |
| `src/components/PublicDeviceCard.jsx` | `src/features/public/components/PublicDeviceCard.jsx` | `R095` |
| `src/components/PublicInformation.jsx` | `src/features/public/components/PublicInformation.jsx` | `R092` |
| `src/components/ResourceSection.jsx` | `src/features/public/components/ResourceSection.jsx` | `R097` |
| `src/components/Reveal.jsx` | `src/features/public/components/Reveal.jsx` | `R100` |
| `src/components/SensorBand.jsx` | `src/features/public/components/SensorBand.jsx` | `R094` |
| `src/components/SiteFooter.jsx` | `src/features/public/components/SiteFooter.jsx` | `R096` |
| `src/components/SiteHeader.jsx` | `src/features/public/components/SiteHeader.jsx` | `R099` |
| `src/components/WorkflowSection.jsx` | `src/features/public/components/WorkflowSection.jsx` | `R098` |
| `src/pages/ConsultationPage.jsx` | `src/features/public/pages/ConsultationPage.jsx` | `R096` |
| `src/pages/EquipmentDetailPage.jsx` | `src/features/public/pages/EquipmentDetailPage.jsx` | `R093` |
| `src/pages/EquipmentPage.jsx` | `src/features/public/pages/EquipmentPage.jsx` | `R092` |
| `src/pages/HomePage.jsx` | `src/features/public/pages/HomePage.jsx` | `R100` |
| `src/pages/NotFoundPage.jsx` | `src/features/public/pages/NotFoundPage.jsx` | `R100` |
| `src/styles/homepage-equipment.css` | `src/features/public/styles/homepage-equipment.css` | `R100` |
| `src/styles/homepage-hero.css` | `src/features/public/styles/homepage-hero.css` | `R093` |
| `src/styles/site-header.css` | `src/features/public/styles/site-header.css` | `R100` |
| `src/pages/app/RentalDepositPolicy.jsx` | `src/features/rentals/components/RentalDepositPolicy.jsx` | `R093` |
| `src/components/app/RentalExceptionPanel.jsx` | `src/features/rentals/components/RentalExceptionPanel.jsx` | `R095` |
| `src/pages/app/RentalPdfPreview.jsx` | `src/features/rentals/components/RentalPdfPreview.jsx` | `R096` |
| `src/pages/app/RentalRenewals.jsx` | `src/features/rentals/components/RentalRenewals.jsx` | `R094` |
| `src/pages/app/RentalRetrievalFlights.jsx` | `src/features/rentals/components/RentalRetrievalFlights.jsx` | `R097` |
| `src/config/rentalContractSettings.js` | `src/features/rentals/constants/rentalContractSettings.js` | `R100` |
| `src/pages/app/ElectronicRentals.jsx` | `src/features/rentals/pages/ElectronicRentals.jsx` | `R058` |
| `src/pages/app/RentalContractSettings.jsx` | `src/features/rentals/pages/RentalContractSettings.jsx` | `R096` |
| `src/pages/app/RentalContractsPage.jsx` | `src/features/rentals/pages/RentalContractsPage.jsx` | `R093` |
| `src/pages/app/RentalRetrievals.jsx` | `src/features/rentals/pages/RentalRetrievals.jsx` | `R096` |
| `src/pages/app/RentalSupplements.jsx` | `src/features/rentals/pages/RentalSupplements.jsx` | `R055` |
| `src/styles/electronic-rental.css` | `src/features/rentals/styles/electronic-rental.css` | `R100` |
| `src/styles/rental-contract-settings.css` | `src/features/rentals/styles/rental-contract-settings.css` | `R100` |
| `src/styles/rental-retrievals.css` | `src/features/rentals/styles/rental-retrievals.css` | `R100` |
| `src/utils/zoneExpansionTerm.js` | `src/features/rentals/utils/zoneExpansionTerm.js` | `R100` |
| `src/services/api/reportCsv.js` | `src/features/reports/api/reportCsv.js` | `R087` |
| `src/services/api/reports.js` | `src/features/reports/api/reports.js` | `R096` |
| `src/config/reports.js` | `src/features/reports/constants/reports.js` | `R084` |
| `src/pages/app/ReportsPage.jsx` | `src/features/reports/pages/ReportsPage.jsx` | `R093` |
| `src/styles/reports.css` | `src/features/reports/styles/reports.css` | `R100` |
| `src/components/app/ChannelHistory.jsx` | `src/features/sensors/components/ChannelHistory.jsx` | `R087` |
| `src/components/app/DynamicSensorConfiguration.jsx` | `src/features/sensors/components/DynamicSensorConfiguration.jsx` | `R096` |
| `src/components/app/SensorConfiguration.jsx` | `src/features/sensors/components/SensorConfiguration.jsx` | `R094` |
| `src/components/app/SensorLocationMap.jsx` | `src/features/sensors/components/SensorLocationMap.jsx` | `R095` |
| `src/components/app/ThresholdHistory.jsx` | `src/features/sensors/components/ThresholdHistory.jsx` | `R084` |
| `src/pages/app/SensorDetailPage.jsx` | `src/features/sensors/pages/SensorDetailPage.jsx` | `R083` |
| `src/pages/app/SensorsPage.jsx` | `src/features/sensors/pages/SensorsPage.jsx` | `R089` |
| `src/components/app/PricingVersionHistory.jsx` | `src/features/service-jobs/components/PricingVersionHistory.jsx` | `R096` |
| `src/components/app/ServiceIssueMovement.jsx` | `src/features/service-jobs/components/ServiceIssueMovement.jsx` | `R076` |
| `src/components/app/ServiceJobAssignmentForm.jsx` | `src/features/service-jobs/components/ServiceJobAssignmentForm.jsx` | `R096` |
| `src/pages/app/ServiceJobsPage.jsx` | `src/features/service-jobs/components/ServiceJobDetail.jsx` | `R068` |
| `src/components/app/ServiceMaterialRequestForm.jsx` | `src/features/service-jobs/components/ServiceMaterialRequestForm.jsx` | `R095` |
| `src/components/app/ServiceMaterialRequests.jsx` | `src/features/service-jobs/components/ServiceMaterialRequests.jsx` | `R095` |
| `src/components/app/ServiceMaterialReview.jsx` | `src/features/service-jobs/components/ServiceMaterialReview.jsx` | `R095` |
| `src/components/app/ServicePlan.jsx` | `src/features/service-jobs/components/ServicePlan.jsx` | `R096` |
| `src/components/app/ServiceReportForm.jsx` | `src/features/service-jobs/components/ServiceReportForm.jsx` | `R093` |
| `src/components/app/ServiceReports.jsx` | `src/features/service-jobs/components/ServiceReports.jsx` | `R094` |
| `src/components/app/ServiceVisits.jsx` | `src/features/service-jobs/components/ServiceVisits.jsx` | `R096` |
| `src/pages/app/TechnicalFees.jsx` | `src/features/service-jobs/components/TechnicalFees.jsx` | `R095` |
| `src/pages/app/ServicePricingPage.jsx` | `src/features/service-jobs/pages/ServicePricingPage.jsx` | `R093` |
| `src/styles/service-visits.css` | `src/features/service-jobs/styles/service-visits.css` | `R100` |
| `src/components/app/serviceMaterialDraft.js` | `src/features/service-jobs/utils/serviceMaterialDraft.js` | `R097` |
| `src/utils/technicalFee.js` | `src/features/service-jobs/utils/technicalFee.js` | `R100` |
| `src/components/app/DevicePublicationDialog.jsx` | `src/features/settings/components/DevicePublicationDialog.jsx` | `R097` |
| `src/components/app/QuickContactSettings.jsx` | `src/features/settings/components/QuickContactSettings.jsx` | `R096` |
| `src/pages/app/SettingsPage.jsx` | `src/features/settings/pages/SettingsPage.jsx` | `R094` |
| `src/styles/content-management.css` | `src/features/settings/styles/content-management.css` | `R100` |
| `src/pages/app/UsersPage.jsx` | `src/features/users/pages/UsersPage.jsx` | `R094` |
| `src/pages/app/ConsultationsPage.jsx` | `src/features/consultations/pages/ConsultationsPage.jsx` | Delete/add; declaration `ConsultationListDetailLink`, `ConsultationListStatus`, `ConsultationsPage` |
| `src/pages/app/CropConversions.jsx` | `src/features/crop-management/pages/CropConversions.jsx` | Delete/add; declaration `CropConversionsPage` |
| `src/pages/app/ZoneExpansion.jsx` | `src/features/rentals/pages/ZoneExpansion.jsx` | Delete/add; declaration `ZoneExpansionPage` |
| `src/services/api/adapters.js` | `src/shared/api/adapters.js` | `R093` |
| `src/services/api/apiClient.js` | `src/shared/api/apiClient.js` | `R098` |
| `src/services/api/authStorage.js` | `src/shared/api/authStorage.js` | `R100` |
| `src/services/api/index.js` | `src/shared/api/index.js` | `R072` |
| `src/services/api/resources.js` | `src/shared/api/resources.js` | `R100` |
| `src/services/api/roles.js` | `src/shared/api/roles.js` | `R100` |
| `src/services/api/selectors.js` | `src/shared/api/selectors.js` | `R100` |
| `src/services/api/session.js` | `src/shared/api/session.js` | `R100` |
| `src/components/app/AdminHistory.jsx` | `src/shared/components/AdminHistory.jsx` | `R091` |
| `src/components/app/ApiState.jsx` | `src/shared/components/ApiState.jsx` | `R086` |
| `src/components/app/AppIcon.jsx` | `src/shared/components/AppIcon.jsx` | `R097` |
| `src/components/app/BoundaryEditorMap.jsx` | `src/shared/components/BoundaryEditorMap.jsx` | `R097` |
| `src/components/Breadcrumb.jsx` | `src/shared/components/Breadcrumb.jsx` | `R100` |
| `src/components/app/CurrentLocationControl.jsx` | `src/shared/components/CurrentLocationControl.jsx` | `R100` |
| `src/components/app/EvidenceImages.jsx` | `src/shared/components/EvidenceImages.jsx` | `R099` |
| `src/components/app/FieldBoundaryEditor.jsx` | `src/shared/components/FieldBoundaryEditor.jsx` | `R099` |
| `src/components/app/GoogleMapLinkInput.jsx` | `src/shared/components/GoogleMapLinkInput.jsx` | `R095` |
| `src/components/Icon.jsx` | `src/shared/components/Icon.jsx` | `R100` |
| `src/components/app/ManagementDialog.jsx` | `src/shared/components/ManagementDialog.jsx` | `R097` |
| `src/components/app/PaperEvidence.jsx` | `src/shared/components/PaperEvidence.jsx` | `R100` |
| `src/config/operationLabels.js` | `src/shared/constants/operationLabels.js` | `R100` |
| `src/services/api/useApiQuery.js` | `src/shared/hooks/useApiQuery.js` | `R098` |
| `src/styles/admin-workspace.css` | `src/shared/styles/admin-workspace.css` | `R100` |
| `src/styles/app-permissions.css` | `src/shared/styles/app-permissions.css` | `R100` |
| `src/styles/app-tokens.css` | `src/shared/styles/app-tokens.css` | `R100` |
| `src/styles/app-ui.css` | `src/shared/styles/app-ui.css` | `R100` |
| `src/styles/boundary-map.css` | `src/shared/styles/boundary-map.css` | `R100` |
| `src/styles/breadcrumb.css` | `src/shared/styles/breadcrumb.css` | `R100` |
| `src/styles/management.css` | `src/shared/styles/management.css` | `R100` |
| `src/styles/operations.css` | `src/shared/styles/operations.css` | `R100` |
| `src/components/app/ui/AlertSeverityBadge.jsx` | `src/shared/ui/AlertSeverityBadge.jsx` | `R100` |
| `src/components/app/ui/BatteryIndicator.jsx` | `src/shared/ui/BatteryIndicator.jsx` | `R096` |
| `src/components/app/ui/ChartCard.jsx` | `src/shared/ui/ChartCard.jsx` | `R100` |
| `src/components/app/ui/DataTable.jsx` | `src/shared/ui/DataTable.jsx` | `R099` |
| `src/components/app/ui/DeviceStatus.jsx` | `src/shared/ui/DeviceStatus.jsx` | `R091` |
| `src/components/app/ui/EmptyState.jsx` | `src/shared/ui/EmptyState.jsx` | `R086` |
| `src/components/app/ui/FilterBar.jsx` | `src/shared/ui/FilterBar.jsx` | `R092` |
| `src/components/app/ui/MetricCard.jsx` | `src/shared/ui/MetricCard.jsx` | `R100` |
| `src/components/app/ui/PageHeader.jsx` | `src/shared/ui/PageHeader.jsx` | `R087` |
| `src/components/app/ui/PageTitle.jsx` | `src/shared/ui/PageTitle.jsx` | `R088` |
| `src/components/app/ui/ProgressBar.jsx` | `src/shared/ui/ProgressBar.jsx` | `R096` |
| `src/components/app/ui/README.md` | `src/shared/ui/README.md` | `R096` |
| `src/components/app/ui/SectionCard.jsx` | `src/shared/ui/SectionCard.jsx` | `R095` |
| `src/components/app/ui/StatCard.jsx` | `src/shared/ui/StatCard.jsx` | `R096` |
| `src/components/app/ui/StatusBadge.jsx` | `src/shared/ui/StatusBadge.jsx` | `R091` |
| `src/components/app/ui/TablePagination.jsx` | `src/shared/ui/TablePagination.jsx` | `R098` |
| `src/components/app/ui/index.js` | `src/shared/ui/index.js` | `R100` |
| `src/components/app/ui/uiState.js` | `src/shared/ui/uiState.js` | `R098` |
| `src/utils/boundaryMatching.js` | `src/shared/utils/boundaryMatching.js` | `R100` |
| `src/utils/display.js` | `src/shared/utils/display.js` | `R100` |
| `src/utils/errorMessage.js` | `src/shared/utils/errorMessage.js` | `R100` |
| `src/utils/geo.js` | `src/shared/utils/geo.js` | `R100` |
| `src/components/app/mapTiles.js` | `src/shared/utils/mapTiles.js` | `R098` |
| `src/utils/quickContacts.js` | `src/shared/utils/quickContacts.js` | `R100` |
| `src/utils/routeParams.js` | `src/shared/utils/routeParams.js` | `R100` |
| `src/utils/toast.js` | `src/shared/utils/toast.js` | `R100` |
| `src/utils/vietnamese.js` | `src/shared/utils/vietnamese.js` | `R100` |
| `src/utils/workflowText.js` | `src/shared/utils/workflowText.js` | `R100` |

## Phụ lục B — Chín module ưu tiên và extraction

Các child dưới đây được xác định qua import/re-export và top-level declaration cùng tên trong baseline. Bảng không suy từ việc cùng thư mục rằng mọi file đều xuất phát từ một parent. Các hook mới tách từ effect inline không có tên cũ được ghi rõ là structural extraction. Parent giữ orchestration/state hiện hữu.

### OnlineConsultationReport

`src/components/app/OnlineConsultationReport.jsx` → `src/features/consultations/components/OnlineConsultationReport.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/consultations/utils/reportDraft.js` | `containsDraftSnapshot`, `draftStep`, `hasTimeZone`, `initial`, `reportError`, `reportStatus`, `serializeZone`, `steps` |
| `src/features/consultations/utils/reportPricing.js` | `formatVnd`, `monthlyRental`, `periodRental`, `proposedQuantity`, `rentalPriceChanged` |
| `src/features/consultations/components/ProposedDeviceMap.jsx` | `ProposedDeviceMap`, `ZoneConnectionWarnings` |
| `src/features/consultations/utils/reportMeasurements.js` | `legacyMeasurements`, `matchesMeasurement`, `measurementKey`, `measurementLabel`, `measurementLabels`, `monitoring`, `productMeasurements` |
| `src/features/consultations/utils/reportVerification.js` | `draftSurveyChecks`, `farmCheckFields`, `farmChecks`, `observedZoneCheckKinds`, `power`, `verification`, `withoutCheck`, `zoneCheckFields` |
| `src/features/consultations/components/ReportWarning.jsx` | `ReportWarning` |
| `src/features/consultations/utils/surveyArea.js` | `declaredHa`, `ha`, `number`, `polygonHa`, `zonesHa` |
| `src/features/consultations/components/SurveyReportFields.jsx` | `Field`, `VerificationChoices`, `farmFieldPlaceholders`, `zoneFieldPlaceholders` |
| `src/features/consultations/components/SurveyCropFlex.jsx` | `CropFlexComparison`, `ZoneCropFlex` |
| `src/features/consultations/utils/reportCropFlexPolicy.js` | `staleCropFlex` |
| `src/features/consultations/utils/farmDeviceProposal.js` | `defaultFarmRoles`, `emptyFarmDevices`, `farmDeviceRole` |
| `src/features/consultations/components/FarmDeviceEditor.jsx` | `FarmDeviceEditor` |
| `src/features/consultations/components/ReportReview.jsx` | `ReportReview`, `reportReviewTabs` |
| `src/features/consultations/hooks/useConsultationReports.js` | `useConsultationReports` |
| `src/features/consultations/components/AdjustmentComparison.jsx` | `AdjustmentComparison` |
| `src/features/consultations/components/SurveyFarmFields.jsx`, `SurveyZoneFields.jsx` | Form JSX tách từ parent; props/callback giữ state ở parent |

### SiteVisitPanel

`src/components/app/SiteVisitPanel.jsx` → `src/features/consultations/components/SiteVisitPanel.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/consultations/utils/visitSchedule.js` | `calendarDate`, `date`, `day`, `displayVisitDuration`, `minute`, `money`, `nextAppointmentMinute`, `readVisitDuration`, `schedulePreview`, `surveyPlan` |
| `src/features/consultations/components/VisitSchedule.jsx` | `CompactVisitSchedule`, `PreparationFields`, `SurveyDurationFields`, `preparationHoursLabel`, `visitFormTheme` |
| `src/features/consultations/constants/visitStatus.js` | `payOsLabels`, `paymentLabels`, `reviewLabels` |
| `src/features/payments/components/PayOsDetailsDialog.jsx` | `PayOsDetailsDialog`, `payOsResults` |
| `src/features/consultations/components/RouteAdjustmentDialog.jsx` | `RouteAdjustmentDialog` |
| `src/features/consultations/components/VisitFact.jsx` | `VisitFact` |
| `src/features/consultations/components/VisitCountdown.jsx` | `VisitCountdown` |
| `src/features/consultations/components/VisitReport.jsx` | `VisitReport`, `VisitReportDetails` |
| `src/features/consultations/components/RouteFee.jsx` | `RouteFee` |

### InstallationFieldWork

`src/components/app/InstallationFieldWork.jsx` → `src/features/installations/components/InstallationFieldWork.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/installations/constants/fieldWork.js` | `actions`, `button`, `primary`, `reportStatus`, `stockReturnLabels` |
| `src/features/installations/components/FieldReportContent.jsx` | `FieldReportContent`, `ReportTestEvidence`, `ReportVersionList` |
| `src/features/installations/components/StockReturnDialog.jsx` | `StockReturnDialog` |
| `src/features/installations/components/TripProgress.jsx` | `InstallationActualTimes`, `TripActualTimeCards`, `TripProgress`, `TripRoute` |
| `src/features/installations/components/InstallationDeviceGroups.jsx` | `DeviceGroups`, `PlacementDetails`, `SpareSummary` |
| `src/features/installations/components/FieldFaults.jsx` | `FaultDeviceCards`, `FaultList`, `ShortageList` |
| `src/features/installations/components/ReturnVisitSchedule.jsx` | `ReturnVisitSchedule` |
| `src/features/installations/components/FieldDialog.jsx` | `FieldDialog` |

### ConsultationsPage

`src/pages/app/ConsultationsPage.jsx` → `src/features/consultations/pages/ConsultationsPage.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/consultations/constants/consultationStatus.js` | `adjustmentLabels`, `assignmentRefreshInterval`, `channelLabels`, `consultationFilters`, `endedByCustomerLabel`, `statusLabels`, `unknownName` |
| `src/features/consultations/pages/ConsultationDetailPage.jsx` | `ConsultationDetail`, `ConsultationDetailPage` |

### InventoryManagement

`src/components/app/InventoryManagement.jsx` → `src/features/inventory/components/InventoryManagement.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/inventory/utils/inventoryCatalog.js` | `measurementsList`, `measurementsText`, `pageSize`, `root`, `statusLabel`, `statusLabels`, `stockCurrency` |
| `src/features/inventory/components/InventorySpecifications.jsx` | `InventorySpecifications` |
| `src/features/inventory/components/AddDeviceDialog.jsx` | `AddDeviceDialog` |
| `src/features/inventory/components/InventoryImportDialog.jsx` | `ImportDialog` |
| `src/features/inventory/components/EditInventoryType.jsx` | `EditInventoryType` |

### StockPreparation

`src/components/app/StockPreparation.jsx` → `src/features/inventory/components/StockPreparation.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/inventory/utils/stockPreparation.js` | `fieldKey`, `quantityError`, `quantityRows`, `status`, `stockReportLabels`, `stockScope` |
| `src/features/inventory/components/StockReportDetails.jsx` | `StockReportDetails`, `StockReportHistory` |
| `src/features/inventory/components/QuantityRequest.jsx` | `MainEquipmentList`, `QuantityRequest` |
| `src/features/inventory/components/StockPickupForm.jsx` | `StockPreparationForm` |

### CropConversions

`src/pages/app/CropConversions.jsx` → `src/features/crop-management/pages/CropConversions.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/crop-management/constants/cropConversion.js` | `actions`, `cropConversionPath`, `date`, `declineCategories`, `endpoint`, `estimateStatuses`, `packages`, `planStatuses`, `responseActions`, `statuses` |
| `src/features/crop-management/components/CropConversionZoneAction.jsx` | `CropConversionZoneAction`, `CropFlexLimit`, `RequestDialog` |
| `src/features/crop-management/components/ConversionPlan.jsx` | `DeviceList`, `PlanEditor` |
| `src/features/crop-management/components/ConversionDecisions.jsx` | `ConversionDecisions` |
| `src/features/crop-management/components/CropSettlementPayments.jsx` | `CropSettlementPayments`, `paymentLabels` |
| `src/features/crop-management/components/ConversionBoundaries.jsx` | `Boundaries` |
| `src/features/crop-management/hooks/useCropConversion.js` | `useCropConversion` |
| `src/features/crop-management/components/CropConversionSurveyEditor.jsx` | `CropConversionSurveyEditor` |
| `src/features/crop-management/components/RentalCropConversionLinks.jsx` | `RentalCropConversionLinks` |

### ElectronicRentals

`src/pages/app/ElectronicRentals.jsx` → `src/features/rentals/pages/ElectronicRentals.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/rentals/api/rentalDocuments.js` | `loadPdf` |
| `src/features/rentals/constants/electronicRental.js` | `actionButton`, `consent`, `labels`, `path`, `primaryButton`, `root` |
| `src/features/rentals/components/ContractEquipmentGroup.jsx` | `EquipmentGroup` |
| `src/features/rentals/components/ContractProgress.jsx` | `ContractProgress` |
| `src/features/rentals/components/ContractRetrieval.jsx` | `RentalRetrieval` |
| `src/features/rentals/components/TenantDetails.jsx` | `TenantDetails`, `tenantFields`, `tenantStatus` |
| `src/features/rentals/components/ElectronicRentalList.jsx` | `ElectronicRentalList` |

### ConsultationReportMap

`src/components/app/ConsultationReportMap.jsx` → `src/features/consultations/components/ConsultationReportMap.jsx`.

| Child file | Baseline/current declaration evidence |
| --- | --- |
| `src/features/consultations/utils/zoneColor.js` | `colors`, `zoneColor` |
| `src/features/consultations/hooks/useMapAddressSearch.js` | `connectionError`, `coordinatePair`, `coordinatePrefix`, `invalidLink`, `linkInput`, `linkPrefix`, `locationErrors`, `missingPin`, `noResponse`, `notFound`, `searchBusy` |
| `src/features/consultations/components/MapTool.jsx` | `MapTool` |
| `src/features/consultations/hooks/useMapAddressSearch.js` | Hook mới tách từ logic/effects inline, được map component gọi trực tiếp; không có hook cùng tên ở baseline |
| `src/features/consultations/hooks/useSurveyBoundaryLayers.js` | Hook mới tách từ logic/effects inline, được map component gọi trực tiếp; không có hook cùng tên ở baseline |
| `src/features/consultations/hooks/useSurveyDeviceMarkers.js` | Hook mới tách từ logic/effects inline, được map component gọi trực tiếp; không có hook cùng tên ở baseline |
