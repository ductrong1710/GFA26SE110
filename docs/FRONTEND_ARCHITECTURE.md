# Kiến trúc Frontend SmartFarm

## Quản lý kho và thiết bị đang cho thuê

Admin vào `/app/inventory`. Tắt **Công khai** để ngừng chào thuê mới, kể cả khi thiết bị đã được cấp cho vườn. Việc ẩn giữ nguyên các hợp đồng và serial đang sử dụng. Chọn sửa hoặc xóa khi đang công khai sẽ hiện hướng dẫn tắt công tắc.

Sau khi ẩn, chọn bút chì để sửa SKU hoặc mở **Xem chi tiết** rồi chọn **Chỉnh sửa** ở dòng serial để sửa nhà cung cấp và ghi chú. Không thay đổi cấu hình phần cứng của SKU có thiết bị đã xuất. Nút thùng rác yêu cầu xác nhận ngừng sử dụng toàn bộ SKU, giữ lịch sử kho và không giải phóng mã để dùng lại. Khi còn thiết bị đang giữ, đã xuất hoặc chờ sửa, API từ chối xóa. Hủy hộp thoại không gửi yêu cầu ghi.

Kiểm tra bằng `e2e/inventory-actions.spec.js` với API và PostgreSQL thử nghiệm riêng.

Tài liệu mô tả source tại `9762b4ffd82882aafb50aaf97a17b44469847d9e`, tiếp quản ngày 09/12/2026. Đây là cấu trúc đang triển khai; các ngoại lệ phụ thuộc được ghi riêng. [Báo cáo xác minh](archive/FRONTEND_REFACTOR_REPORT.md) phân biệt code tồn tại với bằng chứng chạy.

## Cây source và trách nhiệm

```text
src/
  main.jsx                 React root, router, locale, AuthProvider, toast
  App.jsx                  Public/protected route composition
  index.css                Global typography, tokens, Tailwind
  App.css                  Public/auth CSS entry imports
  app/
    config/                API environment, roles, permissions, navigation
    layouts/               PublicLayout, AppShell, sidebar, topbar, styles/
    providers/             Auth, Management, Operations contexts/providers
    routes/                Route table, page registry, guards, error/scroll boundary
  features/<domain>/       Business-owned source (22 domains below)
  shared/
    api/                   Axios/session/storage, adapters, resources, selectors
    components/            Cross-feature dialogs, maps, evidence, breadcrumb
    constants/             Shared labels
    hooks/                 useApiQuery
    styles/                Shared UI, management, maps
    ui/                    Reusable page/form/table primitives
    utils/                 Geometry, formatting, time, maps, toast
  assets/                  Bundled media
tests/fixtures/mock/       Isolated test fixtures
public/                    Assets addressed by public URL
```

A feature creates only the subfolders it uses: `pages`, `components`, `hooks`, `api`, `utils`, `constants`, `styles`. There is no required barrel or identical folder template. Feature ownership is a code responsibility, not a claim about a named team.

| Feature | Trách nhiệm hiện tại |
| --- | --- |
| `auth` | Đăng nhập, khôi phục/đổi mật khẩu và từ chối quyền. |
| `public` | Trang giới thiệu, thiết bị công khai và đăng ký tư vấn. |
| `dashboard` | Dashboard theo vai trò, số liệu và tổng quan FarmOwner. |
| `consultations` | Hồ sơ tư vấn, lịch khảo sát, báo cáo Farm/Zone, ranh giới, bản nháp và đề xuất. |
| `installations` | Phân công, công tác, lắp đặt, cấu hình, kiểm thử và nghiệm thu. |
| `inventory` | Danh mục/SKU, nhập kho, duyệt số lượng và cấp serial. |
| `rentals` | Hợp đồng điện tử, điều khoản, mở rộng Zone, bổ sung, gia hạn và thu hồi. |
| `payments` | Đặt cọc, thông tin PayOS và trang quay về thanh toán. |
| `farms` | Trang trại/khu vực, quyền truy cập và hồ sơ khảo sát. |
| `crop-management` | Mùa vụ, hỗ trợ cây trồng và chuyển đổi cây. Quyền lợi CropFlex hiện ở hồ sơ đã mua từ trước. |
| `devices` | Thiết bị, gateway, metadata và credential dialog. |
| `sensors` | Node, channel, cấu hình động, ngưỡng và lịch sử. |
| `missions` | Lập kế hoạch UAV/ground collection, tuyến, thực thi và theo dõi mission. |
| `monitoring` | Dữ liệu cảm biến, analytics, so sánh Zone và đồng bộ. |
| `maintenance` | Chính sách và lịch bảo trì định kỳ. |
| `service-jobs` | Công việc dịch vụ, vật tư, phương án, chuyến, báo cáo và phí. |
| `incidents` | Tiếp nhận và chi tiết sự cố thiết bị. |
| `alerts` | Trang cảnh báo. |
| `notifications` | Inbox, panel thông báo và hook truy vấn. |
| `reports` | Báo cáo tổng hợp và CSV. |
| `users` | Quản lý người dùng. |
| `settings` | Cài đặt và nội dung công khai. |

## Routing, authentication và providers

`main.jsx` creates a browser router, wraps `App` in `AuthProvider`, applies Ant Design Vietnamese locale and mounts Toastify. `App.jsx` declares public routes, password routes, PayOS return/cancel routes and the protected `/app` tree. `app/routes/appRoutes.js` holds application paths and permission requirements; `applicationPages.jsx` maps these paths to elements and handles parameterized workflow prefixes. `ProtectedRoute` checks authentication and permissions. `system/*` retains its special rental settings route.

`OperationsProvider` and `ManagementProvider` wrap the authenticated shell and delegate to their API providers. `AuthContext` exposes identity and assigned-role switching; `app/config/roles.js`, `permissions.js`, `backendPermissions.js` and `navigation.js` connect UI roles, server permissions and menu entries. Server authorization remains authoritative. Adding a route requires checking direct URLs, contextual breadcrumbs, permission guards and the role menu together.

## API và state

`shared/api/index.js` creates the common client using public Vite configuration in `app/config/api.js`. `apiClient.js` and `session.js` handle transport/session behavior; `authStorage.js` owns auth persistence. Feature API modules contain domain operations where extracted, while many existing pages/components still call `api` directly. This is not a completed per-feature service-layer migration.

`shared/hooks/useApiQuery.js` owns request-key driven query state, cancellation, reload and optional polling; it preserves the requested data snapshot and avoids polling hidden documents. Local forms use React state/ref/effect, and shared workspace state uses the existing contexts. Draft helpers are domain-owned, for example consultation `reportDraft.js`, installation `installationPlacementDraft.js` and incident `incidentDraft.js`. Keep identity, request keys, cancellation, polling cadence and draft scope stable when moving code. Fixtures under `tests/fixtures/mock` are for isolated tests, not an application fallback for API failures.

## CSS và lazy loading

Styles are imported explicitly, not CSS modules. `index.css` owns global styles; `App.css` imports public/auth style files. Shell styles live with layouts, business styles with features, and shared styles with reusable UI. Feature CSS has global cascade effects. In particular `ConsultationsPage.jsx` imports `shared/styles/management.css` before consultation detail/list CSS; preserve the established ordering and verify the scheduling dialog at 768px after changes.

`applicationPages.jsx` intentionally mixes eager and lazy pages. Dashboard, farms, consultations, installation requests/jobs, payments, maintenance and other common workflows are eager. Lazy entries include mission detail/UAV services, monitoring, reports, settings, inventory, calendar, installation admin/acceptance and rental pages. `App.jsx` provides Suspense fallbacks. Three named installation admin exports use `.then(module => ({ default: ... }))`. A lazy declaration does not guarantee full isolation when a module is also reachable through eager shared imports; bundle size remains technical debt.

## Quy tắc phụ thuộc và ngoại lệ thực tế

Prefer app composition → features → shared, with relative imports and existing explicit extensions preserved. Components use PascalCase, hooks use `use` prefixes, and domain utility/constant names use camelCase. Reuse the existing `shared/ui` and dialogs before adding another primitive. Cross-feature imports are present where workflows meet; do not silently replace those contracts during stabilization.

The source still has reverse dependencies:

| Source | Dependency / reason |
| --- | --- |
| `shared/api/adapters.js` | Mission planning and Tello helpers in `features/missions/api` |
| `shared/api/index.js` | `app/config/api.js` for Vite API configuration |
| `shared/utils/mapTiles.js` | Consultation satellite layer and zoom configuration |
| `shared/components/GoogleMapLinkInput.jsx` | Consultation `site-visit-offices.css` |
| `shared/ui/PageHeader.jsx` | App navigation and AuthContext for contextual header |

Features also use app authentication/permission contexts and import related workflow components (consultations → rentals/inventory/installations; installations → consultation verification). These are documented exceptions, not an enforced acyclic layer boundary. Avoid broad dependency or lazy-loading redesign before the demo.

## Tìm file và thêm feature

1. Find the path in `app/routes/appRoutes.js`, then its page in `applicationPages.jsx`.
2. Search by business symbol (`rg -n "OnlineConsultationReport" src`) and follow its feature imports. The complete old/new migration mapping is in the refactor report.
3. Keep a new workflow in its owning feature; create a new domain only for a distinct responsibility. Put domain calculations/queries with that feature and only genuinely shared primitives in `shared`.
4. Register the route and existing permission/navigation rules; preserve deep links, parent context and drafts. Use API-provided capability/state constraints.
5. Check the relevant Backend workflow/API documentation and perform focused unit/browser verification under AGENTS.md. Use the disposable Backend harness for real API writes; fixture results cannot establish live integration or physical device behavior.

This guide does not introduce a new workflow or change API contracts. Backend specifications remain in the Backend repository; see traceability in the report.
