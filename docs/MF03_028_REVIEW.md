# MF03-028 — Farm Owner báo lỗi và theo dõi tiến độ

Ngày: 18/11/2026. Hoàn thành trong phạm vi frontend của task 028; dừng để review trước task 029.

## Thay đổi

- DeviceIncidentsPage cho chọn thiết bị thuê hoặc báo lỗi khi chưa xác định thiết bị. Trường hợp chưa rõ thiết bị lấy đầy đủ các trang farm từ API có kiểm tra scope; gửi rentalDeviceAssignmentId=null và farmId. Nếu liên kết mission, chỉ chọn farm của mission.
- Giữ mô tả khi tải farm lỗi, khóa gửi khi dữ liệu không hợp lệ. Sau gửi thành công hiển thị xác nhận và chỉ mở form mới khi chọn Report another incident. Tải lại tiến độ không gửi lại POST.
- Tái sử dụng Idempotency-Key của API client: retry sau mất phản hồi dùng lại key của payload đang chờ. Không bổ sung dữ liệu bằng chứng vào sessionStorage.
- Chi tiết incident hiển thị thiết bị chưa xác định, trạng thái service job và đường dẫn tới job. OwnerServiceProgress hiển thị trạng thái, Technician, lịch đi/đến/kết thúc/về và trạng thái phương án.
- Owner xem lịch quay lại được phê duyệt qua JobReschedulePanel ở chế độ đọc. Quyền INCIDENTS_CREATE/VIEW và SERVICE_JOBS_VIEW/CONFIRM hiện có được tái sử dụng; không mở thêm quyền quản trị.

## File

- src/pages/app/DeviceIncidentsPage.jsx
- src/pages/app/ServiceJobsPage.jsx
- src/components/app/OwnerServiceProgress.jsx (mới)
- tests/device-incidents.test.jsx
- tests/owner-service-progress.test.jsx (mới)
- tests/api-client.test.js
- package.json: đưa test mới vào lệnh test hiện có.

## Kiểm chứng

- 18 test component pass trong device-incidents, owner-service-progress, service-jobs.
- 37 test API client và permissions pass, có retry incident sau lỗi transport dùng cùng Idempotency-Key.
- Các ca mới: farm phân trang, sự cố chưa rõ thiết bị, farm theo mission, lỗi tải farm, tiến độ chưa phân công, Owner xem lịch đã duyệt, scope bị từ chối và refresh không ghi dữ liệu.
- npm run lint: không có lỗi; còn hai cảnh báo có trước ở PaperEvidence và DataTable.
- npm run build: pass; còn cảnh báo bundle lớn hơn 500 kB.

```powershell
npx vitest run tests/device-incidents.test.jsx tests/owner-service-progress.test.jsx tests/service-jobs.test.jsx --environment jsdom --pool=vmThreads --maxWorkers=1
node --test tests/api-client.test.js tests/permissions.test.js
npm run lint
npm run build
```

## Giới hạn

- Component tests dùng API mock. Chưa chạy browser E2E hoặc full suite trong task này; chưa xác nhận toàn hệ thống không còn lỗi thực tế.
- Không sửa BE, schema hoặc database vận hành. Backend vẫn là nơi quyết định quyền farm/job và chống ghi trùng.
- UI chọn thiết bị cho Admin đối với incident chưa xác định thiết bị không được bổ sung trong task Owner này; cần đối chiếu luồng Admin khi kiểm tra end-to-end.
- Chưa triển khai thêm các quyết định Owner ở task 029; task này chỉ bổ sung tiếp nhận và theo dõi.
- Tiếp theo khi được yêu cầu: MF03-029 — Owner duyệt phí, nghiệm thu và yêu cầu làm lại.
