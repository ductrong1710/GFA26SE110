# Quyết định chờ · MF03-32 đến MF03-35

[Kế hoạch tổng và thứ tự triển khai](../MF03_IMPLEMENTATION_PLAN.md)

**Đầu ra.** Ghi rõ phần khác quy tắc đang chạy và bằng chứng cần có để đưa từng phần trở lại kế hoạch triển khai.

**Điều kiện bắt đầu.** Các phiếu này theo dõi quyết định. Ước lượng dành cho chuẩn bị bàn giao; công sức triển khai được ước lượng sau khi chốt nghiệp vụ.

## Điểm vào trong mã nguồn

- Đọc mục 16, 20 và 21 trong BE `docs/business/MF03_MAINTENANCE_REPLACEMENT_DESIGN.md` cùng `docs/business/BUSINESS_RULES.md`.
- Luồng chuẩn đã chọn là đóng sự cố thông qua Service Job. Bảng cũ có ý tưởng đóng từ xa, nằm ngoài phạm vi đã chốt.

## Task theo thứ tự thực hiện

<a id="mf03-32"></a>

### MF03-32 · Quy tắc lịch ba mốc và KTV nhận hoặc từ chối

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | Blocked | Chủ nghiệp vụ + Admin điều phối | 1–2 giờ |

**Vị trí và dữ liệu.** `ServiceJobsController`, `ServiceJobRepository`, `TechnicianCalendar`; so sánh `InstallationJobsController.assignment-response`.

**Các bước**

1. Chốt ý nghĩa đi/đến/về, khi nào giữ/nhả KTV, thời hạn phản hồi và cách chuyển job cũ đang `ASSIGNED`.
2. Chốt hiệu lực từ chối theo job, lý do và hành vi hai Admin cùng mời hoặc KTV phản hồi sau đổi revision.

**Nghiệm thu.** Có bảng chuyển trạng thái, quyền, điều kiện thời gian, lời nhắn khi lỗi và quyết định sửa rule có dấu vết.

**Kiểm thử hoặc bằng chứng.** Bộ ca yêu cầu: đi ≤ đến ≤ về, nhả lịch, không mời lại trong cùng job, vẫn nhận job khác và không xung đột lịch lắp.

<a id="mf03-33"></a>

### MF03-33 · Quyền về phí, Owner trả nghiệm thu và chứng từ điện tử

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | Blocked | Chủ nghiệp vụ + phụ trách hợp đồng | 1–2 giờ |

**Vị trí và dữ liệu.** `ServicePlan`, `ServiceReportRepository.DecideAsync`; hiện có giá snapshot, chữ ký, Owner xác nhận rồi Admin duyệt/trả.

**Các bước**

1. Chốt thẩm quyền báo giá/thu ngoài hệ thống, bồi thường, thời điểm đồng ý theo phiên bản; quy trình xử lý khi Owner từ chối.
2. Chốt chuyển tiếp hợp đồng và báo cáo giấy dở dang, quyền ủy quyền, hiệu lực của phản ánh và điều kiện nộp lại.

**Nghiệm thu.** Có ma trận actor × loại hợp đồng × phiên bản và ví dụ quyết định. Không đưa thanh toán online vào MF03.

**Kiểm thử hoặc bằng chứng.** Ca nghiệm thu yêu cầu: chủ khác từ chối, quote đã sửa sau đồng ý, report cũ, admin duyệt trước thời điểm và hồ sơ đang xử lý lúc chuyển tiếp.

<a id="mf03-34"></a>

### MF03-34 · Thay serial điện tử và truy vết dữ liệu

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P1 | Blocked | MF01 + MF02 + chủ nghiệp vụ | 2–4 giờ |

**Vị trí và dữ liệu.** `ServiceReplacementRepository`, entitlement MF01, mapping/ACK và Mission của MF02.

**Các bước**

1. Chốt lúc tháo/lắp vật lý, lúc đổi quyền, điều kiện test theo SKU và xử lý khi lắp xong nhưng chưa nghiệm thu.
2. Chốt cách giữ serial, snapshot giá/kỳ hạn, số đo cũ, dữ liệu offline qua mốc đổi và xử lý khi test thất bại.

**Nghiệm thu.** Có biên bản mốc hiệu lực, bộ dữ liệu serial cũ/mới và tiêu chí đo đạt; đủ thẩm quyền cho thay thiết bị điện tử.

**Kiểm thử hoặc bằng chứng.** Cần ca ACK, dữ liệu muộn, rollback mapping, tranh serial và bằng chứng thiết bị thật. Giữ `UNVERIFIED` cho phần chưa thử.

<a id="mf03-35"></a>

### MF03-35 · Chuyến bổ sung dịch vụ, hoàn kho ngoại lệ và phạm vi vật tư

| Loại | Ưu tiên | Trạng thái | Phụ thuộc | Ước lượng |
|---|---|---|---|---|
| Integration | P2 | Blocked | Chủ nghiệp vụ + phụ trách kho | 1–3 giờ |

**Vị trí và dữ liệu.** Đặc tả MF03 các mục chuyến bổ sung, thực thu và hoàn kho. Đối chiếu `StockMovement` và bàn giao của MF01.

**Các bước**

1. Chốt ai xác nhận thực thu, thời điểm về HQ, quyền xử lý serial mất/hỏng, điều kiện trở lại khả dụng và cách theo dõi phần còn thiếu.
2. Chốt vật tư không có nguồn tồn theo serial, thiết bị mượn, khác SKU và bồi thường; xác định khi nào phải điều chỉnh phương án/hợp đồng.

**Nghiệm thu.** Mỗi trường hợp có người chịu trách nhiệm, điểm tích hợp, dữ liệu tác động, bước tiếp và bằng chứng nghiệm thu.

**Kiểm thử hoặc bằng chứng.** Đối chiếu ví dụ manifest thiếu serial, trả trễ, chờ sửa, không có spare và hạng mục còn mở sau chuyến.

## Bàn giao

Khi chủ nghiệp vụ chốt một quyết định, cập nhật đặc tả Backend, thêm task có phạm vi rõ và kiểm hồi quy tương thích trước khi triển khai.

