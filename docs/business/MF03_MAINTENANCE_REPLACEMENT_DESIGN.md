# MF03 · Thiết kế bảo trì, sửa chữa và thay thế thiết bị SmartFarm

## 1. Mục đích và phạm vi MF03

Đặc tả này hướng dẫn triển khai báo sự cố, điều phối KTV, sửa tại chỗ, thay serial cùng SKU, nghiệm thu điện tử và đối chiếu thiết bị tại trụ sở (HQ). Áp dụng cho thiết bị đang phục vụ hợp đồng điện tử MF01, gồm SensorNode, Sensor Gateway, UAV Gateway và UAV. Hồ sơ giấy hiện hữu tiếp tục theo quy tắc legacy ở mục 16. Bảo trì định kỳ hiện có là nguồn công việc riêng. Tài liệu tập trung vào sự cố do FarmOwner báo và những cơ chế dùng chung khi thực hiện công việc bảo trì tại Farm.

Đọc trạng thái triển khai theo từng nhóm ở mục 4. `IMPLEMENTED / TESTED` chỉ áp dụng cho hành vi cụ thể có code và bằng chứng được dẫn. `IMPLEMENTED / UNTESTED` là hành vi tìm thấy trong code nhưng chưa có bằng chứng kiểm thử xác định được. `PARTIALLY_IMPLEMENTED` là nhóm đã có một phần luồng. `DESIGNED / PENDING` là thiết kế chờ triển khai. `LEGACY / NEEDS_INTEGRATION` là hành vi hiện hữu cần tương thích hoặc điều chỉnh khi nối với MF01 điện tử. `BLOCKED_BY_BUSINESS_DECISION` là phần phụ thuộc vào quyết định ở mục 21. Firmware, thiết bị thật và bay thực địa của luồng MF03 mới là `UNVERIFIED`.

Căn cứ audit là working tree Backend tại `2d936f6` và Frontend tại `d5a2271`, gồm các thay đổi đã có trong hai checkout tại thời điểm đọc ngày 07/12/2026. Dẫn chứng kiểm thử là các ca hiện hữu và bằng chứng đã ghi trong tài liệu dự án. Lượt lập đặc tả kiểm tra tài liệu, không chạy bộ kiểm thử ứng dụng. [MF01, bằng chứng B9.4.3–B9.4.4](MF01_BUSINESS_WORKFLOWS.md#kiem-chung-b943-b944)

## 2. Các vai trò và phân quyền

- **FarmOwner** có quyền hiện hành trên Farm được báo sự cố, đọc hồ sơ của mình và theo dõi xử lý. Chủ hợp đồng hoặc người có thẩm quyền nghiệm thu theo mục 21 xác nhận hoặc phản ánh về đúng phiên bản báo cáo. Backend xác minh lại vai trò, phạm vi Farm và tư cách người quyết định ở từng thao tác. Giữ ràng buộc chủ hợp đồng hiện có cho nghiệm thu hợp đồng điện tử trong phạm vi đã xác định.
- **Admin (`FarmAdministrator`)** tiếp nhận, xác định phạm vi và ảnh hưởng, giao KTV, duyệt số lượng, duyệt xuất serial, điều phối chuyến bổ sung, xử lý phản ánh và duyệt hoặc trả báo cáo. Quyết định và lý do được lưu cùng tác nhân và thời điểm. Admin hoặc người nhận kho có quyền tương ứng xác nhận giao nhận và kiểm tra chất lượng theo cơ chế kho hiện có.
- **KTV (`Technician`)** thao tác trên công việc và chuyến được giao. KTV chẩn đoán, đề xuất vật tư, nhận serial được duyệt, sửa/thay, kiểm thử, nộp báo cáo, xác nhận về HQ và kê thiết bị thực thu. Quyền theo công việc chỉ mở dữ liệu cần thực hiện công việc đó.
- **AE (`FarmEngineer`)** tham gia khi Admin chuyển vụ việc cần tư vấn kỹ thuật hoặc điều chỉnh phương án thuê. Luồng sửa thông thường chạy với FarmOwner, Admin và KTV. Quyền duyệt kho, quyết định nghiệm thu và thao tác thực địa vẫn thuộc vai trò tương ứng.
- **Thiết bị MF02** dùng định danh và credential của Gateway. API thiết bị kiểm Gateway, phạm vi, Mission hoặc lượt test, cấu hình được phép và thời điểm hiệu lực. `user_farms` kiểm quyền của người dùng. Thiết bị dùng quy tắc xác thực riêng.

Phạm vi Backend hiện tại thể hiện ở `DeviceIncidentRepository.ScopeAsync`, `ServiceJobRepository.ScopeAsync` và `ServiceReportRepository.DecideAsync`. [Sự cố](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs#L12-L39) · [Công việc](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L12-L24) · [Quyết định](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L48-L77) · [Quy tắc thiết bị MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md#đăng-ký-thiết-bị-collection-targets-và-quyền-mission)

## 3. Quan hệ với MF01/MF02

- **MF01** sở hữu hợp đồng điện tử, kỳ hạn Farm/Zone, phương án thuê và các liên kết serial. Dùng lại một lịch thực địa, kế hoạch HQ–Farm, lịch sử chuyến, hai lần duyệt kho, ledger kho và mẫu dữ liệu nghiệm thu theo phiên bản. MF03 dùng thứ tự Owner xác nhận rồi Admin duyệt. Repository nghiệm thu lắp đặt duyệt Admin trước khi mời Owner và có hiệu ứng thanh toán, kích hoạt riêng của MF01. Tái sử dụng các cơ chế phù hợp ở Application, giữ các hiệu ứng MF01 trong nghiệp vụ lắp đặt. [MF01 UC-013](MF01_BUSINESS_WORKFLOWS.md#uc-013) · [UC-014](MF01_BUSINESS_WORKFLOWS.md#uc-014) · [UC-019](MF01_BUSINESS_WORKFLOWS.md#uc-019) · [UC-020](MF01_BUSINESS_WORKFLOWS.md#uc-020) · [UC-028](MF01_BUSINESS_WORKFLOWS.md#uc-028)
- **MF02** sở hữu định danh vận hành, ACK cấu hình, đăng ký Sensor Gateway, cho phép tạo target, Mission, flight reservation, telemetry và sync. MF03 cấp ngữ cảnh công tác và phạm vi kiểm thử. Khi thay thiết bị, phối hợp MF02 cập nhật liên kết vật lý có thời điểm hiệu lực, giữ dữ liệu theo định danh gốc. Quyền Farm/Zone và quyền từng thiết bị được đánh giá riêng với tình trạng có dữ liệu. Các Mission và Zone khỏe tiếp tục theo điều kiện hiện hành. Một sự cố không kích hoạt hủy hợp đồng, khóa Zone hay dừng toàn bộ Mission. [MF02](MF02.md) · [Handover MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md) · [Quy tắc hệ thống](BUSINESS_RULES.md)
- **Quyền vận hành khi có lỗi.** Dùng `IRentalEntitlementService` cho từng resource, thời điểm và phạm vi. Nếu Zone còn quyền, giao diện hiển thị mất dữ liệu, dữ liệu bất thường hoặc thiết bị lỗi theo bằng chứng. Thu thập mới từ thiết bị lỗi tuân theo tình trạng resource và ràng buộc Gateway hiện hành. Khi hết kỳ thuê thực sự, áp dụng quy tắc MF01 về thu mới và thu hồi, vẫn giữ lịch sử, đường xử lý an toàn của chuyến đang chạy và số đo offline hợp lệ theo chính sách MF02. [Quy tắc quyền thuê](../../src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs#L74-L110) · [Nguồn dữ liệu quyền](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs#L12-L166) · [MF01 UC-022](MF01_BUSINESS_WORKFLOWS.md#uc-022)

## 4. Danh sách nghiệp vụ MF03

- **MF03-UC-01 · Báo sự cố từ serial điện tử hoặc triệu chứng** — `PARTIALLY_IMPLEMENTED`. Chủ vườn có thể ghi triệu chứng và gửi lại báo cáo trên cùng form khi báo theo Farm, assignment giấy hoặc serial điện tử. Admin xem thông tin đã tiếp nhận. Điều phối điện tử sau tiếp nhận còn `PENDING`. [Luồng nhập và gửi lại MF03-06](#mf03-06)
- **MF03-UC-02 · Tiếp nhận, lập lịch và giao KTV** — `PARTIALLY_IMPLEMENTED`. Job và kiểm chồng lịch đã có. Cần dùng chung kế hoạch chuyến, quy tắc một công tác/ngày, kiểm giờ chuẩn bị, mốc thực tế, qua đêm và điều phối chuyến bổ sung.
- **MF03-UC-03 · Duyệt lượng và xuất serial** — `IMPLEMENTED` trên Backend từ duyệt lượng, giữ tồn chung với MF01 đến khai, trả và duyệt xuất serial. [Duyệt lượng](#mf03-18) · [Xuất serial](#mf03-19)
- **MF03-UC-04 · Chẩn đoán và sửa giữ serial** — `IMPLEMENTED / TESTED` cho ca sửa tại chỗ trên hợp đồng điện tử qua luồng hiện hữu có giấy. Chẩn đoán nhiều hạng mục và luồng sửa, test, báo cáo không giấy thuộc thiết kế này.
- **MF03-UC-05 · Thay serial cùng SKU** — `IMPLEMENTED / TESTED` cho hợp đồng điện tử theo [MF03-34](#mf03-34). Nhánh thay theo loại thiết bị trên hợp đồng giấy là `LEGACY / NEEDS_INTEGRATION` và có ca kiểm thử riêng.
- **MF03-UC-06 · Kiểm thử kết nối, dữ liệu và UAV** — `PARTIALLY_IMPLEMENTED`. Báo cáo hiện có hai cờ KTV nhập. Test có snapshot, lịch sử, ACK và cơ chế giữ lịch bay đã có ở MF01/MF02. MF03-34 cấp quyền kiểm theo công việc, đối chiếu serial, cấu hình và kết quả MF02. SKU thiếu phép kiểm dùng biên bản thực địa. Phần cứng thật còn `UNVERIFIED`.
- **MF03-UC-07 · Ghi việc chưa đạt và lập chuyến bổ sung** — `DESIGNED / PENDING`. Giữ sự cố mở, kết thúc chuyến thực tế, tiếp tục cùng hồ sơ.
- **MF03-UC-08 · Báo cáo có phiên bản và nghiệm thu điện tử** — `PARTIALLY_IMPLEMENTED`. Có phiên bản, `confirm-operation`, `approve` và `return`, đã có ca tích hợp cho hành vi hiện hữu. Phản ánh từ Owner, vòng nghiệm thu điện tử và chặn báo cáo thành công khi thiếu bằng chứng đang chờ triển khai.
- **MF03-UC-09 · Về HQ, nhận lại thiết bị và hoàn kho** — `DESIGNED / PENDING` cho MF03. Dùng quy tắc manifest, thực thu và `StockMovement` MF01.
- **MF03-UC-10 · Duy trì quyền và truy vết dữ liệu MF02** — `PARTIALLY_IMPLEMENTED`. Quyền Farm/Zone và lịch sử có ca tích hợp riêng. MF03-34 đã kiểm quyền tại mốc chuyển, ACK của gateway và nguồn của mẫu đến muộn trên API/DB tạm. Firmware tại Farm còn `UNVERIFIED`.
- **MF03-UC-11 · Tính phí ngoài phạm vi, bảo hành, bồi thường và đổi SKU** — `BLOCKED_BY_BUSINESS_DECISION`. Ca sửa lỗi thuộc phạm vi này không thu phí đi lại. Thay cùng SKU trong phạm vi được duyệt không tạo khoản thuê mới. Xem mục 21 cho các tình huống cần quyết định.

Mục 15–16 dẫn file, method, dòng và ca kiểm thử cho từng khả năng đã có.

## 5. Luồng tổng quát

```mermaid
flowchart TD
    A["FarmOwner báo sự cố theo Farm, Zone hoặc serial"] --> B["Admin tiếp nhận, xác định ảnh hưởng và giao KTV"]
    B --> C{"Có nhu cầu thiết bị hoặc vật tư?"}
    C -- "Có" --> D["Duyệt số lượng, đến mốc nhận, duyệt xuất serial"]
    D --> E["KTV đi Farm, chẩn đoán và thực hiện"]
    C -- "Không" --> E
    E --> F{"Kết quả đạt cho cả phạm vi?"}
    F -- "Chưa, còn xử lý được" --> E
    F -- "Chưa, phải kết thúc lượt" --> G["Ghi tiến độ và đề xuất chuyến bổ sung"]
    F -- "Đạt" --> H["Nộp báo cáo và mở vòng nghiệm thu"]
    G --> I["KTV xác nhận về HQ và đối chiếu thực thu"]
    H --> I
    H --> J["FarmOwner xem đúng phiên bản báo cáo"]
    J --> K{"FarmOwner xác nhận?"}
    K -- "Có" --> L{"Admin duyệt?"}
    K -- "Phản ánh" --> M["Mở xử lý lại, giữ lịch sử và mapping vật lý đúng thực tế"]
    L -- "Trả báo cáo" --> M
    L -- "Duyệt" --> N["Chốt hồ sơ sự cố và lịch sử serial"]
    I --> P{"Cần chuyến bổ sung?"}
    P -- "Có, sau khi chuyến trước đã về" --> B
    P -- "Không" --> Q["Chuyến đã về, theo dõi thiết bị thiếu nếu có"]
    M -- "Sửa hồ sơ hoặc xử lý từ xa được phép" --> F
    M -- "Cần quay lại Farm" --> P
```

Sự cố, chuyến, vòng nghiệm thu và kho có vòng đời riêng. Chuyến có thể về HQ trong khi Owner/Admin đang xem báo cáo. Admin chỉ xác nhận lịch chuyến bổ sung khi chuyến trước đã về. Thời điểm thu hồi vật lý và nhận kho đi theo thực tế. Duyệt hồ sơ chỉ chốt kết quả nghiệp vụ.

## 6. Luồng chi tiết theo từng tác nhân

### 6.1. FarmOwner báo và theo dõi

1. Mở báo sự cố từ Farm, Zone, thiết bị thuê hoặc Mission. Chọn Farm thuộc quyền. Chọn Zone thuộc Farm nếu sự cố ở cấp Zone. Với thiết bị dùng chung như UAV/UAV Gateway, lấy phạm vi thiết bị từ Backend. Zone bị ảnh hưởng, nếu có, là thông tin triệu chứng riêng.
2. Nếu biết thiết bị, chọn serial từ danh mục theo hợp đồng đủ điều kiện, xem tên, SKU, trạng thái và vị trí. Nếu chưa biết, chọn “Chưa xác định thiết bị”, gửi theo Farm hoặc Zone. Ghi mô tả bắt buộc tối đa 4.000 ký tự, thời điểm phát hiện nếu biết, loại hiện tượng như mất dữ liệu/dữ liệu bất thường/lỗi vận hành và ảnh tùy chọn. `reportedAt` do server ghi. `detectedAt` là thông tin người báo cung cấp, có thể để trống. Kiểm múi giờ và từ chối thời điểm phát hiện nằm trong tương lai.
3. Nếu đính kèm Mission, Backend kiểm người lập và Farm. Với serial đã chọn kiểm thêm Mission sử dụng đúng thiết bị. Nếu chưa có serial, cho phép liên kết Mission hợp lệ để điều tra. Lưu sự cố `OPEN`, gửi thông báo Admin và trả mã hồ sơ. Ảnh dùng validator ảnh hiện có, hiển thị qua quyền hồ sơ.
4. FarmOwner theo dõi lịch hẹn, việc đã xử lý, việc còn lỗi và các vòng nghiệm thu. Nếu gửi lỗi xác thực hoặc serial vừa thay, giữ bản nháp và tải lại danh mục. Nếu mất quyền Farm, khóa thao tác theo quyền vừa kiểm tra.

**MF03-02 · Báo theo Farm trên form hiện hành — `IMPLEMENTED`.** Tiền điều kiện là FarmOwner đang hoạt động, còn quyền ở Farm đang hoạt động. Danh sách hợp đồng có thể rỗng.

1. Chủ vườn mở Sự cố thiết bị, chọn “Chưa xác định thiết bị”. Form tải các trang của `GET /api/farms` và cho chọn Farm đang hoạt động. Nếu mở từ Mission, form tự chọn và khóa Farm của Mission sau khi đối chiếu danh sách thuộc quyền.
2. Chủ vườn nhập mô tả có nội dung, tối đa 4.000 ký tự, có thể thêm tối đa 5 ảnh PNG/JPEG, mỗi ảnh tối đa 2 MiB. Đổi cách báo sẽ xóa lựa chọn Farm, hợp đồng và thiết bị, giữ mô tả và ảnh đang nhập.
3. Form gửi `farmId`, mô tả đã bỏ khoảng trắng đầu cuối, ảnh và `missionId` nếu có. Backend kiểm lại quyền và người lập Mission, ghi sự cố `OPEN` cùng thông báo Admin trong một giao dịch. Chủ vườn thấy mã hồ sơ. Admin mở hồ sơ trong danh sách, xem mô tả, ảnh và nhãn “Chưa xác định thiết bị”.

| Ngoại lệ | Thông báo và bước xử lý | Tác động dữ liệu |
|---|---|---|
| Danh mục Farm lỗi hoặc rỗng | “Không tải được danh sách nông trại.” cho phép chủ vườn chọn “Thử lại”. Khi danh mục rỗng, “Bạn chưa có nông trại đang hoạt động để báo sự cố.” Chủ vườn kiểm tra quyền với Admin. | Khóa gửi, giữ nội dung trên form. |
| Mission sai ID, không đọc được hoặc Farm không đủ điều kiện | Form báo “Nhiệm vụ liên kết không hợp lệ.”, “Không tải được nhiệm vụ liên kết.” hoặc “Nông trại của nhiệm vụ không đủ điều kiện báo sự cố.” Chủ vườn thử tải lại hoặc mở từ đúng Mission. | Khóa gửi và không tạo hồ sơ. |
| Mô tả chỉ có khoảng trắng | “Hãy nhập mô tả sự cố.” Chủ vườn sửa mô tả rồi gửi. | Chặn tại form. |
| Quyền bị thu hồi trước lúc gửi | “Bạn không có quyền báo sự cố tại nông trại này.” Form tải lại danh mục để chủ vườn chọn Farm đủ quyền. | Backend từ chối, giữ mô tả và ảnh trên form. |
| Backend từ chối Farm hoặc Mission, hoặc gửi lỗi mạng | Khi dữ liệu không hợp lệ, chủ vườn kiểm tra Farm, Mission và nội dung theo thông báo. Nếu mất kết nối, kiểm tra danh sách hồ sơ trước khi gửi lại. | Lỗi nghiệp vụ không tạo hồ sơ. Mất phản hồi có thể xảy ra sau khi ghi. Khóa chống trùng thuộc MF03-05. |

**Bằng chứng MF03-02 · TESTED ngày 08/12/2026.** FE `tests/device-incidents.test.jsx` đạt 17/17 ca với API fixture, gồm Mission và đổi nguồn thiết bị. FE `e2e/farm-incident.spec.js` đạt 1/1 trên Edge 1440/768/390 px, API thật, PostgreSQL tạm và SMTP loopback. Chủ vườn không có hợp đồng nhận mã sau POST 201, Admin đọc cùng hồ sơ `OPEN` và ảnh. Thu hồi membership sau khi mở form khiến yêu cầu tiếp theo bị từ chối và số hồ sơ vẫn là ba. Riêng lỗi tải danh mục 503 dùng phản hồi mô phỏng. Chưa kiểm Mission qua Edge trong bước này.

**MF03-03 · Lưu triệu chứng và khóa gửi ở tầng dữ liệu — `IMPLEMENTED`.** Schema cho phép lưu Zone nơi chủ vườn quan sát triệu chứng, thời điểm phát hiện, mã triệu chứng và mô tả tác động. Zone quan sát độc lập với Zone lắp đặt. Hồ sơ cũ giữ nguyên nguồn thiết bị và để trống sáu trường mới. Khóa gửi có phạm vi từng người báo, kèm cột lưu dấu nhận diện nội dung. [Schema và migration](../architecture/DATABASE.md#mf03-incident-intake-metadata)

**Kiểm chứng schema · `TESTED` ngày 08/12/2026.** PostgreSQL 18.6 tạm giữ đủ ba nguồn hồ sơ sau nâng cấp, chặn trùng khóa của cùng người, cho hai người dùng cùng khóa và cho phép nhiều hàng không có khóa. Thử xóa Zone đang được tham chiếu hoặc hạ schema sau khi có metadata đều bị từ chối. Ca hồi quy API sự cố hiện hành đạt trên cùng lượt harness. [Kiểm thử migration](../../tests/FarmMonitoring.IntegrationTests/Maintenance/IncidentIntakeMigrationTests.cs)

<a id="mf03-04"></a>

#### MF03-04 · Lưu và đọc triệu chứng qua API · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** FarmOwner còn quyền báo theo một trong ba nguồn tại mục 6.1. Admin có quyền đọc toàn bộ hồ sơ. Chủ vườn đọc hồ sơ do mình lập khi còn quyền tại Farm.

1. Chủ vườn gửi mô tả bắt buộc, tối đa 4.000 ký tự. Có thể bổ sung Zone quan sát, thời điểm phát hiện có múi giờ, mã triệu chứng và tác động tối đa 1.000 ký tự. Bốn trường đều có thể bỏ qua. Mã tương ứng với mất dữ liệu (`DATA_LOSS`), dữ liệu bất thường (`ABNORMAL_DATA`), lỗi vận hành (`OPERATIONAL_ERROR`) và khác (`OTHER`).
2. Backend xác định Farm từ quyền trên hợp đồng/serial, assignment giấy hoặc Farm được chọn. Nếu có Mission, kiểm người lập, Farm và thiết bị đã xác định. Nếu có Zone quan sát, kiểm Zone thuộc Farm của sự cố. `zoneId` trên nhánh điện tử vẫn được đối chiếu riêng với vị trí lắp.
3. Backend lưu thời điểm phát hiện theo UTC, ghi `reportedAt` bằng đồng hồ server, cắt khoảng trắng hai đầu phần tác động và lưu nội dung toàn khoảng trắng thành null. Hồ sơ `OPEN` và thông báo Admin được ghi trong cùng giao dịch. Chủ vườn nhận `201` kèm chi tiết. Khi mở lại hồ sơ, người có quyền nhận lại bốn trường qua `GET /api/device-incidents/{id}`.

| Tình huống | Phản hồi và cách tiếp tục |
|---|---|
| Zone quan sát không dương hoặc mã triệu chứng ngoài danh mục | `400` kèm lỗi trường “Mã khu vực quan sát phải là số dương.” hoặc “Mã triệu chứng không hợp lệ.” Chủ vườn sửa trường tương ứng hoặc bỏ trống rồi gửi lại. |
| Zone quan sát không tồn tại hoặc thuộc Farm khác | `422` “Khu vực quan sát phải thuộc nông trại của sự cố.” Chủ vườn chọn lại Zone của Farm đang báo, kể cả khi có quyền trên cả hai Farm. |
| Thời điểm phát hiện sai định dạng, thiếu múi giờ hoặc ở tương lai | `400`. Lỗi đọc JSON trả “Giá trị trong yêu cầu chưa hợp lệ.” tại trường liên quan. Thời điểm tương lai trả “Thời điểm phát hiện không được ở tương lai.” Chủ vườn sửa giờ, thêm `Z` hoặc `±HH:mm`, hoặc bỏ trống. |
| Tác động dài quá giới hạn, mô tả trống/quá dài hoặc ảnh sai | `400` kèm lỗi trường. Với tác động, thông báo là “Mô tả tác động tối đa 1.000 ký tự.” Chủ vườn sửa nội dung hoặc thay ảnh rồi gửi lại. |
| Mission sai người lập, sai Farm hoặc sai thiết bị | `422`. Nhánh theo Farm trả “Nhiệm vụ phải thuộc nông trại này.” Nhánh có thiết bị yêu cầu nhiệm vụ cùng nông trại và dùng đúng thiết bị. Chủ vườn chọn Mission hợp lệ hoặc bỏ liên kết. |
| Chủ vườn khác hoặc người báo đã mất quyền Farm mở hồ sơ | `403`. Người xem quay về danh sách thuộc quyền. Admin có thể tiếp tục xử lý hồ sơ đã lưu. |

Yêu cầu tạo bị từ chối trong các trường hợp trên không ghi sự cố hoặc thông báo. Hợp đồng cụ thể và ví dụ JSON nằm trong [API tiếp nhận](../api/API.md#optional-observations-on-incident-intake-and-detail).

**Bằng chứng MF03-04 · `TESTED` ngày 08/12/2026.** 13/13 ca unit đạt, gồm giới hạn độ dài, danh mục mã và thời điểm đúng bằng đồng hồ server. 4/4 ca tích hợp đạt trên PostgreSQL tạm với TestMailbox. POST và GET trả cùng triệu chứng cho cả ba nguồn. UAV offline cấp Farm báo được tại Zone B. Mission của chủ vườn khác cùng Farm và Zone ngoài Farm bị từ chối. Chủ vườn khác cùng Farm và người báo mất membership đều nhận `403` khi đọc. Ca hồi quy bao phủ payload cũ và vòng xử lý sự cố. [Unit tests](../../tests/FarmMonitoring.UnitTests/Maintenance/DeviceIncidentTests.cs) · [Integration tests](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs)

<a id="mf03-05"></a>

#### MF03-05 · Chủ vườn gửi lại báo cáo sau khi mất phản hồi · `IMPLEMENTED`

**Tác nhân và điều kiện.** FarmOwner gửi báo cáo hợp lệ qua API theo một trong ba nguồn ở MF03-04. Client có thể tạo `clientRequestId` riêng cho mỗi báo cáo. Nếu truyền khóa, chuỗi phải có nội dung, tối đa 100 ký tự trước khi bỏ khoảng trắng hai đầu và không chứa ký tự điều khiển. Khóa phân biệt chữ hoa/thường và thuộc từng người báo.

1. Backend kiểm dữ liệu, ảnh và quyền báo tại thời điểm xử lý. Lần đầu, hệ thống ghi sự cố, ảnh, khóa, dấu SHA-256 của nội dung chuẩn hóa và bộ thông báo tới Admin trong một giao dịch. Client nhận `201` cùng mã hồ sơ.
2. Khi mất phản hồi, client gửi lại cùng khóa và nội dung. Backend kiểm lại quyền Farm và nguồn thiết bị, đối chiếu Mission và Zone nếu có. Nếu nội dung khớp, chủ vườn nhận `200` với hồ sơ hiện tại, cùng mã và thời điểm tiếp nhận ban đầu. Hai yêu cầu đồng thời cũng chỉ ghi một sự cố và một bộ thông báo.
3. Nếu chủ vườn muốn gửi một báo cáo riêng sau khi sửa nội dung, client cấp khóa mới. Hai chủ vườn có thể dùng cùng chuỗi khóa cho hai hồ sơ độc lập. Khi bỏ khóa hoặc gửi null, mỗi lần gửi hợp lệ tạo một hồ sơ.

| Ngoại lệ | Thông báo, tác động và bước tiếp theo |
|---|---|
| Khóa rỗng, quá dài hoặc có ký tự điều khiển | `400` với lỗi trường `ClientRequestId`. Client sửa khóa rồi gửi lại. Yêu cầu bị từ chối không giữ chỗ khóa, không lưu ảnh, hồ sơ hay thông báo. |
| Cùng người báo, cùng khóa, khác nội dung hợp lệ | `409` “Khóa gửi đã được dùng cho nội dung báo sự cố khác.” Hồ sơ gốc giữ nguyên. Chủ vườn đối chiếu hồ sơ đã gửi trước khi chọn gửi báo cáo riêng bằng khóa mới. |
| Mất quyền Farm hoặc nguồn thuê hết điều kiện | API trả lỗi quyền hoặc nghiệp vụ hiện hành, gồm `403` khi mất membership và `422` khi assignment giấy đã trả. Yêu cầu không trả chi tiết hồ sơ hay tạo thông báo. Chủ vườn tải lại phạm vi còn quyền. |

Form sử dụng khóa gửi theo quy trình MF03-06 bên dưới. [Hợp đồng gửi lại](../api/API.md#retrying-an-incident-report)

**Kiểm chứng MF03-05 · `TESTED` ngày 08/12/2026.** 14/14 ca unit và 7/7 ca tích hợp đạt trên nhóm kiểm thử tiếp nhận. Hai session PostgreSQL độc lập cùng chờ khóa trước khi được cho ghi. Cùng khóa và ảnh tương đương trả `201/200`, cùng khóa với ảnh khác trả `201/409`. Cả hai trường hợp chỉ có một hàng sự cố, một ảnh và một thông báo mỗi kênh WEB/EMAIL cho từng Admin hoạt động. Ca mô phỏng mất phản hồi bỏ nội dung phản hồi đầu và lấy đúng ID khi gửi lại. Các ca còn lại kiểm khóa của hai người báo, ba nguồn báo, thay đổi Mission, thiết bị đã trả, mất quyền Farm và client cũ. API chạy với PostgreSQL tạm và TestMailbox. [Kiểm thử gửi lại](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.Retries.cs) · [Kiểm thử phạm vi](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs)

<a id="mf03-06"></a>

#### MF03-06 · Chủ vườn nhập triệu chứng và nhận biên nhận · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** FarmOwner còn quyền trên nguồn báo đã chọn. Nếu mở từ Mission, nhiệm vụ phải đủ điều kiện ở MF03-04. Chủ vườn và Admin có quyền đọc hồ sơ theo phạm vi hiện hành.

1. Chủ vườn chọn Farm nếu chưa xác định thiết bị, hoặc chọn hợp đồng và thiết bị. Form lấy danh mục Zone theo Farm đã xác định từ lựa chọn hoặc từ chi tiết hợp đồng. Đổi nguồn, Farm, hợp đồng hoặc thiết bị sẽ xóa Zone đã chọn. Nếu Farm chưa có Zone, chủ vườn vẫn có thể báo ở cấp Farm.
2. Nhập mô tả có nội dung, tối đa 4.000 ký tự. Có thể chọn Zone quan sát, một trong bốn loại ở MF03-04, nhập thời điểm phát hiện theo giờ Việt Nam đến phút và tác động tối đa 1.000 ký tự. Có thể kèm tối đa 5 ảnh JPEG/PNG, mỗi ảnh tối đa 2 MiB. Form chuyển giờ phát hiện sang UTC và chờ đọc xong ảnh trước khi cho gửi.
3. Chủ vườn bấm gửi. Form cấp khóa cho nội dung đã chuẩn hóa và các ảnh theo thứ tự. Khi tạo thành công, API trả `201` cùng hồ sơ `OPEN`. Form hiện biên nhận có mã hồ sơ, làm mới danh sách và xóa mô tả, triệu chứng, ảnh, khóa vừa gửi.
4. Admin mở đúng mã từ danh sách. Chi tiết hiển thị mã Zone quan sát, loại triệu chứng, thời điểm theo giờ Việt Nam và tác động nếu người báo đã nhập. Tên Zone có trong danh mục lựa chọn, còn API chi tiết trả mã Zone. Vị trí lắp của thiết bị vẫn lấy từ hồ sơ lắp đặt.

| Tình huống | Thông báo, tác động dữ liệu và cách tiếp tục |
|---|---|
| Mô tả toàn khoảng trắng hoặc thời điểm ở tương lai | Form báo “Hãy nhập mô tả sự cố.” hoặc “Hãy nhập thời điểm phát hiện hợp lệ, không ở tương lai.” Yêu cầu chưa được gửi. Chủ vườn sửa trường rồi gửi. |
| Danh mục Zone lỗi hoặc Zone đã chọn biến mất | Khi tải lỗi, form báo “Không tải được danh sách khu vực.” và cho thử lại. Nếu bị từ chối quyền, form báo “Bạn không còn quyền xem khu vực của nông trại này.” và khóa gửi. Zone biến mất hiện “Khu vực đã chọn cần xác minh lại”. Form giữ bản nhập và chặn gửi với Zone này cho tới khi chủ vườn chọn lại hoặc bỏ chọn. |
| API từ chối dữ liệu hoặc nguồn báo | Với `400`, form hiện thông báo trường khi API cung cấp. Với `403`, form báo thiếu quyền theo Farm hoặc hợp đồng. Với `404/422`, form yêu cầu kiểm tra lại nguồn và nội dung. Ba trường hợp sau tải lại danh mục liên quan và Mission nếu có. Yêu cầu bị từ chối không tạo hồ sơ. Chủ vườn sửa theo thông báo hoặc chọn nguồn còn quyền. |
| Mất phản hồi | “Chưa xác nhận được kết quả gửi. Hãy thử lại với cùng nội dung.” Hồ sơ có thể đã được ghi. Chủ vườn giữ form đang mở và bấm gửi lại với cùng nội dung, ảnh và khóa. Nếu đã ghi và còn quyền, API trả `200` cùng mã, chỉ có một hồ sơ và một bộ thông báo. |
| Cùng khóa nhưng khác nội dung (`409`) | Form yêu cầu đối chiếu danh sách sự cố, giữ bản nhập và hồ sơ gốc. Sau khi đối chiếu, nếu cần báo riêng, chủ vườn sửa nội dung hoặc ảnh. Lần gửi dữ liệu đã sửa sẽ dùng khóa mới. |

**Kiểm chứng ngày 08/12/2026 · `TESTED`.** FE đạt 27/27 ca Vitest với API fixture trong `tests/device-incidents.test.jsx` và `tests/evidence-images.test.jsx`. Edge đạt 1/1 kịch bản `e2e/farm-incident.spec.js` trên 1440, 768 và 390 px với API thật, PostgreSQL tạm và SMTP loopback. Chủ vườn gửi theo Farm, Admin mở đúng hồ sơ. Trên mobile, API đã tạo hồ sơ trước khi kịch bản cắt phản hồi. Gửi lại nhận cùng mã và tổng số vẫn là ba hồ sơ cho ba lượt báo. Lỗi tải Farm `503` được mô phỏng. Mission, hai nguồn hợp đồng và lỗi `400/409` được kiểm bằng fixture ở bước này.

Tại thời điểm MF03-06, form chỉ giữ khóa trong lần mở hiện tại. MF03-07 mở rộng phạm vi khôi phục sang bản nháp của cùng người dùng trong cùng thẻ trình duyệt.

<a id="mf03-07"></a>

#### MF03-07 · Mở đúng hồ sơ và tiếp tục bản nháp · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** FarmOwner tạo báo cáo từ danh sách, Farm, Zone, thiết bị của hợp đồng giấy, hợp đồng điện tử đang hoạt động hoặc Mission. FarmOwner và Admin có quyền xem danh sách và chi tiết theo phạm vi API ở MF03-04. Quyền tạo và quyền đọc được kiểm riêng.

1. Từ danh sách `/app/device-incidents`, chủ vườn chọn **Báo sự cố** để mở `/app/device-incidents/new`. Nếu mở từ Farm hoặc Zone, form tự chọn Farm sau khi đọc danh mục thuộc quyền và đối chiếu Zone. Với thiết bị giấy, form kiểm lại cả hợp đồng lẫn assignment. Với hợp đồng điện tử, form tra hợp đồng đủ điều kiện rồi cho chọn serial. Link Mission cũ có `?missionId=` chuyển đến form mới và kiểm lại Mission.
2. Chủ vườn nhập các trường và ảnh theo MF03-06. Trong cùng thẻ, form giữ nội dung, lựa chọn và thông tin gửi lại theo người dùng, vai trò và ngữ cảnh mở form. Trên form báo theo Farm, đổi giữa hai Farm đã chọn sẽ giữ bản nháp riêng của từng Farm. Khi có thay đổi, hộp thoại **Báo cáo sự cố chưa gửi** cho chọn **Tiếp tục nhập** hoặc **Rời hồ sơ**. Rời rồi quay lại trong ứng dụng khôi phục cả ảnh đã đọc. Thao tác này chưa ghi sự cố ở Backend.
3. Nếu tải lại trang, form phục hồi nội dung từ bộ nhớ phiên của thẻ. Ảnh chỉ nằm trong bộ nhớ đang chạy. Khi thiếu ảnh, form nêu số ảnh cần chọn lại và khóa gửi cho tới khi chủ vườn đính kèm lại hoặc chọn **Dùng các ảnh hiện có**. Khi kết quả gửi chưa rõ, chủ vườn gửi lại cùng nội dung và ảnh để dùng khóa đã lưu trong bản nháp.
4. Khi API xác nhận tạo mới hoặc gửi lại thành công, form xóa bản nháp tương ứng và mở `/app/device-incidents/{id}`. Mỗi lần mở link hoặc tải lại chi tiết, FE gọi GET bằng phiên hiện tại. Khi được phép, trang hiện hồ sơ đúng ID. Breadcrumb về danh sách giữ số trang. Nếu vào từ ngữ cảnh nghiệp vụ, breadcrumb cho quay lại Farm/Zone, hợp đồng hoặc Mission tương ứng.

| Tình huống | Thông báo, tác động dữ liệu và bước tiếp theo |
|---|---|
| ID hoặc tổ hợp ngữ cảnh trên URL sai định dạng | Form báo “Ngữ cảnh báo sự cố không hợp lệ.” hoặc lỗi Mission. Trang chi tiết báo “Mã hồ sơ sự cố không hợp lệ.” Người dùng trở về danh sách hoặc mở lại từ nguồn đúng. Chưa ghi dữ liệu. |
| Quyền hoặc thiết bị thay đổi từ lúc lấy link | Form báo Farm, hợp đồng hoặc thiết bị đã chọn không còn đủ điều kiện. Zone đã biến mất cần xác minh lại như MF03-06. Chủ vườn kiểm tra ở trang cha hoặc chọn nguồn còn quyền. |
| Dán link chi tiết sau khi mất quyền, hoặc hồ sơ không tồn tại | Với `403`, trang báo “Bạn không có quyền xem hồ sơ sự cố này.” Với `404`, trang báo “Không tìm thấy hồ sơ sự cố.” Người xem thử lại hoặc về danh sách. Chi tiết và ảnh của hồ sơ trước được lấy ra khỏi màn hình khi đổi URL. |
| Đăng xuất hoặc chuyển người dùng | Đăng xuất dọn bản nháp và ảnh của phiên trong thẻ. Người tiếp theo bắt đầu với phạm vi của mình. Việc đăng xuất không tác động tới hồ sơ đã tiếp nhận. |

**Giới hạn.** Lưu nháp là thao tác của trình duyệt. Khi trình duyệt chặn bộ nhớ phiên, dữ liệu chỉ còn trong bộ nhớ của trang. Mỗi lần gửi và đọc vẫn dùng hợp đồng API MF03-04/05. [Trường dữ liệu](../api/API.md#optional-observations-on-incident-intake-and-detail) · [Gửi lại](../api/API.md#retrying-an-incident-report)

**Kiểm chứng ngày 08/12/2026 · `TESTED`.** Kịch bản FE `e2e/farm-incident.spec.js` chạy trên Edge 1440/768/390 px với API thật, PostgreSQL tạm và SMTP loopback. Chủ vườn hủy rồi xác nhận rời form, dùng Back lấy lại ảnh và nội dung, tải lại trang rồi đính kèm lại ảnh. Trên mobile, tải lại sau khi mất phản hồi rồi gửi lại nhận `200` cùng ID. Admin tải lại đúng chi tiết. Breadcrumb của Zone đưa về đúng Zone trong cây Farm. Kiểm thêm `403` sau thu hồi quyền Farm, `404` cho hồ sơ không tồn tại và đăng nhập chủ vườn khác trên cùng thẻ sau khi đăng xuất. Lỗi tải danh mục `503` được mô phỏng. Các điểm vào Mission và hai nguồn hợp đồng được kiểm ở cấp component với API fixture. Các ca Edge xuyên suốt được ghi ở [MF03-08](#mf03-08).

<a id="mf03-08"></a>

#### MF03-08 · Nghiệm thu chủ vườn báo sự cố và quản trị viên mở hồ sơ

**Kết quả ngày 08/12/2026 · `TESTED`.** Chủ vườn còn quyền tại nông trại đã gửi từ form thật trên Edge. Cả chủ vườn và quản trị viên mở lại đúng mã sau khi tải lại trang.

1. Báo theo nông trại khi chưa rõ thiết bị, hoặc mở form từ khu vực để lấy sẵn nông trại và khu vực quan sát. Khi mất phản hồi sau lúc ghi, gửi lại cùng nội dung nhận `200` với mã ban đầu.
2. Mở từ thiết bị trên hợp đồng giấy, từ hợp đồng điện tử còn hiệu lực hoặc từ nhiệm vụ thất bại của người báo. Ba báo cáo lưu lần lượt mã bàn giao, số sê-ri đã lắp, hoặc mã nhiệm vụ cùng nông trại. Chủ vườn kiểm lại hồ sơ nguồn qua đường dẫn điều hướng.
3. Quản trị viên chọn mã trong danh sách và tải lại chi tiết. Hai vai trò đọc cùng mô tả, khu vực, ảnh và trạng thái `OPEN`. Với một quản trị viên hoạt động, mỗi báo cáo tạo một thông báo web và một thông báo email cho người đó.

**Bằng chứng.** Hai lượt Edge độc lập trên PostgreSQL tạm ở 1440/768/390 px, mỗi lượt ghi ba hồ sơ và sáu thông báo. Lượt nông trại/khu vực dùng SMTP loopback và mô phỏng lỗi tải danh mục cùng mất phản hồi. Lượt hợp đồng/nhiệm vụ dùng dữ liệu đã chuẩn bị trong DB và hộp thư giả. Truy cập chéo hoặc thu hồi quyền trả `403`. Mã không tồn tại trả `404`. Sáu ca tích hợp bổ sung kiểm dữ liệu sai, xung đột khóa gửi, sai phạm vi và số lần ghi khi gửi đồng thời. [Bộ dữ liệu và đối chiếu thông báo](../../tests/FarmMonitoring.IntegrationTests/Fixtures/IncidentBrowserFixture.cs) · [Kiểm thử API và phạm vi](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs)

### 6.2. Admin tiếp nhận và điều phối

1. Đọc triệu chứng, lịch sử số đo, lịch thiết bị và Mission. Xác định Farm, Zone liên quan, hạng mục nghi lỗi và mức ảnh hưởng. Lưu kết quả phân loại có tác nhân/thời điểm. Hồ sơ theo triệu chứng vẫn được tạo công việc chẩn đoán. Khi xác định thiết bị, gắn vào hạng mục xử lý, giữ nguyên dữ liệu đã báo. Khi có nhiều hợp đồng cùng Farm, đối chiếu theo thiết bị, chủ và phạm vi trước khi gắn. Quyền đọc hồ sơ và quyền quyết định hợp đồng là hai kiểm tra riêng.
2. Chọn HQ, tọa độ Farm đã biết, giờ hẹn, thời gian chuẩn bị và thao tác. Dùng OSRM qua cơ chế lập kế hoạch MF01 cho chiều đi/về. Lưu phương án với thời điểm mở chuẩn bị/nhận thiết bị, dự kiến rời HQ, đến Farm và về HQ, cộng thời gian thao tác. Nếu thiếu tọa độ hoặc tuyến lỗi, báo Admin điều chỉnh dữ liệu, thử lại hoặc áp dụng phương án dự phòng sau khi được xác nhận ở mục 21. Ghi nguồn tuyến trong lịch sử.
3. Xem lịch kỹ thuật viên đang hoạt động, loại trừ người có chuyến khởi hành chưa xác nhận về. Kiểm trùng toàn khoảng công tác với MF01 và MF03, kiểm tối đa một nhiệm vụ thực địa/người/ngày theo ngày hẹn giờ Việt Nam, kể cả hai khung giờ không chồng nhau. Khi lưu và khi khởi hành, Backend kiểm lại dưới khóa KTV. Hai Admin giao trùng chỉ một lượt thành công. Lưu UTC và hiển thị giờ Việt Nam.
4. Với chuyến kéo qua đêm, giữ khóa đến mốc về thực tế và thông báo Admin/KTV về xung đột. Admin dời lịch hoặc giao KTV khác theo quyền, lưu lịch sử cùng lý do. Mốc 0 giờ không tự nhả người. Đi lại chữa lỗi trong phạm vi MF03 này không phát sinh phí hoặc giao dịch thanh toán.
5. Thông báo công việc cho KTV và lịch hẹn cho FarmOwner đủ quyền. `ServiceJobRepository.AssignAsync` gọi `TechnicianCalendar.EnsureFreeAsync` để khóa theo KTV và kiểm cả ngày công tác theo giờ Việt Nam, khoảng giờ và chuyến chưa về HQ. Hai lệnh HTTP tranh lịch đã được kiểm ở [MF03-12](#mf03-12). [Lập lịch lắp đặt](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationJobRepository.cs#L96-L185) · [Lịch KTV](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs#L10-L55) · [Giao công việc MF03 hiện hữu](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L56-L128) · [Theo dõi quá giờ](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs#L72-L103)

Checkout Backend lúc rà soát còn có thay đổi B9.8 đang làm. `InstallationJobRepository.PlanFieldTripAsync` đã tách phần định tuyến dùng chung và được `RentalRetrievalRepository` gọi. `TechnicianCalendar` hiện cũng xét chuyến thu hồi và chuyến đã rời HQ chưa về. Khi triển khai MF03, dùng điểm vào lập tuyến này và mở rộng điều phối chung để kiểm cả lắp đặt, chuyển cây, thu hồi và công việc dịch vụ. `OperationsRepository.CalendarAsync` hiện chỉ trả hai nhóm lắp đặt/dịch vụ, nên giao diện lịch phải đồng bộ với các nguồn xung đột mà Backend kiểm. [Lập tuyến dùng chung](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationJobRepository.cs#L159-L202) · [Lập lịch thu hồi](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalRetrievalRepository.cs#L162-L223) · [Lịch KTV](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs#L10-L63) · [API lịch hiện tại](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs#L31-L59)

<a id="mf03-09"></a>

#### MF03-09 · Tra cứu thiết bị để giao việc · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** Quản trị viên đang hoạt động xử lý sự cố `OPEN` mà chủ vườn đã báo theo nông trại. Hồ sơ cần xác định thiết bị và chưa có công việc. Nông trại được lấy từ hồ sơ.

1. Quản trị viên đọc danh mục phân trang từ `GET /api/device-incidents/{id}/eligible-assignments`. Mỗi dòng có ID lượt cấp thiết bị, mã và tên. Danh mục chỉ đọc, không giữ chỗ thiết bị.
2. Backend lọc theo nông trại, lượt cấp chưa giải phóng, thiết bị chưa trả, hợp đồng giấy chưa `ENDED` và tài sản không có liên kết MF01 chồng lấn. Hợp đồng giấy `EXPIRED` vẫn được xét theo các điều kiện này. Backend đếm sau khi lọc rồi sắp ID tăng dần và lấy trang yêu cầu.
3. Sau khi xác định đúng thiết bị, quản trị viên gửi ID ở trường `rentalDeviceAssignmentId` cùng thông tin giao việc hiện hành. Backend kiểm lại quyền, thiết bị và lịch, sau đó lưu liên kết trên công việc. Hồ sơ chủ vườn giữ nguyên triệu chứng và nguồn báo ban đầu.

| Tình huống | Phản hồi, người xử lý và bước tiếp theo | Tác động dữ liệu |
|---|---|---|
| Chưa có ứng viên | `200` với danh sách rỗng và tổng 0. Quản trị viên kiểm tra bàn giao hoặc thu hồi của nông trại và tra cứu lại. | Hồ sơ tiếp tục mở. |
| Hồ sơ đã biết thiết bị, đã có công việc hoặc đã đóng | `200` với danh sách rỗng và tổng 0. Quản trị viên xem thiết bị, công việc hoặc kết quả đã ghi trên hồ sơ. | Chỉ đọc. |
| Trang vượt trang cuối | `200` với danh sách rỗng và tổng sau lọc. Quản trị viên quay về trang hợp lệ. | Chỉ đọc. |
| Trang hoặc kích thước ngoài phạm vi | `400` “Dữ liệu chưa hợp lệ.” Bên gọi sửa tham số theo hợp đồng API rồi tải lại. | Chỉ đọc. |
| Thiếu đăng nhập hoặc quyền | `401` “Vui lòng đăng nhập.” Chủ vườn gặp `403` “Cần quyền quản trị viên.” KTV gặp `403` “Bạn không có quyền thực hiện thao tác này.” Người dùng đăng nhập lại hoặc chuyển hồ sơ cho quản trị viên. | Không cung cấp danh mục. |
| Mã hồ sơ không tồn tại | `404` “Không tìm thấy sự cố thiết bị.” Quản trị viên mở lại danh sách sự cố. | Chỉ đọc. |
| Thiết bị hết điều kiện sau khi tải | POST trả `422` “Chọn thiết bị hiện thuộc nông trại đã báo sự cố.” Quản trị viên tải lại danh mục và chọn lại. | Không tạo công việc. |
| Quản trị viên khác đã tạo công việc | POST trả `409` “Sự cố này đã có công việc dịch vụ.” Quản trị viên mở lại hồ sơ để xem công việc hiện có. | Giữ công việc đã tạo. |

**Kiểm chứng ngày 08/12/2026 · `TESTED`.** Hai nhóm `DeviceIncidentTests` và `OperationalWorkflowTests` đạt 13/13 ca trên API thật trong test host, PostgreSQL tạm và TestMailbox. Bốn ca mới kiểm quyền và lỗi tham số, hai nông trại và tổng sau lọc, hồ sơ có thiết bị giấy/điện tử hoặc đã đóng, và việc trả thiết bị giữa GET và POST. Khi đổi sang ứng viên còn hợp lệ, POST trả `201`, công việc liên kết đúng lượt cấp và giữ nguồn báo ban đầu. [Kiểm thử tích hợp MF03-09](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.EligibleAssignments.cs)

<a id="mf03-10"></a>

#### MF03-10 · Chọn thiết bị khi giao việc từ hồ sơ sự cố · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** Quản trị viên có quyền phân công mở `/app/device-incidents/{id}`. Hồ sơ ở trạng thái `OPEN` và chưa có công việc dịch vụ.

1. Đọc thiết bị khi báo sự cố, nông trại, khu vực quan sát và nhiệm vụ liên kết nếu có. Với hồ sơ đã ghi nhận thiết bị giấy hoặc serial điện tử, dùng thiết bị trên hồ sơ và chuyển sang bước 3.
2. Với hồ sơ chưa rõ thiết bị, chọn **Giao việc cho kỹ thuật viên**. Hệ thống tải danh mục MF03-09 của nông trại theo từng trang 20 lượt cấp. Quản trị viên đối chiếu mã, tên và chọn một dòng. Đổi trang xóa lựa chọn thiết bị và giữ phần phân công đã nhập.
3. Chọn loại sửa chữa hoặc bảo trì, kỹ thuật viên và lịch hẹn theo giờ Việt Nam. Nhập ghi chú bắt buộc, tối đa 2.000 ký tự. Backend kiểm lịch hẹn trong tương lai, tài khoản KTV, lịch làm việc và điều kiện thiết bị khi lưu. Hồ sơ chưa rõ thiết bị gửi ID của lượt cấp đã chọn vào `rentalDeviceAssignmentId`. Với hồ sơ đã biết thiết bị, Backend lấy nguồn thiết bị từ sự cố.
4. POST thành công trả `201`. Admin mở liên kết công việc trên hồ sơ để xem thiết bị, lịch hẹn và lịch sử phân công. Thiết bị được chọn bổ sung nằm trên công việc. Khi quay lại hồ sơ, mục **Thiết bị khi báo sự cố** hiển thị thông tin ban đầu của chủ vườn.

| Tình huống | Thông báo và bước tiếp theo | Tác động dữ liệu |
|---|---|---|
| Chưa chọn thiết bị hoặc đang tải danh mục | Admin chờ tải, đối chiếu mã và chọn thiết bị để nhập lịch. | Nút tạo công việc bị khóa. |
| Danh mục rỗng | “Không có thiết bị hợp đồng giấy đủ điều kiện cho hồ sơ này.” Admin kiểm tra bàn giao tại nông trại rồi chọn **Tải lại danh sách thiết bị**. Nếu chỉ trang hiện tại rỗng, thông báo “Trang này không còn thiết bị.” cho phép tải lại từ trang đầu. | Hồ sơ tiếp tục mở, chưa tạo công việc. |
| Tải danh mục lỗi | “Không tải được danh sách thiết bị.” kèm nguyên nhân từ API. Admin chọn **Thử lại** để tải trang đang xem. | Chỉ đọc. |
| Thiết bị vừa được trả | Backend trả `422`. Form báo “Thiết bị vừa chọn không còn đủ điều kiện. Vui lòng chọn lại.” và tự tải lại trang đầu. Admin chọn một ứng viên khác rồi gửi lại. | Lượt bị từ chối chưa tạo công việc. Form giữ loại dịch vụ, KTV, lịch hẹn và ghi chú. |
| Rời hồ sơ khi đang nhập | Hộp thoại “Phân công chưa lưu” cho Admin tiếp tục nhập hoặc xác nhận rời hồ sơ. | Tiếp tục nhập giữ bản nháp trong form. Xác nhận rời bỏ phần chưa lưu. |

**Giới hạn và truy vết.** Frontend dùng danh sách KTV đang hoạt động. Lọc người rảnh theo khoảng hẹn thuộc MF03-11 (`PENDING` cho Frontend), kiểm tranh lịch hai Admin thuộc MF03-12. Quy tắc chọn thiết bị và mã lỗi khi lưu được quy định tại [MF03-09](#mf03-09) và [API giao việc](../api/API.md#service-job-assignment-and-start).

**Kiểm chứng ngày 08/12/2026 · `TESTED`.** Hai nhóm Vitest `device-incidents` và `service-jobs` đạt 33/33 với API fixture. Edge đạt 1/1 ca `farm-incident.spec.js` và 3/3 ca `incident-sources.spec.js` trên PostgreSQL tạm, ở 1440, 768 và 390 px, với SMTP loopback hoặc TestMailbox theo runner. Trong ca nhiệm vụ, thiết bị được trả giữa lúc chọn và lưu. Sau phản hồi `422`, DB còn 0 công việc cho sự cố. Lần gửi lại sau khi chọn thiết bị khác trả `201`, gắn đúng một công việc vào lượt cấp mới. Admin xem ghi chú trong lịch sử rồi quay lại hồ sơ nguồn. Hai hồ sơ có thiết bị từ đầu, một hợp đồng giấy và một hợp đồng điện tử, đều tạo được công việc đúng thiết bị bằng POST không kèm ID lượt cấp. Độ trễ và lỗi tải danh mục `503` được mô phỏng. [Dữ liệu thử hai thiết bị giấy và một serial điện tử](../../tests/FarmMonitoring.IntegrationTests/Fixtures/IncidentBrowserFixture.cs)


<a id="mf03-12"></a>

#### MF03-12 · Kiểm chứng tranh lịch và bảo trì định kỳ

**Tranh lịch.** Hai Admin đã đăng nhập, sự cố còn mở, thiết bị đủ điều kiện và KTV đang hoạt động. Mỗi Admin gửi loại dịch vụ, KTV, giờ hẹn tương lai và ghi chú. Khi cả hai giao cùng sự cố, một lệnh tạo thành công (`201`), lệnh còn lại nhận `409` với thông báo “Sự cố này đã có công việc dịch vụ.” Admin mở công việc đã tạo. Khi giao hai sự cố khác nhau cho cùng KTV trong cùng ngày Việt Nam, kể cả khi giờ hẹn cách nhau 14 giờ, lệnh bị từ chối báo “Kỹ thuật viên đã có một công tác hiện trường trong ngày theo giờ Việt Nam.” Sự cố bên thua còn mở để Admin chọn KTV hoặc ngày khác. Trong cả hai ca, chỉ một lần ghi phân công và gửi email tới KTV và chủ hợp đồng.

**Đổi lịch và bắt đầu.** Admin đổi lịch với revision hiện hành nhận `200`. Revision cũ nhận `409`, Admin tải lại hồ sơ. Khi còn chuyến chưa xác nhận về HQ, đổi sang ngày khác vẫn nhận `409`, Admin cần chọn người khác hoặc chờ KTV xác nhận về. KTV khác gọi lệnh bắt đầu nhận `403`. Các lệnh bị từ chối giữ nguyên lịch, revision và lịch sử đã lưu.

**Hai nguồn bảo trì.** Khi lịch đủ điều kiện đến hạn, worker xử lý theo nguồn:

1. Với lượt cấp thiết bị của hợp đồng giấy, worker tạo một công việc bảo trì và một lượt xử lý cho thiết bị trong kỳ. KTV và chủ hợp đồng mỗi người nhận một thông báo web và một email.
2. Với Zone của hợp đồng điện tử đang hoạt động, khi đến mốc nhắc trước hạn bảy ngày, worker ghi một lượt nhắc với `jobId` rỗng. Admin đang hoạt động và chủ hợp đồng nhận thông báo web. Chạy lại ở cùng thời điểm không sinh thêm lượt, công việc hay thông báo.

**Bằng chứng ngày 08/12/2026 · `TESTED`.** 6/6 ca tích hợp đạt trên PostgreSQL tạm. Hai Admin dùng phiên HTTP riêng. Ca worker gọi trực tiếp bộ xử lý lịch với thời gian kiểm thử cố định và kiểm người nhận bằng TestMailbox. Có hai ca hồi quy cho lịch lắp đặt và thu hồi. Ca hai Admin trên Edge được kiểm sau đó ở [MF03-29](#mf03-29). [Tranh lịch và nhắc Zone](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceSchedulingTests.cs) · [Bảo trì thiết bị hợp đồng giấy](../../tests/FarmMonitoring.IntegrationTests/Maintenance/MaintenanceDueTests.cs)

<a id="mf03-13"></a>

#### MF03-13 · Mở công việc dịch vụ theo hồ sơ · `IMPLEMENTED`

1. KTV đã đăng nhập chọn **Công việc dịch vụ** trên dashboard và mở công việc từ danh sách phân trang theo quyền. Admin hoặc chủ hợp đồng cũng có thể mở từ sự cố thuộc phạm vi của mình. Admin có thể mở từ lượt bảo trì có công việc. Lượt chỉ nhắc bảo dưỡng theo Zone hiển thị **Nhắc bảo dưỡng**.
2. Trang `/app/service-jobs/{id}` tải chi tiết theo ID, kể cả sau khi tải lại trang. Link cũ `/app/service-jobs?jobId={id}` chuyển đến cùng hồ sơ. Người xem đối chiếu thiết bị, Farm, Zone nếu có, KTV, giờ hẹn và lịch sử. Qua breadcrumb có thể trở lại sự cố, trang lịch sử bảo trì hoặc trang danh sách đã mở. Khi mở URL trực tiếp, breadcrumb dẫn về danh sách.
3. Chỉ KTV được giao thấy **Bắt đầu công việc dịch vụ** khi trạng thái là `ASSIGNED`. Lệnh bắt đầu gửi revision đang xem, Backend kiểm người thực hiện và lịch, sau đó ghi `IN_PROGRESS` và lịch sử bắt đầu. Việc mở và quay lại hồ sơ chỉ đọc dữ liệu.

| Ngoại lệ | Người xử lý và bước tiếp theo | Tác động |
|---|---|---|
| ID sai định dạng | Người xem thấy “Mã công việc dịch vụ không hợp lệ.” và có thể quay về danh sách. | Không gọi API chi tiết. |
| Hồ sơ ngoài quyền hoặc đã mất | Backend trả `403` hoặc `404`. Người xem đọc lỗi và quay về bằng breadcrumb. | Không hiển thị dữ liệu hay nút bắt đầu. |
| Lần bắt đầu bị từ chối | KTV đọc lý do từ Backend. Với `403` hoặc `409`, trang tải lại trạng thái và quyền hiện tại. | Lệnh bị từ chối không thêm lịch sử. |
| Danh sách rỗng | KTV thấy “Chưa có công việc dịch vụ.” Nếu trang sau rỗng, chọn **Về trang đầu**. | Chỉ đọc. |

**Kiểm chứng ngày 08/12/2026.** Ở Frontend, 14/14 ca Vitest và ca Edge `service-job-navigation.spec.js` đạt với API mô phỏng. Edge kiểm điều hướng ở dashboard KTV, trang danh sách, hồ sơ sự cố và lịch sử bảo trì, gồm tải lại, quay lại và lỗi quyền. Đã đối chiếu phạm vi đọc, người bắt đầu và revision trong repository. Điều hướng trên Backend thật được kiểm ở [MF03-29](#mf03-29). [Phạm vi và chuyển trạng thái của Backend](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs)

<a id="mf03-14"></a>

#### MF03-14 · Chi phí, chứng từ và quyết định theo phiên bản · `IMPLEMENTED`

1. Khi công việc ở `IN_PROGRESS` hoặc `REWORK`, KTV được giao lập phương án. Nhập ghi chú (tối đa 2.000 ký tự). Có thể để trống danh sách linh kiện. Mỗi dòng có một giá đã công bố, số lượng 1–1.000, lựa chọn bảo hành và lý do (tối đa 1.000 ký tự). Tổng dự kiến phản ánh lựa chọn trên form. Khi lưu, Backend chụp tên, revision giá, đơn giá, số lượng, bảo hành và lý do. KTV và Admin xem lại từng dòng cùng tổng đã lưu. Dòng bảo hành giữ đơn giá gốc và có thành tiền 0 VNĐ.
2. Admin duyệt hoặc trả phương án kèm ghi chú. Khi thực hiện phương án đã duyệt, KTV đính kèm thỏa thuận đã ký. Khi thay thiết bị theo hợp đồng giấy, bổ sung cả ảnh sê-ri cũ và mới. Sau khi thực hiện, KTV nộp nguyên nhân, công việc, linh kiện và ghi chú (mỗi trường 1–4.000 ký tự), nội dung kiểm tra (1–2.000 ký tự), hai kết quả kết nối và vận hành, cùng ảnh biên bản bàn giao đã ký. Backend lưu bản báo cáo mới và chuyển công việc sang `REPORT_SUBMITTED`.
3. Chủ hợp đồng còn quyền ở Farm mở bản mới nhất và xác nhận. Admin xem xác nhận, chứng từ và hai phép kiểm trên cùng bản. Mỗi quyết định gửi mã báo cáo, revision công việc đang xem và ghi chú 1–2.000 ký tự. Duyệt hợp lệ đóng công việc. Trả báo cáo chuyển sang `REWORK` và lưu lý do trên bản đã trả. Khi mở bản lịch sử, người xem đọc kết quả, thời điểm và ghi chú của chính bản đó.

| Tình huống | Thông báo hoặc thao tác tiếp theo | Tác động dữ liệu |
|---|---|---|
| KTV thiếu thỏa thuận, ảnh sê-ri bắt buộc hoặc biên bản ký | Nút ghi nhận hoặc gửi báo cáo bị khóa. KTV thêm ảnh vào đúng nhóm chứng từ rồi gửi. | Bản nháp ở trình duyệt, hồ sơ chưa chuyển trạng thái. |
| Admin mở bản mới nhất còn thiếu điều kiện | Giao diện liệt kê từng lý do, ví dụ “Thiếu biên bản bàn giao đã ký.” hoặc “Kiểm tra vận hành chưa đạt.” Admin có thể chờ xác nhận hoặc nhập lý do và chọn **Yêu cầu làm lại dịch vụ** ở `REPORT_SUBMITTED` hoặc `OWNER_CONFIRMED`. | Xem lý do chỉ đọc dữ liệu. Khi trả thành công, KTV xử lý và nộp bản mới. |
| Lưu phương án, bằng chứng hoặc báo cáo gặp `409` | KTV hoặc Admin đọc lỗi từ API, chọn **Đọc lại công việc và phương án hiện tại**, đối chiếu trạng thái trước khi gửi lại. Nếu công việc hết điều kiện nộp, KTV còn quyền có thể đối chiếu bản báo cáo nháp trong hồ sơ đang mở. | Lệnh bị từ chối không ghi dữ liệu. Giữ nháp và ảnh trong phiên mở hồ sơ, kể cả khi tải lại dữ liệu bằng nút này. |
| Quyết định báo cáo gặp `409` | Owner hoặc Admin chọn **Đọc lại công việc và danh sách báo cáo**, mở đúng phiên bản và đọc trước khi quyết định tiếp. Ghi chú nháp của bản cũ xem được trên bản đó. | Không tự gửi lại lệnh hoặc chuyển ghi chú sang bản mới. |

**Nguồn và giới hạn.** [Ảnh chụp giá và chứng từ](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs) · [Điều kiện quyết định và chuyển trạng thái](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs). Bản nháp chỉ tồn tại khi hồ sơ còn mở trong phiên giao diện. Kiểm thử xuyên suốt với Backend thật cho bước này còn `UNVERIFIED`.

**Kiểm chứng ngày 08/12/2026.** 17/17 ca Vitest Frontend đạt với API mô phỏng, gồm giữ ảnh và nội dung báo cáo sau `409`, gửi lại theo revision vừa đọc và giữ ghi chú đúng bản. Ca Edge `service-report-review.spec.js` đạt với API mô phỏng, gồm đổi giá niêm yết, dòng bảo hành, yêu cầu chữ ký, hai phép kiểm và bản bị trả. Đã kiểm màn quyết định ở 1440, 768 và 390 px.

<a id="mf03-15"></a>

#### MF03-15 · Kiểm chứng từ phương án tới đóng công việc · `TESTED`

**Bằng chứng ngày 08/12/2026.** 3/3 ca tích hợp gọi API với PostgreSQL tạm và TestMailbox. Đối chiếu phản hồi với dữ liệu lưu trong cùng ca.

- **Sửa theo hợp đồng điện tử, hai ca.** Chủ hợp đồng báo sự cố theo serial đang thuê. KTV được giao sửa tại chỗ, dùng thỏa thuận và biên bản đã ký. KTV khác bị từ chối lập phương án. Đề xuất thay thiết bị bị từ chối. Thiếu chữ ký thì chưa thể thực hiện hoặc nộp báo cáo.
- **Trả rồi nộp lại.** Mỗi ca kiểm riêng một lỗi, kết nối hoặc vận hành. Kể cả khi Owner đã xác nhận, Admin vẫn phải trả báo cáo chưa đạt kèm lý do để KTV sửa. Owner khác cùng Farm không thể xác nhận. Owner và Admin đều bị từ chối khi chọn bản cũ. DB giữ hai kết quả kiểm tra và lý do của bản 1. Chỉ bản 2 được duyệt sau khi Owner xác nhận lại. DB có đúng một lần đóng việc, sự cố `RESOLVED` và liên kết lắp đặt ban đầu. [Ca sửa và nộp lại](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.ServiceReview.cs)
- **Thay theo hợp đồng giấy, một ca.** Sau khi giá niêm yết đổi, hai linh kiện vẫn tính theo đơn giá 200.000 VNĐ đã chốt. Lượt cấp cũ còn hiệu lực qua bước thực hiện. Hai yêu cầu duyệt đồng thời cho một kết quả thành công và một phản hồi `409`. DB có một lần thay, lượt cấp cũ đã trả và lượt cấp mới còn hiệu lực trong cùng hợp đồng. [Ca giá chụp và thay thiết bị](../../tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs)

Frontend đạt 6/6 ca Vitest dùng API mô phỏng trong hai nhóm `service-replacement` và `service-reports`. Nghiệm thu trình duyệt theo ba vai trò đến khi đóng việc thuộc MF03-30.

### 6.3. KTV và Admin chuẩn bị thiết bị

1. KTV đề xuất các dòng SKU và lượng cần dùng, lượng dự phòng có lý do, và vật tư nếu có trong danh mục hiện hành. Gắn yêu cầu với đúng chuyến, HQ/kho và người nhận. Nếu chỉ kiểm tra hoặc sửa tại chỗ không cần thiết bị, lưu xác nhận không cần cấp để công tác đi tiếp. Không tạo xuất kho giả cho trường hợp này.
2. Admin duyệt hoặc trả **toàn bộ yêu cầu số lượng** theo tồn thực và lượng đã giữ. Thiếu tồn hoặc sai phạm vi thì ghi lý do, KTV chỉnh và gửi lại. Duyệt lượng chỉ giữ phần đủ điều kiện. Serial vẫn chưa được cấp.
3. Khi tới mốc nhận/chuẩn bị, lịch vẫn hợp lệ và KTV đã về từ chuyến trước, KTV khai serial theo lượng đã duyệt. Kiểm đúng SKU theo mã sản phẩm kho, đúng HQ/kho, serial khả dụng, chưa bị giữ/xuất cho việc khác và không trùng trong danh sách. Lần duyệt thứ hai của Admin chốt danh sách serial và xuất kho qua ledger chung. Kiểm lại trước khi ghi xuất. Yêu cầu thiếu/sai/bị cấp cạnh tranh phải tải lại, không xuất một phần ngoài quyết định.
4. KTV có thể dùng spare đã duyệt, đã xuất cho chuyến và đúng SKU trong phạm vi phê duyệt. Ghi việc sử dụng tại Farm. Không cần duyệt riêng mỗi lần dùng spare hợp lệ. Nếu vượt lượng hoặc khác SKU, đưa vào điều chỉnh hoặc xin cấp bổ sung. Giữ nguyên phương án và điều khoản thuê hiện hành cho tới khi quy trình tương ứng được phê duyệt. [Quy trình kho MF01](MF01_BUSINESS_WORKFLOWS.md#uc-013) · [Mốc và kiểm serial](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs#L106-L194) · [Duyệt và xuất](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs#L232-L326)

<a id="mf03-16"></a>

#### MF03-16 · Dữ liệu phiếu vật tư · `IMPLEMENTED` ở tầng lưu trữ

1. Phiếu gắn với một công việc dịch vụ. Khóa gửi duy nhất trong công việc cho phép API tra lại phiếu khi KTV gửi lại. Mỗi bản đề nghị ghi KTV, giờ gửi, lý do và từng SKU với số lượng dương. Trong một phiên bản mỗi SKU chỉ xuất hiện một lần.
2. Mỗi quyết định của Admin gắn với phiên bản đã xem và bước duyệt lượng hoặc duyệt xuất. Lưu kết quả, giờ duyệt, người duyệt và lý do khi trả. Mỗi lần khai serial gắn đúng dòng phiếu và người chọn. Khi giải phóng, lưu thời điểm để tra cứu lịch sử.
3. Sổ kho chung có thể liên kết movement với lần cấp serial dịch vụ. DB từ chối hai lượt cấp dịch vụ cùng hiệu lực trên một thiết bị, nguồn movement sai thiết bị hoặc trùng movement xuất trên cùng lần cấp. FK bảo vệ các bản ghi đang được tham chiếu. [Bảng, khóa và migration](../architecture/DATABASE.md#mf03-16--service-material-requests)

**Điểm tích hợp.** MF03-17 tạo và đọc phiếu. MF03-18 duyệt và giữ lượng trong kho MF01/MF03. MF03-19 khai serial và ghi xuất. MF03-20 xử lý hủy phiếu, đổi người và đóng việc.

**Kiểm chứng ngày 08/12/2026 · `TESTED` ở tầng DB.** 2/2 ca PostgreSQL tạm đạt. Sau nâng cấp, phiếu lắp đặt đã duyệt, thiết bị `Issued` và movement có hoặc không có nguồn lắp đặt đều đọc được. DB chặn số lượng 0, trùng SKU, duyệt cùng bước hai lần trên một bản, cấp trùng serial, ghi xuất sai thiết bị hoặc trùng lần xuất và xóa nguồn đã dùng. Có thể cấp lại sau khi giải phóng. Hạ phiên bản thành công khi chưa có phiếu dịch vụ và bị chặn khi đã có lịch sử. [Ca migration và ràng buộc](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialMigrationTests.cs)

<a id="mf03-17"></a>

#### MF03-17 · KTV gửi đề nghị vật tư và đọc lịch sử · `IMPLEMENTED`

**Tác nhân và điều kiện.** KTV có tài khoản hoạt động và đang được phân công. Tạo phiếu mới khi công việc ở `IN_PROGRESS` hoặc `REWORK`. Admin và KTV hiện được giao có thể tra cứu ở mọi trạng thái.

1. KTV nhập lý do (bắt buộc, tối đa 2.000 ký tự) và chọn ít nhất một loại thiết bị từ danh mục kho. Mỗi dòng có `productId` là ID loại thiết bị và `quantity` là số nguyên dương. Mỗi loại chỉ xuất hiện một lần. Client tạo khóa `requestId` bắt buộc, tối đa 100 ký tự cho một lần gửi, giữ lại khóa khi thử lại.
2. Server khóa công việc, kiểm quyền và tra khóa gửi trong công việc. Với phiếu mới, hệ thống kiểm trạng thái và các loại thiết bị đang hoạt động rồi ghi phiếu, bản 1 và toàn bộ dòng trong cùng giao dịch. Phiếu có mã số riêng, revision 1 và trạng thái `QuantityPending`. Mỗi bản lưu ID người gửi, giờ server, lý do và lượng theo loại thiết bị.
3. Admin hoặc KTV mở danh sách phân trang theo công việc rồi chọn mã phiếu để xem các phiên bản. Khi đổi người, KTV mới đọc được lịch sử của người cũ. Tên thiết bị và mã SKU dạng chữ lấy từ danh mục hiện tại.

| Trường hợp | Phản hồi và người xử lý | Dữ liệu và bước tiếp |
|---|---|---|
| Gửi lại cùng khóa và nội dung, kể cả đồng thời | KTV nhận `200` và phiếu đã tạo. So sánh với bản 1 sau khi bỏ khoảng trắng đầu/cuối và sắp dòng theo ID. | Chỉ một phiếu. Kiểm lại phân công trước khi trả. KTV có thể mở chi tiết. |
| Cùng khóa, khác lý do hoặc dòng | `409` “Khóa gửi đã dùng cho phiếu vật tư có nội dung khác.” | Giữ phiếu cũ. KTV xem lại hoặc dùng khóa mới cho nhu cầu mới. |
| Thiếu khóa/lý do/dòng, vượt giới hạn, SKU lặp hoặc lượng sai | `400` “Dữ liệu chưa hợp lệ.” kèm lỗi trường. | Không ghi phiếu. KTV sửa trường được chỉ ra rồi gửi lại. |
| Loại thiết bị không tồn tại hoặc ngừng hoạt động | `422` “Có SKU không tồn tại hoặc đã ngừng hoạt động. Vui lòng chọn lại.” | Không ghi bất kỳ dòng nào. KTV chọn lại từ danh mục kho. |
| Tạo mới sai trạng thái | `409` “Chỉ gửi được phiếu vật tư khi công việc đang thực hiện hoặc làm lại.” | KTV tải lại công việc và kiểm tra trạng thái. Phiếu đã ghi vẫn tra được bằng khóa cũ. |
| Sai quyền hoặc đã đổi người phụ trách | `403`; khi gửi hiện “Chỉ kỹ thuật viên được phân công mới được gửi phiếu vật tư.” | Dừng thao tác. Admin kiểm tra phân công, KTV hiện phụ trách tiếp tục. |
| Mã phiếu sai hoặc thuộc việc khác | `404` “Không tìm thấy phiếu vật tư trong công việc này.” | Người đọc mở lại danh sách của đúng công việc. |

**Giới hạn.** Duyệt và giữ lượng đã triển khai ở MF03-18. Khai và duyệt xuất serial đã triển khai ở MF03-19. Form MF03-21 dùng danh mục loại thiết bị đang hoạt động theo quyền KTV phụ trách. Chủ nghiệp vụ và phụ trách kho chốt vật tư ngoài danh mục có nguồn tồn theo serial ở MF03-35. [Hợp đồng API](../api/API.md#service-job-material-requests-mf03-17)

**Kiểm chứng 08/12/2026 · `TESTED` qua HTTP.** 2/2 ca trên PostgreSQL tạm với TestMailbox đạt. Hai POST đồng thời nhận 201 và 200, DB có một phiếu, một bản và hai dòng. Đã kiểm khóa trùng khác nội dung, lỗi biểu mẫu, SKU ngừng hoạt động hoặc thiếu, trạng thái công việc, ID khác job, quyền Admin/Owner/KTV và giữ nguyên người gửi sau đổi KTV. Worker tư vấn ghi lỗi lúc khởi tạo schema tạm như ở baseline. Nghiệm thu giao diện xuyên suốt thuộc MF03-30. [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs)

<a id="mf03-18"></a>

#### MF03-18 · Duyệt lượng và sửa phiếu đã trả · `IMPLEMENTED`

1. Admin đang hoạt động mở phiếu của đúng công việc ở `IN_PROGRESS` hoặc `REWORK`. Admin gửi `expectedVersion` là số phiên bản đề nghị đang xem (số nguyên dương), quyết định `approve` và lý do tối đa 2.000 ký tự. Phiếu phải đang `QuantityPending`.
2. **Duyệt.** Hệ thống khóa công việc và từng loại thiết bị theo thứ tự ID, đọc lại lượng khả dụng của kho MF01/MF03 và kiểm tất cả các dòng. Khi đủ, ghi người duyệt, thời điểm server và quyết định trên phiên bản, chuyển phiếu sang `QuantityApproved`, tăng revision. Số lượng của bản được duyệt được tính vào tồn giữ. Thiết bị vẫn ở kho, bước này chưa chọn serial hoặc ghi movement.
3. **Trả.** Admin nhập lý do bắt buộc. Phiếu chuyển sang `QuantityReturned`, lưu quyết định và tăng revision. KTV hiện được giao gửi bản đầy đủ gồm phiên bản bị trả, lý do và các dòng SKU theo validation MF03-17. Hệ thống thêm phiên bản kế tiếp trên cùng mã phiếu, đưa về `QuantityPending` và tăng revision. Người đọc tra được cả quyết định trả và nội dung cũ theo phiên bản.

| Tình huống | Phản hồi | Xử lý và dữ liệu |
|---|---|---|
| Thiếu hàng hoặc loại thiết bị đã ngừng hoạt động | `409` nêu SKU, lượng cần, khả dụng và thiếu. SKU ngừng hoạt động có lượng khả dụng để duyệt bằng 0. | Phiếu vẫn chờ, toàn bộ giao dịch giữ lượng được hủy. Admin kiểm tra tồn hoặc trả để KTV sửa. |
| Gửi lặp hoặc có hai Admin quyết định | Cùng Admin, cùng nội dung và phiên bản hiện tại trả `200`. Khác người hoặc khác quyết định trả `409` “Phiên bản này đã có quyết định duyệt lượng. Vui lòng tải lại phiếu.” | Chỉ có một quyết định và một lần giữ. Admin mở lại chi tiết. |
| Phiên bản cũ hoặc sửa phiếu sai trạng thái | `409` “Phiên bản đề nghị đã thay đổi. Vui lòng tải lại phiếu.” hoặc “Chỉ được sửa phiếu đã trả ở bước duyệt số lượng.” | Admin hoặc KTV đọc lại trước khi tiếp tục. Không thêm phiên bản hoặc thay đổi tồn. |
| Bỏ trống quyết định, thiếu lý do trả, sai dòng hoặc quá giới hạn | `400` kèm lỗi trường. SKU không tồn tại hoặc đã ngừng khi nộp bản sửa trả `422`. | Admin hoặc KTV sửa theo lỗi, gửi lại cùng phiên bản. Giữ nguyên lịch sử. |
| Sai vai trò, phân công, mã phiếu hoặc trạng thái việc | `403` khi thiếu quyền, `404` khi mã phiếu ngoài công việc, `409` khi công việc không còn ở trạng thái cho xử lý. | Người thao tác mở lại đúng công việc và kiểm tra phân công. Không ghi quyết định hoặc giữ lượng. |

MF03-19 chuyển lượng giữ sang lượt xuất thực tế khi Admin duyệt serial. MF03-20 giải phóng vật tư chưa xuất khi hủy hoặc đóng việc. Hai luồng thuê và dịch vụ tranh lượng cuối đã được kiểm qua HTTP. [Bằng chứng MF03-23](#mf03-23) · [API duyệt và sửa phiếu](../api/API.md#service-material-quantity-review-mf03-18)

**Kiểm chứng 08/12/2026 · `TESTED`.** 4/4 ca HTTP trong nhóm phiếu vật tư đạt trên PostgreSQL tạm với TestMailbox, gồm 2 ca mới. Hai Admin duyệt bản 2 sau khi trả bản 1 nhận một `200` và một `409`; gửi lại quyết định thắng giữ nguyên revision. Hai phiếu ở hai công việc tranh SKU còn một đơn vị chỉ giữ được một lần. Phiếu còn lại vẫn chờ, dòng SKU khác không bị giữ một phần. Danh mục thuê MF01 và sổ tồn Admin phản ánh số dư sau duyệt, cả ba thiết bị vẫn khả dụng về mặt vật lý và số movement bằng 0. Worker tư vấn ghi lỗi lúc khởi tạo schema tạm như ở baseline. [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs)

<a id="mf03-19"></a>

#### MF03-19 · KTV khai serial và Admin duyệt xuất · `IMPLEMENTED`

**Tác nhân và tiền điều kiện.** KTV đang được giao và Admin đang hoạt động xử lý phiếu của đúng công việc ở `IN_PROGRESS` hoặc `REWORK`. Phiếu đã được duyệt lượng. Khi khai hoặc duyệt xuất, hệ thống kiểm chuyến trước của KTV có ghi nhận khởi hành nhưng chưa về HQ.

1. KTV gửi phiên bản đã duyệt và toàn bộ danh sách gồm `productId` nguyên dương cùng `serial` cho từng thiết bị. Mã phân biệt hoa thường, dài 1–120 ký tự sau khi bỏ khoảng trắng hai đầu, cấm ký tự điều khiển và trùng trên toàn phiếu. Số mã phải bằng lượng đã duyệt của từng SKU.
2. Hệ thống khóa SKU và thiết bị theo thứ tự ID, kiểm SKU đang hoạt động, thiết bị thuộc đúng SKU, ở `Available` và chưa bị phiếu lắp đặt hoặc dịch vụ khác giữ. Khi đủ điều kiện, hệ thống ghi người và giờ chọn, giữ từng serial và chuyển phiếu sang `IssuePending`.
3. Admin gửi phiên bản hiện tại, `approve` và `reason` tối đa 2.000 ký tự. Khi duyệt, hệ thống kiểm lại người đã chọn, trạng thái và toàn bộ serial dưới khóa. Trong một giao dịch, hệ thống chuyển phiếu và các thiết bị sang `Issued`, kết thúc giữ lượng và ghi quyết định cùng một bút toán kho có liên kết cho mỗi serial.
4. Nếu trả, Admin phải nhập lý do. Hệ thống ghi `IssueReturned`, thời điểm giải phóng tất cả serial và giữ lượng. KTV gửi toàn bộ danh sách với `expectedVersion` bằng **phiên bản bị trả + 1**. Bản mới kế thừa lý do đề nghị và lượng. Quyết định duyệt lượng vẫn tra ở bản gốc. Phiếu quay lại bước 2.

| Tình huống | Thông báo và xử lý | Tác động dữ liệu và bước tiếp |
|---|---|---|
| Trùng mã, sai trường hoặc thiếu lý do trả | `400` kèm lỗi trường, ví dụ “Mỗi serial chỉ được khai một lần.” | KTV sửa danh sách hoặc Admin bổ sung lý do rồi gửi lại. Phiếu giữ trạng thái trước đó. |
| Thiếu lượng, sai SKU, serial đã giữ hoặc mất khả dụng khi duyệt | `409` nêu lượng phải khớp từng SKU hoặc chỉ đích danh serial sai hay đã bị giữ. | Toàn bộ thao tác thất bại. Khi khai, KTV sửa danh sách. Khi duyệt, Admin có thể trả để KTV khai lại. |
| Chuyến trước còn mở hoặc người chọn đã đổi | `409` báo KTV còn chuyến chưa xác nhận về HQ hoặc serial đã giải phóng/người phụ trách đã đổi. | KTV hoàn tất chuyến thực tế rồi thử lại. Từ MF03-20, thao tác đổi người tự trả danh sách đang chờ. Admin vẫn có thể trả danh sách cũ nếu phân công đã đổi trước khi nâng cấp. |
| Gửi lặp, sai phiên bản hoặc sai trạng thái | `200` khi cùng người gửi lại cùng nội dung trên bản hiện tại. Nội dung xung đột hoặc phiên bản cũ trả `409`. | KTV hoặc Admin đọc lại chi tiết và tiếp tục từ trạng thái trả về. Gửi lặp thành công chỉ có một lượt ghi. |
| Sai phân công, vai trò hoặc mã hồ sơ | `403` khi thiếu quyền, `404` khi thiếu hồ sơ trong công việc. | Người thao tác kiểm tra phân công và mở đúng phiếu. Lịch sử và tồn giữ nguyên. |

**Giới hạn.** Backend kiểm kho chung. Mốc nhận vật tư riêng và mã kho của serial chưa có trong dữ liệu. Chủ nghiệp vụ và phụ trách kho cần chốt mốc nhận riêng ở MF03-19 trước khi nghiệm thu việc chặn theo giờ. Tranh chấp HTTP giữa MF01 và MF03 đã được kiểm trên PostgreSQL tạm. [Bằng chứng MF03-23](#mf03-23)

**Kiểm chứng 08/12/2026 · `TESTED` qua HTTP.** Nhóm phiếu vật tư đạt 6/6 trên PostgreSQL tạm với TestMailbox. Hai ca MF03-19 kiểm rollback cả phiếu khi một serial đã xuất, trả rồi khai bản mới, gửi lại quyết định và liên kết từng bút toán. Hai job dịch vụ tranh một serial chỉ một job giữ được. Ca kiểm serial do lắp đặt giữ dùng dữ liệu MF01 dựng sẵn. [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs) · [Hợp đồng API](../api/API.md#service-material-serial-selection-and-issue-review-mf03-19)

<a id="mf03-20"></a>

#### MF03-20 · Hủy phiếu, bàn giao và đóng việc · `IMPLEMENTED`

1. **Hủy phiếu.** Admin hoặc KTV hiện phụ trách mở đúng phiếu chưa xuất và gửi `expectedRevision` là revision hiện tại của phiếu cùng lý do bắt buộc, tối đa 2.000 ký tự. Hệ thống khóa công việc, ghi người hủy, lý do đã cắt khoảng trắng và giờ hủy, tăng revision, chuyển phiếu sang `Cancelled`. Serial đang chọn được ghi giờ giải phóng, lượng đã giữ được trả về số dư chung.
2. **Đổi người.** Admin đổi KTV theo quy trình phân công. Nếu phiếu đang `IssuePending`, ngay trong giao dịch phân công, hệ thống ghi quyết định trả trên phiên bản cũ, giải phóng serial và giữ lượng. Người mới bắt đầu việc rồi khai lại ở phiên bản kế tiếp hoặc hủy phiếu. Phiếu còn ở bước lượng tiếp tục với người mới. Đổi lịch cho cùng KTV giữ nguyên danh sách đang chờ.
3. **Đóng công việc.** Sau khi đủ điều kiện duyệt báo cáo cuối, Admin đóng việc. Hệ thống hủy mọi phiếu chưa xuất còn mở và ghi `JobClosedCancellation` cùng người đóng, thời điểm và lý do. Công việc chưa từng yêu cầu vật tư đóng theo quy trình báo cáo hiện hành. Trả báo cáo để làm lại vẫn giữ vật tư cho lần xử lý tiếp.
4. **Hàng đã xuất.** Lần đổi KTV hoặc đóng việc đầu tiên sau xuất ghi `ReconciliationRequired`. Admin và KTV hiện phụ trách đọc serial, người chọn và bút toán đã xuất để đối soát vật tư đã dùng, hỏng hoặc cần bàn giao. Dấu đối soát còn đọc được sau khi mở lại việc. Việc nhập kho cần xác nhận hiện trạng trong quy trình thu hồi.

| Ngoại lệ | Phản hồi | Người xử lý, dữ liệu và bước tiếp |
|---|---|---|
| Thiếu lý do, lý do quá dài hoặc revision không dương | `400` kèm lỗi trường | Người gửi sửa và gửi lại. Phiếu giữ nguyên. |
| Sai quyền hoặc phiếu thuộc công việc khác | `403` khi sai phân công/vai trò, `404` khi không tìm thấy trong công việc | Người thao tác mở đúng phiếu bằng tài khoản đang có quyền. Tồn và lịch sử giữ nguyên. |
| Revision đã đổi hoặc hủy lại khác người/lý do | `409` yêu cầu tải lại phiếu | Người gửi đọc lại chi tiết. Khi mất phản hồi, gửi lại đúng revision ban đầu và lý do bằng cùng tài khoản trả `200` với lần hủy đã ghi. |
| Yêu cầu hủy sau xuất | `409` “Phiếu đã xuất kho. Vui lòng đối soát thiết bị thực tế.” | Admin và KTV kiểm chứng từ cùng serial thực tế. Thiết bị và bút toán xuất giữ nguyên. |

**Giới hạn.** Việc ghi nhận đã bàn giao, sử dụng, hỏng hoặc nhập lại từng serial cần nghiệp vụ thực địa và bằng chứng thu hồi. Dấu đối soát ghi nhận lần đầu phát sinh nhu cầu kiểm, còn các lần đổi người và đóng việc tra ở lịch sử công việc. [API hủy và đối soát](../api/API.md#service-material-cancellation-and-reconciliation-mf03-20) · [Dữ liệu vòng đời](../architecture/DATABASE.md#mf03-20--service-material-dispositions)

**Kiểm chứng 08/12/2026 · `TESTED`.** Build Release đạt. Bốn ca HTTP trên PostgreSQL tạm với TestMailbox đạt, gồm hủy đồng thời cùng nội dung, đổi KTV rồi khai lại, đóng việc có cả phiếu đã xuất và chưa xuất, cùng hai biến thể đóng việc sửa chữa không có phiếu. Ca vật tư dựng báo cáo đã được Owner xác nhận trước khi gọi API đóng. Ca sửa chữa đi qua bước xác nhận thật của Owner trên API tạm. Chuyển đổi hồ sơ lịch sử đang có trên môi trường nghiệp vụ còn `UNVERIFIED`. [Ca vật tư](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs) · [Ca đóng việc](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.ServiceReview.cs)

<a id="mf03-21"></a>

#### MF03-21 · KTV lập, sửa phiếu vật tư và khai serial · `IMPLEMENTED`

1. KTV hiện phụ trách mở **Phiếu vật tư** từ chi tiết công việc. Danh sách phân trang và từng phiếu có URL riêng, có đường quay lại công việc. KTV xem được lịch sử cả khi việc đã đóng. Công việc đang thực hiện hoặc làm lại cho phép lập phiếu mới.
2. Chọn **Lập phiếu** để tải danh mục kho của công việc. Nhập lý do 1–2.000 ký tự, chọn ít nhất một SKU đang hoạt động và lượng nguyên dương cho từng dòng. Một SKU chỉ được xuất hiện một lần. Gửi thành công mở chi tiết phiếu chờ duyệt lượng. Người gửi, ID công việc, thời gian và tên vật tư lấy từ hệ thống.
3. Khi Admin trả lượng, KTV đọc lý do, chỉnh bản đã điền sẵn và gửi lại cùng mã phiếu theo số phiên bản đang xem. Khi Admin duyệt lượng, màn hình hiện lượng đã giữ và ô khai serial theo SKU. Mỗi dòng nhập một serial, đủ lượng đã duyệt, tối đa 120 ký tự/mã, không trùng trên phiếu. Nếu danh sách serial bị trả, gửi bản kế tiếp theo MF03-19. **Cập nhật trạng thái** đọc lại quyết định, các bản cũ nằm trong lịch sử.

| Tình huống | Phản hồi và xử lý | Tác động |
|---|---|---|
| Thiếu lý do, trùng SKU, số lượng hoặc serial sai | Form hiện lỗi ở lý do hoặc dòng tương ứng. KTV sửa rồi gửi. | Chưa gửi yêu cầu đến kho. |
| Danh mục đang tải, rỗng, tải lỗi hoặc SKU ngừng hoạt động | Khóa gửi khi chưa có danh mục dùng được. KTV bấm **Thử lại** khi lỗi tải hoặc chọn lại SKU sau lỗi 422. | Bản nháp vẫn thuộc đúng người, công việc và phiên bản phiếu. |
| Mất phản hồi hoặc nhấn gửi hai lần | Khóa nút khi gửi, giữ nội dung và khóa gửi trong thẻ. KTV thử lại cùng phiếu. Nếu nội dung đã đổi sau lúc máy chủ ghi phiếu, có thể mở phiếu đã ghi để kiểm tra. | Một khóa chỉ tạo một phiếu trong công việc. |
| Quyết định đã đổi hoặc serial mất khả dụng | Backend trả 409. KTV chọn **Đọc lại phiếu** và xử lý theo bản hiện hành. Khi mất phân công, API trả 403. | Giao dịch thất bại giữ nguyên dữ liệu kho. |
| Rời form đang nhập | Hộp thoại cho phép tiếp tục nhập hoặc rời hồ sơ. Mở lại cùng form trong thẻ sẽ khôi phục bản nháp. | Gửi thành công xóa bản nháp. |

**Phạm vi.** KTV gửi lệnh đề nghị, sửa và khai serial. Admin duyệt qua API hiện hành; giao diện Admin thuộc MF03-22. Tồn kho, lượng giữ và bút toán xuất tuân theo MF03-17 đến MF03-20. [API danh mục và phiếu](../api/API.md#service-job-material-requests-mf03-17)

**Kiểm chứng 08/12/2026 · `TESTED`.** 1/1 ca HTTP danh mục đạt trên PostgreSQL tạm và TestMailbox, gồm SKU ngừng hoạt động và KTV khác. Frontend đạt 8/8 ca Vitest fixture. Edge gọi Backend thật qua harness dùng DB tạm cùng SMTP giả. Ca trình duyệt dựng sẵn công việc và hàng trong kho, thao tác lập phiếu, Admin trả qua API, KTV sửa, Admin duyệt lượng qua API, KTV đọc lịch sử và khai serial. Đã kiểm bố cục 1440/768/390 px, bản nháp, khóa gửi, lỗi tải danh mục và mất phản hồi. [Ca HTTP danh mục](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs)

<a id="mf03-22"></a>

#### MF03-22 · Admin duyệt phiếu vật tư theo công việc · `IMPLEMENTED`

**Tác nhân và điều kiện.** Admin mở **Phiếu vật tư** từ công việc dịch vụ hoặc URL trực tiếp. Hệ thống lấy mã công việc, Farm, Zone nếu có, người đề nghị, SKU, lượng, serial và phiên bản từ hồ sơ. Quyết định mới yêu cầu công việc ở `IN_PROGRESS` hoặc `REWORK` và phiếu đang chờ đúng bước. Ghi chú tối đa 2.000 ký tự, bắt buộc có nội dung sau khi bỏ khoảng trắng nếu trả phiếu.

1. Chọn phiếu và đọc bản hiện hành. **Lịch sử phiếu** hiển thị các bản trước, mã người quyết định, thời điểm và lý do. Khi phiếu chờ duyệt lượng, Admin chọn **Duyệt giữ số lượng** để giữ đủ lượng từng SKU hoặc **Trả đề nghị số lượng** để KTV sửa.
2. KTV khai serial theo lượng đã duyệt. Khi phiếu chờ xuất, Admin đối chiếu serial rồi chọn **Duyệt xuất serial** hoặc **Trả danh sách serial**. Form gửi số phiên bản đang xem và khóa cả hai nút trong lúc ghi. Trả danh sách sẽ nhả serial và giữ lượng cho KTV khai lại. Duyệt thành công ghi một bút toán cho mỗi serial trong cùng giao dịch.
3. Từ serial đã xuất, mở **Chứng từ xuất** để đọc SKU, serial, mã người xuất, thời điểm và lý do. Tải lại URL vẫn mở đúng chứng từ. Breadcrumb về đúng phiếu hoặc công việc. Việc cấp quyền thiết bị và chốt serial trên hợp đồng thuộc luồng thay thiết bị.

| Tình huống | Phản hồi và người xử lý | Dữ liệu và bước tiếp theo |
|---|---|---|
| Trả phiếu khi ghi chú trống | Form báo “Nhập lý do trả phiếu.” Admin bổ sung ghi chú. | Chưa gửi quyết định. |
| Tab cũ hoặc kho thiếu lượng/serial | Sau 409, màn hình đọc lại phiếu. Nếu đã có quyết định, Admin thấy người và thời gian ghi. Nếu phiếu vẫn chờ, Admin thấy lý do kho từ API. | Lượt bị từ chối không ghi quyết định. Admin xem kết quả hoặc trả cho KTV sửa. |
| Mất phản hồi sau khi gửi | Màn hình đọc lại kết quả. Nếu đọc lỗi, hiện “Chưa đọc được kết quả. Tải lại phiếu để kiểm tra quyết định.” | Quyết định có thể đã ghi. Khóa thao tác cho tới khi đọc được phiếu. |
| Mất quyền duyệt | API trả 403. Màn hình khóa quyết định và đọc lại hồ sơ. Nếu còn quyền xem, Admin có thể xem kết quả. Nếu mất cả quyền đọc, màn hình hiển thị lỗi truy cập. | Lệnh bị từ chối không đổi kho. Admin kiểm tra lại quyền. |
| URL chứng từ sai | Màn hình báo “Chứng từ không thuộc phiếu vật tư này.” Nếu ID thuộc phiếu nhưng lịch sử trả rỗng, báo “Không tìm thấy bút toán xuất kho.” | Chỉ đọc. Admin quay về phiếu và chọn chứng từ từ đúng serial. |

**Nguồn truy vết.** FE dùng `ServiceMaterialReview`, `ServiceMaterialRequests` và `ServiceIssueMovement`. BE dùng `ServiceMaterialRepository` và `InventoryRepository.HistoryAsync`. [Tranh chấp kho giữa lắp đặt và dịch vụ](#mf03-23) · [API chứng từ xuất](../api/API.md#service-issue-receipt-lookup-mf03-22)

**Kiểm chứng 08/12/2026 · `TESTED`.** Build FE và BE Release đạt. FE đạt 13/13 ca trong `tests/service-material-request.test.jsx` với fixture. Ca Edge `e2e/service-material-request.spec.js` đạt trên API thật, PostgreSQL tạm và SMTP giả ở 1440/768/390 px. Hai Admin đọc cùng phiếu, tab cũ nhận 409 và thấy đúng người đã trả lượng. KTV sửa lượng rồi khai lại serial sau khi bị trả. Khi chặn phản hồi sau commit, DB ghi đúng một quyết định duyệt xuất và một bút toán cho serial. Mở chứng từ qua ID, tải lại, Back và breadcrumb đều về đúng hồ sơ. Phản hồi 403 mất quyền duyệt được mô phỏng. Lượt này dùng công việc dựng sẵn theo Farm và thiết bị, chưa kiểm hồ sơ có Zone.

<a id="mf03-23"></a>

#### MF03-23 · Tranh chấp kho giữa MF01 và MF03 · `TESTED`

1. Với một đơn vị SKU còn khả dụng, Admin duyệt đồng thời báo cáo thuê MF01 và lượng đề nghị MF03. Hai giao dịch cùng chờ khóa SKU trong PostgreSQL. Một lệnh trả 200, lệnh còn lại trả 409 kèm SKU thiếu. Hồ sơ bị từ chối vẫn chờ duyệt. Kho giữ một đơn vị, khả dụng bằng 0, chưa ghi bút toán xuất. Admin kiểm tra lại tồn hoặc trả đề nghị để sửa.
2. Với hai đơn vị cùng SKU, công việc lắp đặt và công việc dịch vụ mỗi bên đã giữ một đơn vị. Hai KTV gửi cùng serial. Một lệnh trả 200, lệnh còn lại trả 409 nêu serial bị giữ. KTV nhận 409 gửi lại bằng serial thứ hai. Admin duyệt xuất cả hai, sau đó gửi lại cùng phiên bản và quyết định để mô phỏng mất phản hồi. Lắp đặt trả 204, dịch vụ trả 200 và trả về mã chứng từ. Hai mã bút toán giữ nguyên, mỗi serial thuộc đúng một công việc, lượng giữ và khả dụng đều bằng 0.
3. Khi Admin đóng việc có cả phiếu đã xuất và phiếu đang giữ serial, phiếu chưa xuất chuyển sang `Cancelled` và nhả vật tư. Phiếu đã xuất giữ bút toán và được đánh dấu `ReconciliationRequired`. Công việc không có phiếu đóng được sau khi Owner xác nhận báo cáo đã sửa và Admin duyệt. Trước và sau xuất, hệ thống giữ nguyên liên kết phân bổ, serial theo Zone và serial cấp Farm. Kiểm quyền Mission cho UAV/Gateway vẫn cho phép đúng Farm và từ chối Farm khác.

**Bằng chứng 08/12/2026.** Build Release đạt và 5/5 ca tích hợp đạt trên PostgreSQL tạm với TestMailbox. Các lệnh tranh kho, duyệt xuất và đóng việc đi qua HTTP của Backend. Fixture dựng hồ sơ thuê và lắp đặt ban đầu. Quyền Mission được kiểm trực tiếp bằng `IMissionRepository.EnsureRentalAsync`. Bước này kiểm quy tắc hiện hành. Kiểm trình duyệt ba vai trò thuộc MF03-30. [Hai ca tranh kho và gửi lại](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.SharedStock.cs) · [Đóng việc có phiếu](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceMaterialRequestTests.cs) · [Đóng việc không có phiếu](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.ServiceReview.cs)

### 6.4. KTV chẩn đoán tại Farm

1. Ghi khởi hành, đến Farm, bắt đầu thao tác và kết thúc thao tác theo chuyến được giao. Xác minh lại Farm, Zone, vị trí, serial, SKU và phạm vi hợp đồng trước khi tác động thiết bị. Báo lệch hiện trạng cho Admin. Với hồ sơ chưa rõ serial, ghi từng hạng mục được kiểm tra, liên kết thiết bị khi xác minh được.
2. Ghi kết quả theo hạng mục gồm quan sát, kết nối, nguồn, cấu hình, số đo và nguyên nhân nếu xác định được. Phân loại cấu hình sai, sửa được tại chỗ, cần thay serial hoặc chưa thể xử lý. Nếu thiết bị hoạt động bình thường và không tái hiện được lỗi, ghi kiểm tra và bằng chứng. Nếu triệu chứng vẫn còn hoặc nguyên nhân chưa rõ, giữ hạng mục chưa giải quyết.
3. Chọn mục 7, 8 hoặc 9 theo kết quả. Mọi lần thao tác ghi KTV, chuyến, thời điểm, thiết bị và kết quả. Nếu hiện trường ảnh hưởng an toàn, KTV dừng thao tác trong phạm vi ảnh hưởng và báo Admin. Giữ các hoạt động khác theo điều kiện vận hành hiện hành.

## 7. Sửa chữa không thay serial

1. KTV sửa cấu hình, kết nối, nguồn hoặc phần cứng phù hợp với phạm vi công việc. Ghi cấu hình trước/sau, linh kiện đã dùng nếu có, nguyên nhân, thời gian và người thực hiện. Nếu chỉ kiểm tra và xác nhận đang vận hành bình thường, ghi đúng hành động kiểm tra.
2. Giữ cùng serial, liên kết hợp đồng, định danh SensorNode/Channel và lịch sử. Nếu cần cấp phiên bản cấu hình mới, dùng cơ chế cấu hình/ACK tương ứng của MF02 và truy vết phiên bản. Thay linh kiện bên trong chỉ là sửa tại chỗ khi thiết bị vật lý theo serial vẫn là thiết bị cũ.
3. Chạy kiểm tra kết nối, vận hành và xác nhận dữ liệu sau thao tác. Thử lại khi chưa đạt. Khi đạt, khóa bằng chứng cuối cho phạm vi đã kiểm và nộp báo cáo. Nếu phải dừng khi còn lỗi, áp dụng mục 9.

Ca hiện hữu `VerifyElectronicRentalRepairAsync` kiểm sửa tại chỗ có giấy, Owner xác nhận, Admin đóng sự cố, không tạo legacy assignment hay movement kho. Kiểm thử MF03 mới phải giữ các bất biến đó và thay điều kiện nộp giấy bằng chứng cứ điện tử. [Ca tích hợp MF01/MF03](../../tests/FarmMonitoring.IntegrationTests/Consultations/OnlineConsultationReportTests.cs#L2477-L2522)

## 8. Thay thế serial cùng SKU

### 8.1. Từ chẩn đoán đến xác nhận vật lý

1. Xác định serial cũ theo setup thuê điện tử hiện hành và hạng mục công việc. Kiểm serial mới khác serial cũ, khớp SKU, đã duyệt xuất, đúng KTV/chuyến/HQ, chưa dùng, chưa hoàn trả, còn tốt và tương thích cấu hình. Guard theo chủ hợp đồng, Farm, phạm vi Farm/Zone và kỳ hiệu lực hiện hành. Thiết bị cấp Farm giữ phạm vi Farm và tập Zone phụ thuộc hợp lệ. Thiết bị cấp Zone giữ đúng Zone.
2. Trước khi tháo, kiểm chuyến bay đang chạy, lịch đặt chỗ và tình huống phục hồi có dùng UAV/Gateway/target bị ảnh hưởng. Nếu đang bay hoặc cần phục hồi an toàn, chờ kết thúc an toàn. Với lịch sắp chạy phụ thuộc thiết bị, Admin xử lý lịch cạnh tranh theo MF02. Các Mission khác tiếp tục theo phạm vi. Ghi ý định thay và giữ quyền sử dụng serial đã cấp cho lần thay này. Nếu chưa chắc tháo được, giữ hồ sơ ở bước chuẩn bị.
3. KTV ghi serial cũ, vị trí, `removedAt`, tình trạng và người đang giữ thiết bị. Quyền thu vận hành của serial cũ kết thúc tại `removedAt`, kể cả khi chưa lắp spare. Khi lắp, ghi `installedAt`, vị trí, cặp setup/serial và tiêu thụ đúng spare của chuyến một lần. Lưu tình trạng chờ thu của serial lỗi. Nếu tháo/lắp bị gián đoạn hoặc mất phản hồi, ghi phần đã thực hiện và đối soát theo mục 8.2.
4. Đồng bộ mapping thiết bị đúng Farm/Zone qua cơ chế MF02. Với SensorNode mới, tạo hoặc liên kết đúng node vật lý, đúng các Channel và danh mục phép đo, Gateway/đăng ký và phiên bản cấu hình. Với Sensor Gateway mới, chuyển đăng ký sensor tương ứng theo scope, giữ nguyên định danh của các sensor chưa thay. Với UAV Gateway hoặc UAV mới, cập nhật cặp thiết bị và các liên kết được phép. Tránh can thiệp Mission đã chạy. Bản ghi firmware cần ACK phiên bản/hash khi cơ chế MF02 yêu cầu. Từ lúc lắp tới khi duyệt cuối, liên kết này chỉ phục vụ cấu hình và kiểm thử trong phạm vi công việc. Target vận hành tiếp tục loại thiết bị này cả sau khi ACK.
5. MF02 kiểm theo mục 10 trên đúng serial và phiên bản cấu hình. KTV đính kết quả đạt vào báo cáo, Owner xác nhận đúng phiên bản rồi Admin duyệt cuối. Lần duyệt thành công mở quyền vận hành cho serial mới từ thời điểm duyệt. Khi chưa đạt, KTV sửa và kiểm lại. Mẫu thử mang mục đích `InstallationTest` suốt vòng đời.

### 8.2. Quyền kiểm thử, duyệt vận hành và đối soát

- **Khoảng chờ nghiệm thu.** Liên kết vật lý theo phiên bản trỏ về cùng dòng `ElectronicRentalFarmSerial` hoặc `RentalInstalledSerial`. Quyền thử gắn với công việc, Farm/Zone, serial mới và cấu hình. Từ lúc tháo đến trước duyệt cuối, cả hai serial đều ngoài phạm vi thu vận hành mới của dòng thuê. Các số đo, grant và lịch sử hợp lệ trước tháo tiếp tục truy về serial cũ.
- **Chốt khi nghiệm thu.** Admin chốt phiên bản mapping đã được test và Owner xác nhận. Trong cùng transaction, kiểm lại phiên bản, hiện trạng, bằng chứng MF02 và quyền thuê, mở quyền mới một lần từ mốc duyệt, chốt cặp serial trong lịch sử thuê, ghi quyết định và đóng sự cố khi đủ phạm vi. Lúc duyệt, tránh ghi đè mapping mới hơn hoặc chốt thay serial lần thứ hai. Tác vụ phát sự kiện cấu hình/thông báo có khóa chống trùng, được ghi cùng giao dịch và phát sau commit. Các thao tác ngoài DB dùng retry theo phiên bản và có trạng thái chờ đồng bộ.
- **Giao dịch lỗi hoặc timeout.** Nếu lỗi trước commit, DB hoàn tác thay đổi mapping, tiêu thụ spare và ledger. Với lệnh hiện trường MF03-34, revision cũ trả xung đột. KTV đọc lại mốc đã ghi trước khi thao tác tiếp. Duyệt cuối cùng nội dung có thể gửi lại. Nếu hiện trường đã tháo/lắp, lưu bằng chứng tác nghiệp hoặc đối soát trên hồ sơ khi kết nối lại. Hồ sơ cho thấy serial đã tháo, đã lắp và bằng chứng kiểm tra theo phương án. Không dùng rollback DB để suy ra đã lắp lại serial cũ.
- **Owner phản ánh, Admin trả hoặc test thất bại.** Giữ trạng thái nghiệm thu chưa hoàn tất. Nếu serial mới vẫn lắp, giữ liên kết phản ánh hiện trạng và cờ lỗi/chờ xử lý theo kết quả kiểm. Nếu cần tháo thay lại, KTV ghi thao tác bù có serial, thời điểm và kiểm thử mới. Đóng phiên mapping trước và mở phiên kế tiếp đúng thực thu. Nếu lắp lại serial cũ, ghi lượt lắp thực tế, kiểm lại và đi qua cùng vòng Owner xác nhận, Admin duyệt cuối trước khi mở quyền. Giữ mọi mốc, dữ liệu, movement và quyết định đã phát sinh.

MF03-34 triển khai thay trên phương án dịch vụ, dùng phiếu xuất cùng SKU và cơ chế ACK/kiểm thử chung với MF02. Chi tiết trường dữ liệu và phạm vi đã triển khai ở [MF03-34](#mf03-34). Chuyến bổ sung để xử lý thiết bị phải thay tiếp khi chưa nghiệm thu và thu kho ngoại lệ thuộc MF03-35 (mục 9 và mục 21.6). [Thay legacy](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L49-L112) · [Spare và thiết bị lỗi MF01](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs#L401-L467) · [Liên kết node và channel](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs#L166-L319)

```mermaid
flowchart TD
    A["Chẩn đoán thiết bị tại Farm"] --> B{"Xử lý được với serial hiện tại?"}
    B -- "Có" --> C["Kiểm tra hoặc sửa tại chỗ, giữ serial"]
    B -- "Cần thay" --> D{"Có spare cùng SKU đã xuất và đủ điều kiện?"}
    B -- "Chưa khả thi" --> W["Ghi phần còn lỗi và kế hoạch xử lý tiếp"]
    D -- "Thiếu hoặc sai phạm vi" --> W
    D -- "Đủ" --> E{"Đã an toàn để tháo và đổi?"}
    E -- "Chưa" --> X["Chờ kết thúc an toàn hoặc điều phối lại"]
    X --> E
    X -- "Phải kết thúc lượt" --> W
    E -- "Có" --> F["Ghi tháo/lắp, dừng quyền cũ và cấp quyền kiểm thử"]
    F --> G["Đồng bộ cấu hình và xác minh ACK khi áp dụng"]
    G --> H{"Kiểm thử phạm vi đạt?"}
    C --> H
    H -- "Đạt" --> I["Lưu bằng chứng cuối và nộp báo cáo"]
    H -- "Còn khắc phục được" --> A
    H -- "Cần lượt khác" --> W
```

## 9. Không đủ thiết bị và chuyến bổ sung

1. Nếu thiếu serial/vật tư, điều kiện làm việc không an toàn, hết thời gian hoặc lỗi chưa khắc phục được, KTV lưu kết quả từng hạng mục, thao tác đã thực hiện, serial đã dùng, serial lỗi đã tháo hoặc còn tại Farm, căn cứ test và nguyên nhân dừng. Tạo báo cáo tiến độ hoặc biên bản kết thúc lượt, giữ các hạng mục chưa đạt để xử lý tiếp.
2. Thông báo Admin và đề xuất ngày/quãng thời gian quay lại, nhu cầu bổ sung và hạng mục cần test. Hiển thị tiến độ cho FarmOwner. Giữ sự cố `WAITING_FOLLOW_UP` hoặc mở theo trạng thái tương thích. Báo cáo tiến độ không mở nghiệm thu hoàn tất. Việc đã đạt giữ bằng chứng. Lần sau phải kiểm lại hạng mục nếu cấu hình hoặc phạm vi đã đổi.
3. KTV kết thúc thực địa và về HQ kể cả khi sửa chưa xong. Admin dùng cùng hồ sơ `ServiceJob`, lên chuyến tiếp theo có số thứ tự, KTV, lịch, scope và kho riêng của chuyến. Kiểm lại ngày, chuyến trước đã về, quyền, nguồn kho và hai bước duyệt nếu cần. Lịch sử chuyến trước giữ nguyên.
4. Nếu có thể xử lý từ xa và Admin chấp nhận, ghi xử lý qua quyền công việc, giới hạn đúng hạng mục và xác minh lại. Thay vật lý hoặc thu thiết bị cần mốc thực địa/thực thu. Nếu phải dừng hẳn vì hết quyền thuê hoặc vượt phạm vi chính sách, chuyển Admin đối soát theo mục 18 và 21, giữ kết quả thực tế.

Mẫu có thể dùng lại là `InstallationFieldRepository.ScheduleAsync` với điều kiện chuyến trước đã về, kiểm lịch và lưu chuyến mới. Ràng buộc `ServiceJobConfiguration` hiện giữ một công việc cho một sự cố. Thiết kế giữ quan hệ đó và thêm nhiều chuyến dưới cùng công việc. [Lịch chuyến bổ sung](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs#L20-L70) · [Ràng buộc công việc](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceJobConfiguration.cs#L10-L27)

<a id="mf03-24"></a>

### MF03-24 · Nguồn dữ liệu cho lịch quay lại của nhiệm vụ lắp đặt · `DESIGNED`

Phạm vi là chuyến kế tiếp của cùng `InstallationJob`. Admin và KTV đang được giao có thể đọc dữ liệu hiện trường. KTV lập hoặc sửa đề xuất trong bản nháp. Chỉ Admin duyệt, trả báo cáo hoặc chốt chuyến. Kiểm quyền trước khi trả thông tin về kho, tuyến hoặc lịch. KTV khác, AE và FarmOwner không được đọc qua API hiện trường này.

1. **Chọn hồ sơ.** Lấy chuyến thật có `Number` cao nhất trong job. Ghép `InstallationReport.JobId` và `FieldTripId` với chuyến đó, chọn bản hiện hành theo revision. Trước khi nộp, đọc dữ liệu hiện trường của chuyến và bản nháp của chính KTV. Khi nộp báo cáo chưa hoàn thành, KTV phải gửi ảnh, lý do và `proposedReturnVisitAt`. Ghi chú và lý do tối đa 4.000 ký tự mỗi trường. Báo cáo lắp mới có phạm vi thiếu yêu cầu giờ đề xuất còn ở tương lai.
2. **Xác định lượng cần quay lại lắp.** Với lắp mới, khi đang soạn dùng cùng quy tắc `InstallationCompletionScope.CalculateShortages` như lúc nộp. Chỉ đếm thiết bị đạt và được xác nhận vị trí, cùng dòng, Zone, loại, SKU và phạm vi. Hai serial thay nhau ở cùng điểm chỉ tính một lần. Sau khi nộp, đọc `FieldSnapshotJson.Shortages` theo đúng phiên bản. Dòng có `Missing = 0` không cần cấp vật tư. Nếu toàn bộ dòng bằng 0, báo cáo chưa hoàn thành vẫn có thể cần chuyến để xử lý phần việc khác.
3. **Đối chiếu kho theo loại báo cáo.** Với snapshot có bảng thiếu, cộng lượng còn thiếu theo SKU, đối chiếu phần giữ của chính phương án, serial còn hiệu lực, lỗi chưa thay và số dư dùng chung từ `RentalStock.Balances`. Dùng phép tính lượng cần giữ thêm của `ReserveSupplementQuantitiesAsync` ở chế độ đọc. Lịch chính thức có thể được chốt trước khi duyệt cấp lượng; quyền xuất phát còn phụ thuộc serial thực xuất. Với snapshot cũ hoặc nhánh bổ sung thiết bị, mở rộng Zone, chuyển đổi cây trồng có `Shortages == null`, lần từ lỗi chưa có `ReplacementStockSerialId` qua serial tới SKU, đọc `SupplementRequestedAt` và `SupplementReservedAt`. Khi lỗi còn thiếu giữ kho, Admin chờ kho cấp rồi kiểm lại.
4. **Kiểm một giờ ứng viên.** Lấy cơ sở, thời lượng chuẩn bị và làm việc từ kế hoạch chuyến trước khi phù hợp; dùng điểm đến theo loại yêu cầu hiện hành. Lắp mới dùng vị trí hoặc tâm ranh từ khảo sát đã duyệt; bổ sung thiết bị và mở rộng Zone dùng Farm; chuyển đổi cây trồng dùng tuyến trong báo giá. Kiểm các giới hạn hợp đồng/Zone tương ứng. Cần cả tuyến đi và về. Giờ bắt đầu chuẩn bị bằng giờ hẹn trừ thời gian đi và chuẩn bị; giờ về dự kiến bằng giờ hẹn cộng thời gian làm việc và về. Kiểm khoảng này với `TechnicianCalendar.ConflictAsync`, loại job đang xét, xét lịch khảo sát, lắp, thu hồi và dịch vụ theo ngày Việt Nam. Kiểm riêng `ReturnedAt` của **chuyến thật** ở job đang xét.
5. **Trả kết quả.** Trước khi duyệt, ngày ứng viên chỉ để KTV chọn khi làm báo cáo. Sau khi duyệt bản có bảng thiếu, chỉ xét đúng `ProposedReturnVisitAt`. Khi tạo chuyến, `ScheduleAsync` kiểm lại revision, trạng thái, mốc về, giờ hẹn và lịch KTV. Chuyến có phạm vi thiếu lưu `SupplementSourceReportId`. Chỉ lệnh chốt chuyến thêm trip, cập nhật lịch job và thông báo KTV. Đọc gợi ý không sửa quyết định, giữ người/hàng hoặc tạo Service Job.

| Tình huống | Kết quả và người xử lý |
|---|---|
| Sai job/report/trip hoặc báo cáo lịch sử, đã hoàn thành, đã có chuyến mới | Kiểm quyền và quan hệ hồ sơ trước. Trả lỗi quyền hoặc hồ sơ theo API hiện hành; người đọc mở đúng hồ sơ hoặc lịch chuyến mới. |
| Chưa xác nhận về HQ, chỉ có giờ về dự kiến | `needsScheduling`, để trống ngày gợi ý. KTV vẫn tự nhập giờ đã thống nhất với khách để nộp báo cáo. Sau khi KTV xác nhận về, Admin kiểm lại giờ đó để lập chuyến. |
| Thiếu căn cứ tính SKU, chưa đủ lượng khả dụng/đã giữ tương ứng | `needsScheduling` kèm SKU hoặc dữ liệu thiếu nếu xác định được. Admin kiểm tra phiếu kho. Chỉ đọc số dư hiện tại, không giả định ngày nhập hàng. |
| Thiếu cơ sở, vị trí, thời lượng hoặc thiếu một chiều tuyến đường | `needsScheduling` kèm dữ liệu còn thiếu. Admin kiểm tra nguồn và tính lại. |
| KTV bận, giờ chuẩn bị đã qua, ngoài hạn hoặc không còn giờ phù hợp trong khoảng tìm | `needsScheduling` khi hết ứng viên. Admin và KTV thống nhất lại giờ. Với bản đã duyệt có bảng thiếu, Admin dùng `trip/revise-schedule` với đúng revision, report và lý do 1–2.000 ký tự sau khi bỏ khoảng trắng. KTV gửi bản mới để Admin duyệt. |

**Bằng chứng và bàn giao 08/12/2026.** Ca B9.9 của harness đã ghi nhận đồng bộ một phần, còn một thiết bị thiếu, quay lại trên chuyến số 2 và kiểm lại toàn Farm. Ca PostgreSQL `B133_equipment_supplement_does_not_create_a_new_survey_checklist` đã đạt, gồm bước xác nhận KTV rảnh sau khi về HQ. Lượt MF03-24 chạy lại 2/2 ca `InstallationCompletionScopeTests`. Ví dụ thiếu dữ liệu serial: dòng cần 5, danh sách thiết bị rỗng, kết quả vẫn giữ đúng loại và thiếu 5. Backend GET của MF03-25 đã `IMPLEMENTED` và `TESTED` bằng harness PostgreSQL/TestMailbox. UI MF03-26 đã `TESTED` trên Edge với API giả lập. MF03-27 đã kiểm chốt chuyến từ Edge với Backend thật trên PostgreSQL tạm. [Báo cáo](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Reports.cs) · [Lập chuyến, gợi ý và thống nhất lại giờ](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs) · [Kiểm số thiếu](../../tests/FarmMonitoring.UnitTests/Installations/InstallationCompletionScopeTests.cs)

<a id="mf03-25"></a>

### MF03-25 · Truy vấn gợi ý giờ quay lại chỉ đọc · `IMPLEMENTED` · `TESTED`

**Tác nhân và tiền điều kiện.** Admin hoặc KTV đang được giao, đã đăng nhập và qua kiểm tra scope job. Chỉ xem job `WAITING_SUPPLEMENT`, chuyến thật mới nhất, báo cáo chưa hoàn thành mới nhất của chuyến đó đã được Admin duyệt, có snapshot, có `ReturnedAt` thực tế và giờ đã duyệt còn ở tương lai.

**API và validation.** `GET /api/installation-jobs/{jobId}/field-work/return-visit-suggestion`; không có body/query. Response `data` gồm `status`, `proposedReturnVisitAt`, `reason`. `suggested` mang giờ đã duyệt và reason null; `needsScheduling` mang giờ null và lý do. Scope được kiểm trước khi trả thông tin. KTV khác/AE/FarmOwner ngoài scope không đọc được.

1. Đọc chuyến và báo cáo revision hiện hành của cùng job; từ chối quyền hoặc trả `needsScheduling` nếu thiếu trạng thái, snapshot, xác nhận về HQ hay giờ còn hiệu lực.
2. Tính thiếu kho theo snapshot/report hiện hành và số dư có thể dùng; xử lý riêng snapshot có `shortages` và nhánh lỗi chưa thay không có bảng thiếu.
3. Preview chuyến từ kế hoạch hiện hành, đòi hỏi tuyến đi/về, rồi kiểm toàn khoảng bận của KTV gồm thời gian chuẩn bị, di chuyển, làm việc và về HQ.
4. Nếu tất cả điều kiện đạt, trả chính giờ hẹn đã duyệt; nếu bất kỳ đầu vào hoặc điều kiện nào thiếu, trả `needsScheduling` kèm lý do để Admin/KTV xử lý. Lệnh chốt chuyến vẫn chạy guard ghi và kiểm lại trạng thái, revision, kho, lịch, tuyến và mốc về.

| Ngoại lệ | Kết quả và người xử lý | Dữ liệu/tiếp nối |
|---|---|---|
| Sai job hoặc người đọc ngoài scope | HTTP quyền/hồ sơ theo guard hiện hành; Admin kiểm phân công | Không thay đổi dữ liệu; mở job đúng sau khi quyền hợp lệ |
| Báo cáo/trip chưa đạt tiền điều kiện, chuyến chưa về HQ hoặc giờ hết hạn | `needsScheduling` với timestamp null và nguyên nhân; KTV xác nhận chuyến về hoặc Admin trả report để thống nhất lịch mới | Không ghi; đọc lại sau khi cập nhật luồng được phép |
| Hết kho, thiếu dữ liệu tuyến, tuyến lỗi hoặc lịch KTV xung đột | `needsScheduling` với timestamp null và lý do; Admin kiểm kho/tuyến/lịch, KTV phối hợp khách khi cần đổi giờ | Không giữ kho hay lịch; thao tác lập chuyến vẫn recheck |
| Kho hoặc lịch đổi sau GET | Gợi ý có thể không còn hiệu lực; lệnh chốt theo quy trình hiện hành từ chối/xử lý xung đột | GET không đổi trip, revision, notification, hold hay fault reservation; tải lại gợi ý |

**Bằng chứng.** `dotnet build FarmMonitoring.slnx --no-restore` đạt 0 warning/0 error. Harness `scripts/Test-Postgres.ps1` chạy trên PostgreSQL tạm/TestMailbox: `B09_scopes_field_work_keeps_calendar_locked_and_reserves_replacement` đạt 1/1. Ca kiểm quyền, chưa duyệt/chưa về HQ, thiếu kho, ServiceJob làm KTV bận rồi đóng, tuyến lỗi, gợi ý lặp và đối chiếu trạng thái trước/sau GET. Routing dùng fixture `AsymmetricRouting`; kho và hồ sơ được seed trong database dùng một lần. Không xác minh với API/database nghiệp vụ hoặc UI.

**Giới hạn và truy vết.** GET là ảnh chụp điều kiện hiện tại; không phải giữ chỗ và có thể lỗi thời trước lúc lưu. Nguồn là `InstallationFieldController`, `FieldReturnVisitSuggestion`, `InstallationFieldRepository.Supplements`, `InstallationJobRepository` và `PaidInstallationWorkflowTests`. Frontend MF03-26 dùng GET này ở bước lập lịch sau duyệt.

<a id="mf03-26"></a>

### MF03-26 · Hiển thị gợi ý trong lịch chuyến quay lại · `IMPLEMENTED` · `TESTED` (Edge, API giả lập)

**Tác nhân và tiền điều kiện.** Admin hoặc KTV đang được giao mở Installation Job ở `WAITING_SUPPLEMENT`, report chưa hoàn thành hiện hành đã duyệt và chuyến hiện hành đã xác nhận về HQ. Bản nháp report ban đầu vẫn lưu giờ KTV đã thống nhất; GET MF03-25 chỉ dùng để đánh giá giờ trong giai đoạn lập chuyến bổ sung.

1. Mở tab Báo cáo của nhiệm vụ, rồi mở phần gợi ý. Admin cũng có thể mở từ Thiết bị, KTV từ Sự cố và dự phòng. Frontend gọi GET khi chuyến đã về trụ sở và nhiệm vụ chờ bổ sung. Backend kiểm tra báo cáo hiện hành.
2. Hiện giờ `suggested` theo giờ Việt Nam hoặc thông báo `needsScheduling` cùng lý do. Nếu GET lỗi, hiện lỗi và cho tải lại; response chưa có dữ liệu không tự điền giờ.
3. Trong form lịch của Admin, nút “Dùng giờ gợi ý” chép giờ vào lịch đang soạn khi giờ không bị khóa. Nếu report thiếu đã duyệt khóa giờ, tiếp tục dùng đúng giờ report. Người dùng phải chạy bước tính lịch/kiểm khả dụng trước khi lưu chuyến.
4. KTV được giao xem cùng kết quả nhưng không được lập chuyến; lịch chỉ được tạo qua thao tác có quyền Admin và Backend kiểm lại điều kiện.

| Ngoại lệ | Thông báo/người xử lý | Tác động dữ liệu và bước tiếp nối |
|---|---|---|
| `needsScheduling` | Hiện lý do; Admin kiểm kho/tuyến/lịch, KTV phối hợp thống nhất giờ khi cần | Không đổi draft, report, trip hay kho; xử lý theo luồng hiện có rồi tải lại |
| Lỗi mạng/API | Hiện lỗi và thao tác thử lại | Không gửi thao tác ghi; tải lại GET |
| Response không có data hoặc timestamp | Hiện trạng thái chưa có gợi ý; giữ nguyên giờ đang soạn | Không tự điền; người dùng nhập theo thỏa thuận và tiếp tục bước xác nhận lịch |
| Người dùng đóng/mở phần gợi ý hoặc chuyển job | Hủy GET đang chạy khi rời khu vực gợi ý. Bản nháp gắn với job, chuyến và phiên bản báo cáo | Giữ giờ đang soạn khi chuyển tab cùng phiên bản. Đổi hồ sơ hoặc báo cáo thì tải đúng dữ liệu của ngữ cảnh mới |

**Bằng chứng.** Build Vite đạt. Edge với API giả lập đã kiểm Admin ở 1440 px (áp dụng giờ, giữ bản nháp khi chuyển tab, thử lại và kết quả rỗng), Admin ở 768 px (giờ khóa), KTV ở 390 px (thiếu kho, chỉ xem). Cả ba ca chỉ gửi GET. Ảnh cục bộ trong repo Frontend tại `.local/mf03-26-edge/`. MF03-27 đã kiểm chốt chuyến trên Backend thật của harness. Thiết bị vật lý còn `UNVERIFIED`.

**Giới hạn và truy vết.** Khối đề xuất ban đầu vẫn dùng giờ nhập trong report draft; gợi ý từ Backend xuất hiện sau khi report được duyệt và chuyến đã về HQ, đúng tiền điều kiện MF03-25. Không thay đổi hành vi tạo chuyến hoặc guard phía Backend.

<a id="mf03-27"></a>

### MF03-27 · Chốt chuyến theo giờ duyệt mới nhất

1. KTV đã gửi báo cáo chưa hoàn thành. Admin duyệt báo cáo và KTV xác nhận về trụ sở. Khi mở gợi ý, Admin thấy giờ hẹn nếu kho, tuyến và lịch KTV còn phù hợp.
2. Nếu cần đổi giờ, Admin gửi lý do qua `trip/revise-schedule`. KTV thống nhất với khách và gửi phiên bản mới. Trong lúc chờ duyệt, lệnh lập chuyến bị từ chối. Sau duyệt, Admin tính tuyến và kiểm lịch cho giờ mới.
3. Khi chốt, Backend kiểm revision và giờ trong báo cáo. Với bảng thiếu đã duyệt, giao dịch khóa các SKU còn thiếu theo thứ tự mã, đối chiếu lại tồn bằng cùng phép tính với GET. Nếu kho và lịch còn hợp lệ, Backend thêm chuyến số kế tiếp, liên kết báo cáo nguồn, ghi các mốc kế hoạch và gửi thông báo cho KTV qua Web và email. Việc cấp hàng vẫn qua quy trình duyệt kho.

| Ngoại lệ | Thông báo, người xử lý | Tác động và bước tiếp theo |
|---|---|---|
| Hết hàng sau khi xem | HTTP 409 nêu SKU, số cần và số khả dụng. Admin phối hợp kho bổ sung rồi mở lại gợi ý. | Không tạo chuyến, giữ thêm kho hoặc phát thông báo. |
| KTV vừa có lịch khác hoặc giờ gửi khác giờ đã duyệt | HTTP 409 nêu xung đột. Admin kiểm lịch hoặc trả báo cáo để thống nhất lại với khách. | Giữ nguyên chuyến cũ. Chỉ chốt sau khi điều kiện đạt và đúng phiên bản. |
| Gửi lại lệnh đã thành công | HTTP 409 do revision hoặc trạng thái đã đổi. Admin xem chuyến mới trong cùng nhiệm vụ. | Một chuyến bổ sung và một thông báo cho mỗi kênh. |

**Bằng chứng.** `TESTED` với ca PostgreSQL tạm `B09_scopes_field_work_keeps_calendar_locked_and_reserves_replacement`. Ca kiểm tồn và lịch đổi sau gợi ý, trả và duyệt phiên bản mới, liên kết báo cáo nguồn, gửi lặp và số thông báo của KTV. Edge đạt 1/1 với Backend thật qua `MF03_RETURN_VISIT_FIXTURE=1` trên PostgreSQL tạm. Admin thấy giờ cũ hết hạn, yêu cầu đổi lịch và chốt chuyến 2 theo báo cáo 2 sau khi KTV gửi lại và Admin duyệt qua API. Nhiệm vụ 1, chuyến đầu 1, báo cáo đầu 1. Routing và email dùng fixture. Kịch bản xuyên suốt từ danh mục công khai còn `UNVERIFIED` do dừng ở màn đăng sản phẩm trước MF03-27.

## 10. Kiểm thử bằng dữ liệu cảm biến/UAV

1. KTV chọn hạng mục cần test. Backend tạo lượt test theo công việc và chuyến với snapshot serial/setup, Farm/Zone, Gateway, Node, Channel, cấu hình và thời điểm kiểm. Kiểm mục tiêu đúng phạm vi đã giao. Kiểm kết nối, vận hành và số đo mới của từng Channel cần kiểm. Ghi chất lượng, thời điểm đo, đơn vị, Gateway, ID bản ghi và mức đạt tương ứng. Số đo phải đến từ cấu hình và serial đang kiểm sau thời điểm thao tác cấu hình/thay. Với loại thiết bị không có Channel, kiểm vận hành theo phạm vi thiết bị và ghi phép kiểm không áp dụng cùng căn cứ.
2. Nếu cần UAV, tổ chức Mission/lượt bay kiểm tra kỹ thuật gắn với lượt test MF03 và KTV có quyền công việc. Áp dụng guard thiết bị, lịch, quyền thuê theo Farm/Zone, điều kiện an toàn MF02, công tác đang được phép và trạng thái bay/phục hồi. Sử dụng cùng cơ chế giữ lịch UAV/Gateway và xác nhận thiết bị. Backend không mô phỏng kết quả bay thay cho chứng cứ thực tế. Chuyến kiểm tra hợp lệ trong công tác sửa lỗi không trừ ba chuyến định kỳ 08:00, 12:00, 16:00 giờ Việt Nam và không tạo dịch vụ trả phí, khoản thu hoặc PayOS. Nếu lịch/thiết bị không sẵn sàng, ghi lý do và chọn lại lịch hoặc dùng kiểm tra tại chỗ nếu đáp ứng tiêu chí đã xác nhận.
3. Đánh dấu lượt thử và dữ liệu test theo mục đích kiểm thử. Dùng cơ chế snapshot và xác minh của MF01/MF02. Không gắn nhầm `InstallationJobId` lịch sử chỉ để qua guard. Thống nhất với MF02 cách nhận diện lượt test MF03 và loại số đo test ra khỏi dashboard/alerts vận hành, giữ số đo vận hành gửi hợp lệ theo hợp đồng. Mở quyền thử với đúng thiết bị được giao để chuẩn bị/sửa. Quyền test không cấp quyền thu vận hành cho cả Farm mới hoặc mở lại quyền thuê đã hết.
4. Lưu mọi attempt, kết quả từng hạng mục, lỗi, thời gian, số đo, log/biên nhận và lần retry. KTV có thể sửa và chạy lại. Một lần bay thất bại ghi vào lịch sử của công việc, không yêu cầu một báo cáo Admin riêng cho mỗi lần. Gói bằng chứng cuối dùng kết quả đạt mới nhất còn hiệu lực cho từng hạng mục, hoặc lượt tổng hợp cuối xác nhận đủ phạm vi. Một lần fail mới hơn hoặc thay đổi setup/cấu hình làm mất hiệu lực phép kiểm liên quan cho tới khi test lại đạt. Báo cáo hoàn tất lưu snapshot và ID kết quả được dùng.
5. **UNVERIFIED** cho firmware, phần cứng, ACK trên thiết bị thật và bay thực địa MF03. Nhóm MF02 cung cấp bằng chứng phiên bản firmware, giao tiếp thiết bị, Gateway/Channel/serial xuyên suốt, retry, số đo mới và các sự kiện an toàn ở ca tích hợp thực tế. Test mô phỏng Backend/Frontend kiểm hợp đồng phần mềm và không xác nhận kết quả thực địa.

`InstallationFieldRepository` đã có chuẩn bị/retry, kiểm tính hiện hành của snapshot và điều kiện đủ kết quả đạt. `FlightReservation` có lock chung và trạng thái test đang giữ lịch. MF02 có luồng dịch vụ UAV riêng. Kiểm thử MF03 dùng lại các cơ chế vận hành và tách mục đích để giữ chính sách chuyến định kỳ. [InstallationTest](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Testing.cs#L154-L298) · [Khóa giữ lịch bay](../../src/FarmMonitoring.Infrastructure/Repositories/Missions/FlightTestRepository.cs#L8-L20) · [MF02, dịch vụ UAV](MF02.md#demo-by-role) · [Handover thử thu thập và sync](../devices/HANDOVER_MF02_BACKEND_DELTA.md)

`IMPLEMENTED / UNTESTED` tại working tree đã đọc cho điểm vào bay kiểm tra thu hồi B9.8. `MissionService.CreateRetrievalAsync` gắn hồ sơ thu hồi và mục đích `RENTAL_RETRIEVAL_CHECK`. `RentalRetrievalRepository` giới hạn phạm vi thực địa, kiểm bằng chứng từ Mission và số đo vận hành. MF03 có thể dùng chung cách cấp quyền KTV theo hồ sơ và guard bay, với ngữ cảnh công việc MF03 và bằng chứng kiểm thử theo mục này. Chưa có bằng chứng kiểm thử xác định được cho phần B9.8 mới xuất hiện trong lượt audit. [Tạo Mission kỹ thuật thu hồi](../../src/FarmMonitoring.Application/Features/Missions/Services/MissionService.cs#L36-L46) · [Guard và bằng chứng chuyến kiểm tra](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalRetrievalRepository.Flights.cs#L58-L99)

## 11. Nghiệm thu điện tử

1. KTV lưu báo cáo hoàn tất khi tất cả hạng mục đã xử lý và test đạt. Báo cáo gồm Farm, Zone, sự cố, công việc/chuyến, KTV và mốc thời gian, serial lỗi, nguyên nhân/hiện tượng, việc đã làm, linh kiện, serial mới và snapshot mapping nếu thay, ảnh tùy chọn, test đạt cuối, tham chiếu lần thử/công tác trước, tình trạng thiết bị mang về và hạng mục chưa giải quyết nếu có. Dùng báo cáo tiến độ cho hồ sơ còn hạng mục chưa giải quyết.
2. Khi nộp, Backend kiểm `expectedRevision`, quyền KTV, phạm vi, tính nhất quán của bằng chứng và trạng thái. Lưu snapshot bất biến theo phiên bản, mở vòng chờ FarmOwner và thông báo. Nhánh điện tử dùng bằng chứng test và xác nhận đã xác thực, bỏ yêu cầu `SignedAgreement` và `SignedHandover` của nhánh giấy. Hiển thị serial trước/sau, Zone, phép kiểm đạt, phần ghi nhận thiết bị lỗi và thời điểm.
3. FarmOwner xem đúng báo cáo mới nhất. Chọn xác nhận hoạt động hoặc phản ánh chưa đạt. Cả hai lưu danh tính, thời gian server, report ID/revision và nội dung xác nhận hoặc lý do phản ánh. Khi có phản ánh, Admin đọc và chỉ định xử lý lại, từ xa hoặc thực địa tùy khả năng. Không tự duyệt hay đóng hồ sơ khi chờ phản hồi. [Điểm cần xác nhận về thời hạn](#21-danh-sách-quyết-định-nghiệp-vụ-chưa-được-xác-nhận)
4. Admin chỉ duyệt thành công khi đúng report revision đã được Owner xác nhận, bằng chứng vẫn hợp lệ, các hạng mục đạt và dữ liệu thiết bị khớp. Admin có thể trả báo cáo mới nếu cần làm rõ, bắt buộc lý do. Báo cáo trả bước xử lý lại, sự cố vẫn mở và phiên xác nhận cũ chỉ có giá trị lịch sử. Phản ánh/return và xử lý lại giữ mapping đúng thực tế theo mục 8.
5. KTV nộp phiên bản tiếp theo sau khi hoàn tất yêu cầu sửa. Thay đổi nội dung báo cáo bắt đầu vòng xác nhận Owner mới. Bằng chứng test có thể được tham chiếu lại khi scope, cấu hình, thiết bị và điều kiện vẫn đúng và lý do trả chỉ cần sửa nội dung. Admin duyệt xong ghi kết quả và chốt lịch sử thay serial trong một giao dịch. Không ký lại hợp đồng điện tử, kích hoạt lại, lập hợp đồng hay thu thêm tiền thuê vì thay cùng SKU trong phạm vi này.

```mermaid
flowchart TD
    A["KTV hoàn tất xử lý và kiểm thử đạt"] --> B["Nộp báo cáo phiên bản mới"]
    B --> C["Mở vòng nghiệm thu gắn với báo cáo"]
    C --> D{"Quyết định khi chờ Owner"}
    D -- "Owner xác nhận" --> E{"Admin duyệt phiên bản đã xác nhận?"}
    D -- "Owner phản ánh chưa đạt" --> F["Admin xem phản ánh, giao xử lý lại"]
    D -- "Admin trả báo cáo có lý do" --> G["KTV nhận lý do trả"]
    E -- "Duyệt" --> H["Chốt báo cáo, lịch sử serial và sự cố"]
    E -- "Trả báo cáo có lý do" --> G
    F --> I["Giữ lịch sử, xử lý lại hoặc sửa nội dung"]
    G --> I
    I --> A
```

## 12. Trả thiết bị lỗi và hoàn kho

1. KTV bắt đầu về HQ khi hoàn tất thao tác thực địa hoặc đã ghi nhận lý do kết thúc lượt chưa xong. Tại HQ, mở manifest do Backend sinh từ serial xuất và serial cũ đã tháo/chờ thu. Đối chiếu tất cả theo serial và tình trạng thực tế. Tách thời điểm mốc về của KTV, thời điểm thực nhận và lần kiểm tra chất lượng nếu các mốc khác nhau.
2. Serial mới đã lắp tiếp tục ở Farm, giữ trạng thái đã xuất/đang phục vụ. Spare tốt chưa dùng chỉ về `Available` khi thực thu hợp lệ và còn đủ điều kiện, dùng lại quy tắc MF01. Thiết bị hỏng thực thu đưa vào `Damaged` hoặc `WaitingRepair` theo quy trình kho, ngoài khả dụng tới khi kiểm tra đạt và người có quyền ghi quyết định. Nếu thiếu/chưa thu, giữ trạng thái bàn giao còn mở và ghi vị trí/lý do nếu biết. Thiết bị đang sử dụng hoặc thiếu không làm tăng tồn khả dụng.
3. Ghi mốc về kèm manifest đúng phiên bản. Kiểm lặp serial, ngoài danh sách, sai tình trạng, tác nhân và mốc thực thu trước khi ghi. Cùng transaction ghi mốc và các movement có đủ bằng chứng. Nếu nhận kho sau, người nhận xác nhận từng bản ghi còn mở. Dùng khóa theo movement/serial và ràng buộc chỉ xử lý một lần cho mỗi sự kiện. Lỗi giữa chừng hoàn tác cả lượt. Retry không tăng số lượng hai lần. Thiếu biên nhận thì giữ ngoài tồn khả dụng.
4. Lưu nguồn xuất, việc sử dụng, cặp serial, KTV chuyển giao, người nhận, tình trạng trước/sau, mốc và kết quả kiểm tra. Kho xử lý theo điều kiện thực thu độc lập với ngày Admin duyệt báo cáo. Công việc có thể chốt sửa chữa trong khi hồ sơ còn dòng thiết bị thiếu cần theo dõi riêng. Chính sách đóng đầu việc thiếu, bồi thường thuộc mục 21.

Mẫu MF01 `TransitionAsync` gọi `FinishStockReturnAsync` cùng transaction. Tình trạng `missing` giữ phát sinh ngoài khả dụng, còn release khi thực thu hợp lệ. `ReceiveStockAsync` xử lý nhận muộn, `InventoryRepository.ChangeStatusAsync` kiểm điều kiện đưa đồ lỗi về khả dụng. Candidate hiện tại bị giới hạn theo công tác lắp, cần nối thêm serial lỗi từ hợp đồng đang phục vụ và kiểm quyền kho MF03. [Chuyển mốc về](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.cs#L224-L242) · [Manifest và nhận sau](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs#L470-L553) · [Đổi trạng thái kho](../../src/FarmMonitoring.Infrastructure/Repositories/Equipment/InventoryRepository.cs#L353-L391)

```mermaid
sequenceDiagram
    actor O as FarmOwner
    actor A as Admin
    actor T as KTV
    participant B as Backend
    participant W as Kho
    participant M as MF02
    O->>B: Báo sự cố theo Farm, Zone hoặc serial
    B-->>A: Gửi hồ sơ cần tiếp nhận
    A->>B: Giao KTV và chốt lịch công tác chung
    B-->>T: Thông báo công việc
    opt Công tác cần thiết bị hoặc spare
        T->>B: Đề xuất số lượng và SKU
        A->>B: Duyệt số lượng
        B->>W: Kiểm và giữ số lượng đủ điều kiện
        T->>B: Khai serial sau mốc được nhận
        A->>B: Duyệt xuất serial
        B->>W: Ghi xuất serial cho chuyến
    end
    T->>B: Ghi các mốc và chẩn đoán tại Farm
    alt Sửa tại chỗ
        T->>B: Ghi việc đã làm và giữ serial
    else Thay cùng SKU đủ điều kiện
        T->>B: Xác nhận tháo, lắp và phạm vi serial
        B->>W: Ghi đã dùng spare và thiết bị lỗi chờ thu
        B->>M: Cập nhật liên kết kiểm thử và triển khai cấu hình
        M-->>B: Ghi nhận cấu hình và ACK khi áp dụng
    else Chưa xử lý được
        T->>B: Ghi hạng mục chưa xử lý
    end
    opt Có hạng mục cần kiểm thử
        loop Kiểm và xử lý lại trong phạm vi
            T->>B: Khởi tạo lần kiểm thử
            B->>M: Yêu cầu kiểm tra dữ liệu hoặc Mission kỹ thuật
            M-->>B: Trả bằng chứng gắn serial và lần thử
        end
    end
    alt Đạt toàn bộ phạm vi
        T->>B: Nộp báo cáo phiên bản mới
        par Nghiệm thu hồ sơ
            B-->>O: Mời xem đúng phiên bản
            alt Owner xác nhận
                O->>B: Xác nhận vận hành
                alt Admin duyệt
                    A->>B: Duyệt đúng phiên bản
                    B->>B: Chốt kết quả, mở quyền vận hành nếu thay serial và ghi lịch sử
                    B-->>T: Thông báo hoàn tất
                else Admin trả
                    A->>B: Trả báo cáo kèm lý do
                    B-->>T: Yêu cầu xử lý lại
                end
            else Owner phản ánh
                O->>B: Gửi lý do chưa đạt cho phiên bản này
                B-->>A: Thông báo phản ánh
                A->>B: Điều phối xử lý lại
            else Admin trả khi chờ Owner
                A->>B: Trả báo cáo kèm lý do
                B-->>T: Yêu cầu xử lý lại
            end
        and Về HQ và đối chiếu
            T->>B: Xác nhận về HQ với manifest
            B->>W: Ghi nhận thực thu và đối chiếu serial
        end
    else Chưa đạt, cần kết thúc lượt
        T->>B: Gửi tiến độ và đề xuất chuyến tiếp
        T->>B: Xác nhận về HQ với manifest
        B->>W: Ghi nhận thực thu và đối chiếu serial
        A->>B: Điều phối chuyến bổ sung khi đủ điều kiện
    end
```

## 13. Trạng thái sự cố, công tác, nghiệm thu và thiết bị

Các tên dưới đây là đề xuất cho trạng thái mới hoặc giá trị hiển thị. Chọn cách lưu theo thực thể sở hữu và giữ giá trị API cũ cho client legacy. Tránh lưu nhiều cờ biểu diễn cùng một sự kiện.

- **Sự cố.** Source có `OPEN`, `RESOLVED`. Đề xuất `OPEN` khi báo, `TRIAGED` sau tiếp nhận, `IN_SERVICE` khi có xử lý, `WAITING_FOLLOW_UP` khi lượt kết thúc còn hạng mục, `AWAITING_ACCEPTANCE` khi có báo cáo hoàn tất, `RESOLVED` sau Admin duyệt. Phản ánh/trả đưa về xử lý phù hợp. Reopen hiện có đưa legacy về `OPEN`. Lịch sử phục vụ vẫn đọc được khi đổi trạng thái theo phạm vi quyền hiện hành. [Entity hiện tại](../../src/FarmMonitoring.Domain/Entities/Maintenance/DeviceIncident.cs#L3-L22) · [Reopen hiện tại](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L90-L114)
- **Công việc và chuyến.** `ServiceJob` hiện có `ASSIGNED`, `IN_PROGRESS`, `REPORT_SUBMITTED`, `OWNER_CONFIRMED`, `REWORK`, `CLOSED`. Đề xuất thêm diễn tiến chờ lượt bổ sung ở công việc và quản lý chuyến theo `PLANNED` → `READY_TO_DEPART` → `TRAVELING` → `AT_FARM` → `WORKING` → `WORK_ENDED` → `RETURNING` → `RETURNED_HQ`. Mốc đi/về do server ghi. `WORK_ENDED` đi kèm kết quả lượt `COMPLETE` hoặc `FOLLOW_UP_REQUIRED`. Việc chưa về giữ khóa lịch kể cả khi báo cáo đã chốt. Lịch sau đã chốt vẫn kiểm lại trước khi khởi hành. [Job status hiện có](../../src/FarmMonitoring.Domain/Entities/Maintenance/ServiceJob.cs#L3-L21) · [Mốc chuyến MF01](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.cs#L180-L242)
- **Vòng nghiệm thu.** Đề xuất `AWAITING_OWNER` → `OWNER_CONFIRMED` → `APPROVED`. Nhánh `DISPUTED` hoặc `RETURNED` giữ quyết định/lý do. Khi nộp báo cáo mới, vòng mới có ID riêng và vòng trước vẫn tra cứu được. Tại một thời điểm chỉ một vòng mới nhất được quyết định. Báo cáo tiến độ có loại riêng và không đi vào chuỗi này. [Xử lý báo cáo hiện hữu](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L48-L93) · [Mẫu vòng có phiên bản MF01](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Acceptance.cs#L57-L76)
- **Thiết bị và mapping.** Tồn kho tiếp tục dùng `Available`, `Issued`, `Damaged`, `WaitingRepair`, `Retired`. Cờ thực địa có thể biểu diễn `INSTALLED`, `FAULT_REPORTED`, `REMOVED_PENDING_RECEIPT`, `NOT_RECOVERED`, `RECEIVED`. Tình trạng lỗi/dữ liệu và bàn giao không tự đổi kỳ thuê. Phiên thay có thể là `PREPARED`, `PHYSICALLY_REPLACED`, `FINALIZED` hoặc `SUPERSEDED` khi có thao tác bù. Mapping theo `validFrom`/`validTo`, cờ sẵn sàng theo ACK và kết quả kiểm. `PHYSICALLY_REPLACED` chưa đồng nghĩa với nghiệm thu. [Enum kho hiện có](../../src/FarmMonitoring.Domain/Entities/Equipment/InventoryDevice.cs#L3)

## 14. Đề xuất entity, database, API và Frontend

### 14.1. Entity và dữ liệu

- **Tiếp nhận và hạng mục.** Mở rộng `DeviceIncident` với `reportedZoneId`, `detectedAt`, loại triệu chứng, phân loại ảnh hưởng và revision. Giữ dữ liệu gốc do FarmOwner báo. Dưới `ServiceJob` thêm hạng mục chẩn đoán gồm phạm vi, setup/serial xác định sau, loại kết quả, thao tác, test và đầu việc còn lại. Nếu hồ sơ chỉ có Farm/Zone, thông tin điện tử chỉ bắt buộc khi phân giải được dòng thuê để tác động thiết bị hoặc có quyết định nghiệm thu liên quan. `InstalledZoneId` tiếp tục là phạm vi thiết bị. Điều chỉnh ràng buộc nguồn hiện hành theo dữ liệu mới, giữ các hàng legacy. [Check nguồn của sự cố](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/DeviceIncidentConfiguration.cs#L8-L32) · [Check nguồn và unique của job](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceJobConfiguration.cs#L10-L27)
- **Công tác dùng chung.** Mở rộng thực thể chuyến đang dùng ở MF01 để có quan hệ tới `ServiceJob`. Mỗi chuyến có đúng một loại hồ sơ nguồn và số thứ tự duy nhất trong hồ sơ đó. Dùng FK tường minh và ràng buộc loại nguồn, giữ link hiện có cho lắp đặt/thu hồi. Giữ `ScheduledAt`/`ScheduledEndAt` và lịch sử cũ cho tương thích. Viết đa nguồn lịch trên `TechnicianCalendar` và tái sử dụng mốc `departedAt`, `arrivedAt`, bắt đầu/kết thúc thao tác, `returnStartedAt`, `returnedAt`. [Mô hình chuyến hiện tại](../../src/FarmMonitoring.Domain/Entities/Installations/InstallationFieldWork.cs#L3-L22)
- **Kho và thiết bị.** Mở rộng chứng từ chuẩn bị, giữ lượng, serial cấp và manifest để tham chiếu chuyến MF03 cùng SKU/HQ. `InstallationStockReport` đang nối bắt buộc `InstallationJob` và `RentalStockHold`. Tổng quát nguồn chứng từ và yêu cầu giữ kho trước khi gọi, sử dụng chung sổ `StockMovement`, các khóa tồn và điều kiện khả dụng. Chuẩn bị MF03 dùng nhu cầu đã duyệt của công việc, không tạo hold bán hàng/hợp đồng hay phiếu lắp giả. Manifest liên kết nguồn xuất và bản ghi thu hồi serial cũ khác nguồn. [Mô hình stock report](../../src/FarmMonitoring.Domain/Entities/Installations/InstallationStockReport.cs#L3-L45) · [Quy tắc khả dụng theo serial](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs#L447-L499)
- **Thay thiết bị và quyền.** Phiên thay điện tử lưu ID dòng thuê, setup cũ/mới, stock serial cũ/mới, chuyến/hạng mục, người xác nhận, mốc tháo/lắp, thời điểm hiệu lực mapping, trạng thái ACK/test, lý do và thời điểm chốt. Có ràng buộc đúng một scope Farm/Zone, một mapping hiện hành trên dòng thuê, một serial vật lý không cấp trùng, không chồng khoảng hiệu lực. Khi chuyển binding, chỉ đóng đúng các binding của thiết bị thay. Có thể tồn tại nhiều cảm biến vật lý trên node dùng chung ở mô hình hiện tại. Khi đó giữ `SensorNodeId` nếu phần cứng node vẫn là node cũ, tạo/phiên bản hóa binding cho các Channel bị thay và giữ nhận diện serial của từng phép đo. Nếu thay chính node vật lý, dùng ID của node mới. [Mô hình setup và binding](../../src/FarmMonitoring.Domain/Entities/Installations/InstallationFieldWork.cs#L24-L58)
- **Kiểm thử và nghiệm thu.** Lượt test giữ config/version, mục đích, kết quả từng hạng mục, liên kết `MissionId` nếu có và snapshot quyền. Mở rộng `ServiceReport` với loại báo cáo, phiên bản, snapshot bất biến, nhiều hạng mục/bằng chứng test và nhiều lần thay. Giữ `ReplacementId` legacy là tham chiếu một lần thay cho client cũ. Vòng nghiệm thu liên kết `reportId`, `reportRevision`, outcome, actor, thời điểm, nội dung xác nhận, phản ánh và cách xử lý. Dùng khóa duy nhất `jobId + revision` cho báo cáo và một vòng đang mở hợp lệ theo công việc. [Ràng buộc báo cáo hiện có](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServiceReportConfiguration.cs#L8-L31)
- **Tính nhất quán.** Dùng `ExpectedRevision` hoặc version của chứng từ trong workspace. Chốt báo cáo kiểm cả job revision, report revision, round và phiên mapping liên quan. Dùng khóa thao tác có phạm vi theo tác nhân/hồ sơ cho các lệnh dễ gửi lại. Lặp cùng khóa/cùng nội dung trả kết quả cũ. Cùng khóa khác nội dung xung đột. Dùng transaction, FK restrict, unique index và cùng thứ tự khóa với các luồng lịch/kho/flight hiện hành. Đề xuất lưu thời gian UTC và actor server, không nhận actor do client tự khai. Áp dụng không phá hủy dữ liệu cho migration về sau và bổ sung ca đọc, ghi dữ liệu cũ.

### 14.2. Hợp đồng API đề xuất

`J` dưới đây là `/api/service-jobs/{jobId}`. Các route và trường ghi **đề xuất** chưa thuộc hợp đồng đang phục vụ. Bằng chứng của từng nhóm đến MF03-27 được ghi ở [mục đối chiếu](#mf03-28). Mở rộng DTO và serializer sao cho client legacy tiếp tục hoạt động. Các thao tác danh sách dùng phân trang và lọc phạm vi trước khi đếm.

- **Tiếp nhận hiện có.** FarmOwner tra hợp đồng và serial qua `GET /api/device-incidents/reportable-contracts` và `GET /api/device-incidents/reportable-contracts/{id}/devices`. `POST /api/device-incidents` và `GET /api/device-incidents/{id}` trả chi tiết cùng bốn trường triệu chứng tùy chọn. `GET /api/device-incidents` trả danh sách tóm tắt theo quyền. Hành động khả dụng theo hồ sơ còn `PENDING`. [Hợp đồng API](../api/API.md#device-incident-intake)
- **Hiện có, mở rộng giao việc.** Admin dùng `POST /api/device-incidents/{id}/jobs` và `POST J/assignment`. DTO nhận `type`, `technicianId`, `scheduledAt`, `note`, `expectedRevision` cùng các trường tùy chọn `scheduledEndAt`, `rentalDeviceAssignmentId` và `reopen`. `tripPlan` hoặc ID/phiên bản phương án lịch là **đề xuất**. `GET /api/operations/calendar` và `GET /api/operations/available-technicians` dùng chung. **Đề xuất** `POST /api/device-incidents/{id}/triage` để lưu phạm vi/ảnh hưởng và `POST J/trips/preview`, `GET J/trips`, `POST J/trips` để xem thử, tra cứu và lập lượt tiếp. `POST J/trips/{tripId}/transitions/{step}` nhận revision, ảnh nếu cần, lý do kết thúc chưa đạt hoặc manifest. Dùng chung xử lý `depart`, `arrive`, `start-work`, `finish-work`, `start-return`, `finish-return`. Giữ `/start` hiện hữu cho hồ sơ cũ. [Controller job](../../src/FarmMonitoring.Api/Controllers/Maintenance/ServiceJobsController.cs#L10-L29) · [Job DTO](../../src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceJobService.cs#L7-L8) · [Controller lịch](../../src/FarmMonitoring.Api/Controllers/Maintenance/OperationsController.cs#L20-L24)
- **Vật tư theo công việc · `IMPLEMENTED`.** `J/material-requests` có danh mục sản phẩm, tạo/đọc phiếu, sửa lượng, duyệt/trả lượng, khai serial, duyệt/trả xuất và hủy. Các bước duyệt dùng `expectedVersion`. Hủy phiếu dùng `expectedRevision`. Mỗi serial đã xuất có `issueMovementId`. [Hợp đồng vật tư](../api/API.md#service-job-material-requests-mf03-17)
- **Đề xuất, nhận lại theo chuyến.** MF03-35 còn chờ quy tắc đối soát thực thu. KTV xác nhận manifest ở transition về HQ. Luồng nhận trễ dùng thao tác nhận kho chung với `tripId`, `serialId`, tình trạng thực nhận, lý do và version. Kho trả danh sách serial đã xuất, trạng thái dùng/thực thu, và lỗi theo serial nếu validation thất bại.
- **Đề xuất theo chuyến (thiết kế ban đầu).** MF03-34 đã thay phần route đổi serial bằng lựa chọn theo việc và bốn bước trên phương án dịch vụ ở [API hiện hành](../api/API.md#mf03-34--thay-serial-trên-hợp-đồng-điện-tử). Phần đề xuất ban đầu gồm các route sau. `POST J/trips/{tripId}/work-items` lưu hạng mục, thao tác, bằng chứng và trạng thái còn vướng. `GET J/trips/{tripId}/replacement-options?workItemId=…` chỉ trả serial đã cấp còn hợp lệ, đúng cùng SKU. `POST J/trips/{tripId}/replacements` ghi xác nhận vật lý theo `workItemId`, `oldSetupId`, `newStockSerialId`, `expectedRevision`, mốc tháo/lắp và ghi chú, dùng khóa thao tác. Trả phiên mapping, trạng thái chờ ACK/kiểm thử, danh sách việc cần làm tiếp. Giữ `POST J/replacements` legacy với hành vi hiện hữu và dùng route gắn chuyến cho workflow điện tử. [Controller thay hiện hữu](../../src/FarmMonitoring.Api/Controllers/Maintenance/ServiceReplacementsController.cs#L10-L17) · [Contract thay legacy](../../src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceReplacementService.cs#L7)
- **Đề xuất, kiểm thử.** `GET/POST J/trips/{tripId}/tests` xem và tạo attempt, nhận danh sách hạng mục, phiên mapping/cấu hình và loại phép kiểm. Hỗ trợ retry theo attempt, trạng thái an toàn, truy vấn bằng chứng đã lọc quyền. MF02 nhận scope test và mục đích được backend cấp. Không dùng cờ client để tăng quyền thiết bị, tạo dịch vụ trả phí hoặc điều khiển khấu trừ lịch định kỳ.
- **Hiện có, mở rộng báo cáo/duyệt.** `GET/POST J/reports`, `GET J/reports/{id}`, `POST J/confirm-operation`, `POST J/approve`, `POST J/return`. KTV nộp `signedHandover` và hai kết quả kiểm tra sau khi thực hiện phương án có `signedAgreement`. Owner xác nhận, Admin duyệt hoặc trả bằng `{expectedRevision,reportId,note}`. **Đề xuất** bổ sung loại báo cáo, `tripId`, hạng mục, test IDs, phiên mapping và định danh vòng nghiệm thu `roundId`/`reportRevision`. **Đề xuất** `POST J/dispute-operation` cho Owner và `POST J/resolve-dispute` cho Admin. Bước resolve ghi cách xử lý, công việc/chuyến tiếp theo nếu cần. [Controller hiện hữu](../../src/FarmMonitoring.Api/Controllers/Maintenance/ServiceReportsController.cs#L11-L31) · [Report DTO và validator](../../src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceReportService.cs#L8-L27) · [Quy ước API dự án](../api/API.md)
- **Phản hồi và lỗi.** Dùng envelope, `traceId`, ID hồ sơ và revision hiện hành theo quy ước dự án. `400` cho payload sai, `401` chưa xác thực, `403` sai vai trò/phạm vi, `404` ID không tồn tại, `409` sai bước, cạnh tranh, khóa chuyến hoặc phiên bản cũ, `422` điều kiện nghiệp vụ như sai SKU/phạm vi. Trả thao tác có thể tiếp tục phù hợp quyền. Với `409`, giao diện giữ bản nháp, tải lại trạng thái và yêu cầu người thao tác đối chiếu trước khi gửi lại. API thiết bị giữ kiểu xác thực MF02, phân biệt với JWT người dùng.

### 14.3. Frontend theo vai trò

- **FarmOwner.** Mở rộng `DeviceIncidentsPage` và điểm vào từ Farm/Zone/Mission. Cho báo khi chưa biết thiết bị, giữ bản nháp theo hồ sơ, tự điền phạm vi từ nguồn đã biết và kiểm lại khi đổi Farm/hợp đồng. Trang chi tiết cho xem ảnh theo nhu cầu, lịch, timeline, trạng thái mất dữ liệu, báo cáo đúng revision và nút xác nhận/phản ánh theo quyền trả về từ Backend.
- **Admin.** Dùng danh sách sự cố, lịch công tác chung, chi tiết ảnh hưởng và phiếu kho dùng chung. Hiển thị KTV bận, vì sao không chọn được, giờ đi/về dự kiến và thực tế. Có khối duyệt lượng, duyệt serial, thư mục báo cáo theo phiên bản, xử lý phản ánh, quyết định có lý do và thao tác lên chuyến bổ sung. Phân biệt “đã thay vật lý”, “chờ ACK/test”, “chờ nghiệm thu” và “còn serial chưa thu”.
- **KTV.** Mở rộng `ServiceJobsPage` và dùng lại thành phần công tác/kho của MF01. Màn chi tiết có ngữ cảnh hiển thị thường trực, mốc chuyến, hạng mục, lựa chọn serial do API lọc, bằng chứng/attempt và xác nhận về HQ. Hiển thị sớm lỗi cấu hình, SKU, scope hoặc version. Nếu cần gửi lại khi mạng gián đoạn, áp dụng khóa thao tác và đối soát trước khi cho phép lặp thao tác vật lý. Hiển thị nhóm giấy theo workflow của hồ sơ, nhóm điện tử theo dữ liệu báo cáo và quyền.
- **Điều hướng và lỗi.** Trang sự cố, công việc, chuyến và vòng nghiệm thu mở trực tiếp theo URL hoặc reload. Giữ phân trang/bộ lọc khi quay lại, dùng bảng/biểu mẫu/breadcrumb, trạng thái tải/rỗng/lỗi sẵn có. Tải ảnh hoặc test log theo nhu cầu. Khi ẩn nút do quyền hoặc trạng thái, hiển thị lý do phù hợp. Kiểm luồng desktop và mobile với cùng contract Backend.

Đối chiếu điểm vào hiện tại trước khi triển khai. [Routes](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/config/appRoutes.js#L9-L10) · [Sự cố](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/pages/app/DeviceIncidentsPage.jsx#L44-L116) · [Công việc](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/pages/app/ServiceJobsPage.jsx#L26-L38) · [Kế hoạch có giấy](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/components/app/ServicePlan.jsx#L10-L36) · [Báo cáo và quyết định](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/components/app/ServiceReports.jsx#L18-L62)

## 15. Những thành phần source có thể tái sử dụng

### 15.1. MF03 đang có

- **Tiếp nhận theo serial điện tử — `IMPLEMENTED / TESTED`.** `DeviceIncidentRepository.ReportableContractsAsync`, `ReportableDevicesAsync` và `CreateAsync` chọn nhánh điện tử theo cặp `RentalContractId`/`StockSerialId`, đối chiếu thiết bị được cấp và quyền, lưu electronic rental, setup, Zone lắp và mã serial. `ReportableRentalEquipment.ElectronicDevices` lấy liên kết setup theo scope Farm/Zone, kể cả thiết bị lỗi đủ điều kiện báo. UAV/UAV Gateway dùng phạm vi Farm trong response, sensor/Sensor Gateway sử dụng Zone còn kỳ hạn. `EnsureMissionAsync` giới hạn theo người tạo, Farm và thiết bị. Ca `VerifyElectronicRentalRepairAsync` kiểm không nhận serial ngoài phạm vi, đã release, hết hạn Zone/Farm và vẫn báo được với UAV offline. [Repository](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs#L41-L136) · [Nguồn thiết bị được báo](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ReportableRentalEquipment.cs#L45-L107) · [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Consultations/OnlineConsultationReportTests.cs#L2402-L2484)
- **Chưa rõ serial — `PARTIALLY_IMPLEMENTED`.** `CreateAsync` có nhánh Farm đang hoạt động, thành viên hợp lệ, Mission tùy chọn và thông báo Admin. `Anonymous_leads_are_visible_without_claim_and_unknown_device_report_needs_no_serial` kiểm API báo không cần serial. `CreateDeviceIncidentRequestValidator` giới hạn hình dạng hiện có. `ServiceJobRepository.AssignAsync` nếu chưa có nguồn điện tử thì đòi legacy assignment còn đủ điều kiện. `ServiceJobRental.ContractFor` và màn công việc hiện đi theo hợp đồng được phân giải. Điểm tích hợp là cho phép công việc chẩn đoán theo Farm/Zone rồi thêm hạng mục và truy ra dòng thuê sau. [Nhánh báo theo Farm](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs#L103-L112) · [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs#L175-L187) · [Điều kiện giao việc](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L64-L88) · [Phân giải hợp đồng](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRental.cs#L8-L22)
- **Giao, bắt đầu, lịch chung — `PARTIALLY_IMPLEMENTED`.** `ServiceJobRepository.AssignAsync` khóa người dùng và sự cố, phân công một job, gọi `TechnicianCalendar.EnsureFreeAsync`. `StartAsync` giới hạn KTV được giao, đúng revision, kiểm thiết bị hiện hành cho nhánh điện tử. `OperationsRepository.CalendarAsync`/`AvailableAsync` đã đọc hai nhóm lịch, nhánh job dịch vụ dùng appointment và lịch trùng, chưa lưu được vòng đời công tác MF03 như mục 13. [Giao và bắt đầu](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L56-L141) · [Lịch chung](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs#L31-L73) · [Guard lịch](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs#L10-L55) · [Ca chồng lịch](../../tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs#L153-L172)
- **Sửa giữ serial và vòng duyệt hiện tại — `IMPLEMENTED / TESTED`.** Dùng lại access, kiểm revision, ghi phiên bản báo cáo, thông báo và lịch sử của `ServiceReportRepository.SubmitAsync`/`DecideAsync`. Các ca Backend và Frontend kiểm trả báo cáo, sai phiên bản, sai quyền, hai cờ kiểm thử, xác nhận Owner và đóng sự cố. Ca hợp đồng điện tử hiện vẫn qua chứng từ giấy. [Repository báo cáo](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L20-L94) · [Ca tích hợp incident](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.cs#L94-L150) · [Ca điện tử](../../tests/FarmMonitoring.IntegrationTests/Consultations/OnlineConsultationReportTests.cs#L2488-L2522) · [Ca Frontend](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/tests/service-reports.test.jsx#L10-L62)
- **Danh mục và kế hoạch legacy — `LEGACY / NEEDS_INTEGRATION`.** `OperationsRepository.ProposeAsync`/`ReviewAsync`/`ExecuteAsync` giữ phương án, snapshot giá, quyền Admin/KTV và chứng cứ. `ServiceReplacementRepository.OptionsAsync` chọn loại tài sản, kiểm giữ chỗ và loại tài sản điện tử đã claim. Một plan hoạt động/công việc và một mục tiêu đang xét/loại tài sản được bảo vệ bằng unique index lọc trạng thái. Dùng lại nguyên tắc kiểm cạnh tranh, lịch sử và snapshot. [Phương án](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs#L83-L166) · [Ràng buộc plan](../../src/FarmMonitoring.Infrastructure/Persistence/Configurations/Maintenance/ServicePlanConfiguration.cs#L29-L40) · [Tùy chọn thay](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L13-L50) · [Ca giữ và nhả mục tiêu](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceReplacementTests.cs#L23)

### 15.2. Cơ chế chung MF01/MF02

- **Lập tuyến và mốc chuyến — `IMPLEMENTED / TESTED` trong các ca MF01 hiện hữu, tích hợp MF03 `DESIGNED / PENDING`.** `InstallationJobRepository.PreviewTripAsync` lấy kế hoạch đi/về, dựa trên `ISiteVisitRoutingClient` và `OsrmRoutingClient.FindAsync`. `InstallationFieldRepository.TransitionAsync` ghi mốc thực địa, `ScheduleAsync` lập chuyến tiếp, `TechnicianCalendar` kiểm trùng lịch và chuyến chưa về. Lấy chung quy tắc, tách điều kiện chỉ dành cho lắp đặt và tổng quát hóa một công tác/ngày. [Kế hoạch](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationJobRepository.cs#L96-L185) · [OSRM](../../src/FarmMonitoring.Infrastructure/Integrations/Maps/OsrmRoutingClient.cs#L41) · [Mốc thực địa](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.cs#L180-L242) · [Chuyến bổ sung](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Supplements.cs#L25-L70) · [Ca lịch và thay MF01](../../tests/FarmMonitoring.IntegrationTests/Installations/PaidInstallationWorkflowTests.cs#L152-L160)
- **Kho, spare và trả về — `IMPLEMENTED / TESTED` trong phạm vi MF01 hiện có.** `InstallationStockRepository.RequestQuantitiesAsync`, `SaveAsync` và `ReviewAsync` quản lý duyệt lượng và duyệt xuất serial. `RequiresQuantityApproval` chỉ bật trong các nhánh MF01 được code chỉ định. Có guard cấu hình cho `farmRentalTesting`. MF03 áp dụng hai lần duyệt cho cấp thiết bị của mình theo mục 6, không dựa vào cờ kiểm thử. `InstallationFieldRepository.ApplyFaultAsync` kiểm spare đúng SKU, giữ `ProposedPointKey`, đánh dấu lỗi. `FinishStockReturnAsync`/`ReceiveStockAsync` ghi hoàn và thực thu. [Số lượng, guard và serial](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs#L71-L194) · [Duyệt](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationStockRepository.cs#L232-L326) · [Thay spare và thực thu](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Devices.cs#L418-L553) · [Bằng chứng MF01](MF01_BUSINESS_WORKFLOWS.md#kiem-chung-b943-b944)
- **Báo cáo và nghiệm thu lắp đặt — `IMPLEMENTED / TESTED` ở MF01.** `InstallationFieldRepository.SaveReportAsync`/`ReviewAsync` lưu báo cáo theo chuyến và phiên bản. Trong MF01, Admin duyệt báo cáo hoàn tất trước khi mở quyền nghiệm thu Owner. `DecideAcceptanceAsync` kiểm bản mới, lưu Accepted/Disputed và có nhánh liên quan kích hoạt/thanh toán, `ResolveAcceptanceAsync` yêu cầu xử lý từ xa/tại chỗ. Dùng lại mẫu vòng, snapshot, lý do, người duyệt, thông báo và đối soát version. Trình tự và hiệu ứng MF03 áp dụng mục 11. [Báo cáo lắp đặt](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Reports.cs#L110-L269) · [Nghiệm thu lắp đặt](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Acceptance.cs#L155-L274) · [Ca nghiệm thu](../../tests/FarmMonitoring.IntegrationTests/Consultations/OnlineConsultationReportTests.cs#L2525-L2550)
- **Kiểm thử, đăng ký Gateway và lịch bay — `IMPLEMENTED / TESTED` cho các hành vi MF01/MF02 đã có ca phần mềm.** `PrepareTestAsync`, `RetryTestAsync`, `TestPermitsCompletionAsync` và `TestSnapshotCurrentAsync` cung cấp mẫu lưu attempt và đối chiếu ACK, kết quả, config version. `GatewaySensorRegistrationRepository.RevokeAsync` thu hồi đăng ký. `FlightReservation.LockAsync`/`Active` kiểm xung đột và bảo toàn recovery. Tích hợp test MF03 theo mục 10. [Test hiện tại](../../src/FarmMonitoring.Infrastructure/Repositories/Installations/InstallationFieldRepository.Testing.cs#L154-L392) · [Đăng ký Gateway](../../src/FarmMonitoring.Infrastructure/Repositories/DeviceIntegration/GatewaySensorRegistrationRepository.cs#L88-L100) · [Flight reservation](../../src/FarmMonitoring.Infrastructure/Repositories/Missions/FlightTestRepository.cs#L8-L45) · [Ca hết hạn InstallationTest](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs#L22) · [Ca đăng ký](../../tests/FarmMonitoring.IntegrationTests/Installations/PaidInstallationWorkflowTests.cs#L287-L299)
- **Entitlement và lịch sử số đo — `IMPLEMENTED / TESTED` ở phạm vi ca hiện có.** `RentalEntitlementRepository.ReadFactsAsync` thu thập bằng chứng từ cả liên kết điện tử và `RentalDeviceAssignment`. `RentalEntitlementService.AuthorizeAsync` dùng ưu tiên MF01 claim và scope/thời điểm. `SyncService` lưu quyền lịch sử và validate khi ingest. `SensorDataRepository.ListAsync`/`LatestAsync` lấy dữ liệu vận hành và lịch sử phù hợp. Ca `Collection_targets_keep_active_zone_b_when_zone_a_expires_and_node_is_offline` và `Expired_and_transferred_channel_history_stays_with_the_owner_snapshot_and_legacy_rows_stay_hidden` kiểm ranh giới Zone/lịch sử. Kiểm tích hợp xuyên qua đổi serial vẫn cần thiết theo mục 19. [Nguồn quyền](../../src/FarmMonitoring.Infrastructure/Repositories/Rentals/RentalEntitlementRepository.cs#L12-L166) · [Quyết định quyền](../../src/FarmMonitoring.Application/Features/Rentals/Rules/RentalEntitlements.cs#L74-L110) · [Sync](../../src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs#L149-L238) · [Đọc số đo](../../src/FarmMonitoring.Infrastructure/Repositories/Monitoring/SensorDataRepository.cs#L26-L75) · [Ca entitlement](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs#L98) · [Ca lịch sử](../../tests/FarmMonitoring.IntegrationTests/Monitoring/HistoricalSensorDataTests.cs#L18)

## 16. Những phần legacy cần thay thế hoặc tương thích

1. **`SignedAgreement`.** `OperationsRepository.ExecuteAsync` gọi `PaperEvidence.Required(request.SignedAgreement, ...)` trước khi bắt đầu transaction. Sau khi kiểm KTV, revision và plan `APPROVED`, nếu có thay thì yêu cầu ảnh serial cũ/mới. Toàn bộ request lưu `EvidenceJson`, plan thành `EXECUTED`. `PaperEvidence.Required` bắt ít nhất một ảnh và gọi validator ảnh, không có bước xác thực chữ ký số trong method. Điện tử mới dùng nhật ký thực hiện, bằng chứng test và vòng xác nhận riêng. [Execute](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs#L152-L166) · [Contract và guard](../../src/FarmMonitoring.Application/Features/Maintenance/Contracts/ServicePlanContracts.cs#L10-L23)
2. **`SignedHandover`.** `ServiceReportRepository.SubmitAsync` đòi plan `EXECUTED`, yêu cầu ảnh `SignedHandover`, lưu JSON vào `PaperworkJson`. FE `ServiceReportForm` bắt ảnh trước khi gửi. `approve` kiểm `PaperworkJson` khác null ngoài điều kiện Owner và test. Giữ chứng từ và hành vi đọc/ghi giấy cho hồ sơ legacy. Điện tử mới dùng vòng xác nhận gắn revision và snapshot test. [Submit](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L20-L46) · [Guard approve](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L72-L86) · [Frontend](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/src/components/app/ServiceReportForm.jsx#L7-L33)
3. **`UnclaimedLegacyDevices`.** `ReportableRentalEquipment.UnclaimedLegacyDevices` chỉ trả assignment chưa trả, allocation chưa release, không bị setup MF01 claim cùng tài sản. Nó xét cả claim hiện hành và claim đã release nếu allocation đã tồn tại trước hoặc tại mốc release. `LegacyContracts` loại hợp đồng có `ElectronicRental`. Guard được dùng trong báo sự cố legacy, giao việc nhánh legacy, `OptionsAsync`, `ProposeAsync` và `ApplyPendingAsync`. Trong điện tử, `OptionsAsync` trả rỗng khi `RentalDeviceAssignmentId` null và `ProposeAsync` chặn target mới. Giữ guard chống claim chéo. Bổ sung nhánh điện tử dùng nguồn serial/setup MF01, không làm giả assignment legacy để qua guard. [Guard](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ReportableRentalEquipment.cs#L13-L32) · [Báo legacy](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/DeviceIncidentRepository.cs#L113-L126) · [Giao job](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs#L64-L87) · [Option](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L34-L47) · [Propose](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs#L85-L118) · [Apply](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L53-L75)
4. **Owner `confirm-operation`.** `DecideAsync` yêu cầu đúng chủ hợp đồng, FarmOwner đang hoạt động và còn membership trên Farm. Kiểm `ExpectedRevision` và report mới nhất theo `ReportId`. Chỉ xác nhận từ `REPORT_SUBMITTED`, ghi `ConfirmedByUserId`, `ConfirmedAt`, `ConfirmationNote`, đưa job sang `OWNER_CONFIRMED`. Hiện hành không có action Owner phản ánh và không đòi hai cờ đạt ở bước Owner. Guard hai cờ thuộc `approve`. Mở rộng hợp đồng điện tử để lưu vòng xác nhận/phản ánh đúng report revision. [Quyết định hiện tại](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L48-L77) · [Các route](../../src/FarmMonitoring.Api/Controllers/Maintenance/ServiceReportsController.cs#L26-L31)
5. **Admin `approve`/`return`.** Admin duyệt khi job `OWNER_CONFIRMED`, có `PaperworkJson`, cả hai cờ đạt, đúng revision và báo cáo mới nhất. `return` từ `REPORT_SUBMITTED` hoặc `OWNER_CONFIRMED` đưa công việc về `REWORK`. `ServiceReportService.DecideAsync` yêu cầu ghi chú không rỗng cho các quyết định. `approve` đóng job và đổi incident sang `RESOLVED` trong transaction. Trả báo cáo giữ sự cố mở. Nhánh điện tử dùng căn cứ kiểm thử đã lưu, quyết định Owner còn hiệu lực và trạng thái vật lý khi duyệt. [Guard, lịch sử và đóng](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L62-L93) · [Validation quyết định](../../src/FarmMonitoring.Application/Features/Maintenance/Services/ServiceReportService.cs#L50-L55)
6. **`ApplyPendingAsync` và thời điểm đổi assignment.** `POST /replacements` gọi `ReplaceAsync` và luôn trả conflict theo code hiện tại. `ExecuteAsync` chỉ đổi plan sang `EXECUTED`, chưa đổi assignment. Sau guard `approve`, `ServiceReportRepository.DecideAsync` gọi `ApplyPendingAsync` bên trong transaction đang giữ khóa lịch bay. Method đổi plan sang `APPLIED`, với kế hoạch có thiết bị mới thì kiểm lại assignment, `UnclaimedLegacyDevices`, crop conversion, Farm/chủ, loại thiết bị, reserve và chuyến bay đang chạy/phục hồi. Nó ghi `ReturnedAt` của assignment cũ, release allocation, vô hiệu hóa thiết bị cũ thành `FAULTY_AWAITING_COLLECTION`, tạo allocation/assignment mới và lịch sử. So khớp loại tài sản ở đây không kiểm SKU kho theo yêu cầu mới. `OperationalWorkflowTests.Paper_service_plan_keeps_assignment_until_final_admin_approval_and_freezes_prices` kiểm thời điểm đổi, cạnh tranh và giữ giá đã chốt. Đối với điện tử, ghi mapping khi thay vật lý và chốt kết quả khi duyệt theo mục 8. [Gọi khi approve](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs#L48-L93) · [Apply hợp đồng giấy](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L49-L112) · [Ca tích hợp](../../tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs#L25-L91)

Đề xuất lưu loại workflow do Backend xác định theo nguồn hợp đồng và trạng thái hồ sơ. Hồ sơ legacy đã có giấy, kể cả những hồ sơ MF01 điện tử đã đi qua quy trình có giấy, cần tiếp tục đọc được. Phân tuyến hợp đồng điện tử sau mốc áp dụng theo quyết định chuyển tiếp ở mục 21. Client cũ vẫn đọc được report/assignment lịch sử. Tài liệu điện tử bổ sung dữ liệu report, không tái diễn giải `PaperworkJson`, không tự chuyển công việc dở dang.

## 17. Quy tắc bảo toàn lịch sử hợp đồng và serial

- Giữ bản hợp đồng đã ký, điều khoản, báo giá, số tiền, thời hạn, ID hợp đồng, thời điểm kích hoạt và snapshot lắp đặt. Lịch sử thay ghi cùng một dòng quyền thuê với cặp serial cũ/mới, setup, Farm/Zone, chuyến, actor, lý do và thời điểm. Các bước cập nhật trạng thái hiện hành truy về phiên lịch sử thay vì ghi đè snapshot đã ký.
- Lưu riêng mốc tháo, lắp, ACK, kiểm đạt, Owner xác nhận, Admin duyệt cuối và thực thu kho. Với thời điểm thu đã xác minh, quyền cũ kết thúc ngay tại `removedAt` và quyền mới bắt đầu ngay tại lần duyệt cuối hợp lệ. Giữ cả `measuredAt`, `collectedAt`, `receivedAt` cùng nguồn quyền. Thực thu kho và thời điểm nhận batch độc lập với mốc đổi quyền. Thao tác bù tạo sự kiện mới.
- Giữ định danh và provenance gốc của số đo, collection attempt, Mission, cấu hình, binding, Gateway và quyền tại thời điểm thu. Đọc lịch sử theo snapshot phù hợp, kể cả khi thiết bị đổi Farm về sau. Backlog hợp lệ trước khi tháo chỉ ghi cho serial/binding cũ theo mốc thu và quy tắc offline MF02. Backlog ngoài phạm vi hoặc thiếu bằng chứng cần từ chối hoặc xử lý theo chính sách dữ liệu chưa phân giải, không tự gán vào serial mới. Khi khoảng sai số của mẫu đã xác thực cắt ngang lúc tháo, lưu chờ đối soát. Admin chốt bằng chứng MF02/KTV theo mục 21.
- Chỉ cập nhật liên kết thiết bị bị tác động. Với Gateway chung hoặc UAV, đối chiếu tất cả phụ thuộc và thông báo vùng thực sự mất dữ liệu. Giữ các target, Channel và Zone đủ điều kiện. Lịch sử Mission đã thực hiện vẫn dùng ID cũ. Các lịch tương lai phụ thuộc mapping cũ cần được rà soát và lập lại target hợp lệ qua MF02 khi cần. Giữ lượng kho bằng ledger và FK lịch sử, không tăng tồn khi mới tháo hoặc mới báo lỗi.
- Với giao dịch đồng thời liên quan gia hạn, thu hồi, chuyển cây, bổ sung hoặc hết hạn, kiểm lại quyền và mapping trước tháo/lắp, ghi việc thực địa đã xảy ra nếu có, rồi áp dụng quy trình đối soát. Không mở quyền mới sau khi hết hạn hoặc thay thế ngoài scope. [Mẫu guard chuyển cây và lịch bay](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReplacementRepository.cs#L65-L84) · [Snapshot provenance hiện có](../../src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs#L184-L238)

## 18. Các tình huống ngoại lệ

- **Không nhận diện được serial hoặc nhiều thiết bị nghi lỗi.** FarmOwner báo theo phạm vi. Admin giao chẩn đoán. KTV ghi từng hạng mục xác minh, chỉ tác động thiết bị sau khi Backend đối chiếu scope. Nếu hợp đồng liên quan chưa rõ, chưa mở nghiệm thu theo hợp đồng.
- **Sai Farm/Zone, hết kỳ thuê hoặc chủ đã mất quyền.** Backend từ chối thao tác theo quyền hiện hành, giữ hồ sơ lịch sử của người còn quyền. Admin đối chiếu với gia hạn/thu hồi và thiết bị đang lắp. Nếu hiện trường đã thao tác, ghi hiện trạng để xử lý an toàn. Entitlement tiếp tục theo kỳ thuê hợp lệ.
- **Lịch trùng, OSRM không có tuyến hoặc KTV chưa về.** Backend giữ nguyên lịch đang có, nêu điều kiện vướng. Admin đổi giờ/người hoặc đối chiếu tọa độ. Qua đêm giữ công tác đang hoạt động. Kế hoạch bổ sung phải đợi mốc về.
- **Thiếu hoặc sai serial.** Nếu không có trong danh sách xuất của chuyến, sai SKU/kho, đã dùng hoặc bị giữ đồng thời, Backend từ chối cả thao tác và trả lý do. KTV kiểm lại hoặc ghi chưa đủ, Admin xử lý bổ sung. Khác SKU hoặc vượt phạm vi cần phê duyệt điều chỉnh đúng nghiệp vụ.
- **Có lịch bay, thiết bị đang chạy, cần recovery hoặc ACK thất bại.** Giữ việc chờ điều kiện an toàn. Nếu đã lắp serial mới và ACK/test thất bại, hiển thị đúng trạng thái kết nối theo mục 8 và chỉ ảnh hưởng thiết bị/phạm vi liên quan. KTV xử lý lại, Admin điều phối nếu cần.
- **Sai revision, nhấn hai lần, mất mạng giữa thao tác.** Backend kiểm version và khóa thao tác, trả conflict hoặc kết quả đã ghi. Frontend giữ bản nháp và tải lại. Nếu thao tác đã diễn ra ngoài DB, KTV đối soát trước thao tác tiếp theo. Không lặp xuất kho, đổi serial, duyệt hay trả kho.
- **Báo cáo thiếu test, Owner chưa đồng ý hoặc Admin trả.** Hiển thị lý do và phiên bản cần xem. KTV giữ bằng chứng cũ, xử lý lại hạng mục và nộp phiên bản mới. Quyền của các thiết bị khỏe tiếp tục. Job và sự cố chỉ hoàn tất sau khi đủ điều kiện mới.
- **Manifest sai, đồ hỏng không thu được hoặc bị tráo.** Từ chối manifest sai trước khi ghi movement. Sau khi đã đối chiếu, ghi `missing` với tình trạng thực tế, lập đầu việc nhận trễ nếu cần. Kho kiểm số serial thực tế và người giao/nhận, hàng thiếu hoặc hỏng nằm ngoài tồn khả dụng.
- **Lỗi lặp lại sau khi đóng.** Admin đối chiếu sự cố trước, mapping hiện hành và phạm vi quyền. Xử lý job mới hoặc reopen theo quyết định mục 21, giữ nguyên kết quả đã duyệt và lịch sử serial giữa các lần.

## 19. Ma trận kiểm thử Backend, Frontend và E2E

<a id="mf03-28"></a>

**MF03-28 · Đối chiếu hợp đồng và bằng chứng.** Mốc mã nguồn FE `73a1f964`, BE `33d51ffd`. Các ca T01–T12 bên dưới là tiêu chí nghiệm thu của thiết kế đích. Kết quả đã chạy đến MF03-27 theo phạm vi như sau.

| Phạm vi | Bằng chứng hiện có | Phần còn mở |
|---|---|---|
| Báo sự cố và giao việc | Sáu báo cáo từ Edge qua API thật. API/DB đã kiểm tranh lịch và hai nguồn bảo trì. [Nguồn báo](#mf03-08) · [Giao việc](#mf03-10) · [Lịch](#mf03-12) | Tại mốc MF03-28, hai Admin giành lịch qua Edge còn `UNVERIFIED`. Kết quả chạy sau đó ở [MF03-29](#mf03-29). Ba mốc lịch và quyền nhận/từ chối việc chờ MF03-32. |
| Sửa tại chỗ và đóng việc | Edge với fixture đã kiểm URL, giá và chứng từ. Ba ca tích hợp trên PostgreSQL tạm kiểm sửa tại chỗ điện tử, làm lại báo cáo và thay thiết bị giấy ở lần duyệt cuối. [Điều hướng](#mf03-13) · [Chứng từ](#mf03-14) · [Đóng việc](#mf03-15) | Quyền phí và nghiệm thu điện tử của việc sửa tại chỗ được triển khai tại [MF03-33](#mf03-33). |
| Vật tư | Edge với API thật đã kiểm phiếu và chứng từ xuất. Năm ca API/DB kiểm tranh kho, gửi lặp và quyền hợp đồng. [KTV](#mf03-21) · [Admin](#mf03-22) · [Tranh kho](#mf03-23) | MF03-34 đã nối entitlement với lần duyệt cuối. Chuyến dịch vụ bổ sung và thực thu ngoại lệ chờ MF03-35. |
| Chuyến quay lại của nhiệm vụ lắp đặt | GET đã kiểm qua API/DB. Edge dùng fixture để kiểm UI gợi ý. Ca Edge riêng dùng Backend thật để trả lịch và chốt chuyến theo giờ duyệt mới. [Gợi ý](#mf03-25) · [Giao diện](#mf03-26) · [Chốt chuyến](#mf03-27) | Ca tổng dừng trước lắp đặt. Thiết bị và tuyến dùng fixture. Phần cứng thật còn `UNVERIFIED`. |

Mỗi ca dưới đây có kỳ vọng cho Backend, Frontend và E2E. Chạy Backend trên PostgreSQL cô lập, thiết bị/OSRM/PayOS/thông báo qua fixture phù hợp. E2E ưu tiên kết nối Backend kiểm thử thật. Thử phần cứng thực địa là nhóm xác minh riêng `UNVERIFIED` cho tới khi có bằng chứng.

1. **T01 · Báo sự cố theo nguồn hợp đồng hoặc triệu chứng.** **Backend** kiểm cặp hợp đồng/serial, Farm/Zone, quyền, Mission liên kết, ảnh và ngày phát hiện. Tạo được Farm-only và Zone-only, từ chối Zone ngoài Farm. Hạng mục xác định sau truy vết được. **Frontend** form biết/chưa biết serial, đổi hợp đồng xóa lựa chọn cũ, giữ draft khi lỗi. **E2E** Owner báo “mất dữ liệu” chưa biết serial, Admin giao chẩn đoán điện tử, KTV xác định thiết bị, Owner xem đúng hồ sơ.
2. **T02 · Lịch theo ngày và qua đêm.** **Backend** kiểm hai nhiệm vụ khác giờ cùng ngày, overlap MF01/MF03, hai Admin đồng thời, tuyến thất bại, quá giờ và mốc về. **Frontend** lịch dùng chung, nguyên nhân KTV bận, phân biệt dự kiến/thực tế và tải lại khi xung đột. **E2E** KTV ở công tác qua 0 giờ, chưa thể quay sang lượt mới. Admin điều phối lại, khoảng đi/về chỉ mở khi hợp lệ. Kiểm không phát sinh phí đi lại.
3. **T03 · Duyệt lượng và duyệt xuất.** **Backend** kiểm kho thiếu, từ chối cả lượt, trước giờ, SKU/kho sai, cấp trùng, chưa về chuyến cũ, xuất nguyên tử, không cần cấp cho ca không có vật tư. **Frontend** theo đúng hai mốc duyệt và trạng thái khóa. **E2E** yêu cầu hai serial có một serial không hợp lệ, sửa lại rồi xuất đúng số lượng, dùng spare hợp lệ không phát sinh lần duyệt thứ ba.
4. **T04 · Sửa tại chỗ.** **Backend** giữ serial và liên kết thuê, kiểm revision, attempt fail rồi pass, report điện tử không cần giấy. **Frontend** dùng bản nháp, hiển thị attempt và chỉ mở nộp hoàn tất khi đủ điều kiện. **E2E** sửa cấu hình/đầu nối, test đạt, Owner xác nhận, Admin duyệt. Cùng serial và không có movement xuất/thu giả.
5. **T05 · Thay cùng SKU sau duyệt cuối.** Bằng chứng và giới hạn của lượt triển khai nằm ở [MF03-34](#mf03-34). Backend kiểm scope, tranh serial, ACK, guard bay, quyền theo từng mẫu và lịch sử kho. Frontend thể hiện serial đang lắp, quyền kiểm thử và trạng thái chờ từng người duyệt. E2E thay sensor ở Zone A, nhận mẫu cũ đến muộn có đủ bằng chứng, loại mẫu vận hành mới trong khoảng chờ kể cả sau khi Owner xác nhận. Sau khi Admin duyệt, chấp nhận mẫu vận hành mới đúng nguồn. Kiểm gửi lại, mẫu thử ngoài dashboard/alert, thời hạn và tiền thuê cùng lịch Zone B. Với mẫu cắt ngang mốc tháo, kiểm cả đăng ký còn hiệu lực và đăng ký bị thu hồi cùng mốc, quyền Admin, bằng chứng và chống lặp quyết định.
6. **T06 · Rollback, đối soát và thao tác bù.** **Backend** chèn lỗi trước commit, retry sau commit, phản ánh sau khi lắp thật, thay tiếp hoặc phục hồi có bằng chứng. Không có hai mapping hiện hành và không tăng tồn. **Frontend** hiển thị việc lệch hiện trạng chờ đối soát, khóa lặp serial đã dùng. **E2E** xác nhận đổi serial gặp timeout, tải lại nhận đúng kết quả, báo cáo bị trả mà mapping vẫn đúng serial đang lắp, thao tác bù tạo lịch sử mới.
7. **T07 · Kiểm thử bằng số đo và UAV.** **Backend** kiểm cùng phạm vi/serial/Channel, thời điểm số đo, ACK, Mission tranh lịch, quyền, dữ liệu test ngoài dashboard vận hành, attempt cũ/stale và không trừ chuyến định kỳ hay tạo thu phí. **Frontend** cho xem bằng chứng test, trạng thái có dữ liệu/chờ, retry và lịch sử fail. **E2E** mô phỏng bay thất bại rồi thành công, nộp một báo cáo hoàn tất với lần đạt cuối. Nhóm MF02 kiểm riêng firmware, thiết bị và bay thật.
8. **T08 · Thiếu thiết bị và chuyến bổ sung.** **Backend** giữ hạng mục đã xử lý, chưa giải quyết và report tiến độ, chặn nghiệm thu thành công sai, cho về HQ và tạo chuyến bổ sung đúng mốc. **Frontend** phần còn lỗi, ngày đề xuất và nhu cầu cấp mới. **E2E** thiếu spare, sửa được một thiết bị, về HQ, điều phối lượt thứ hai cùng hồ sơ, test đủ scope rồi mới nghiệm thu.
9. **T09 · Nghiệm thu, phản ánh và trả.** **Backend** owner đúng hợp đồng và membership, sai role/sai revision, Admin duyệt trước Owner, report mới sau phản ánh/trả, quyết định đồng thời và hoàn tất đúng phiên bản. **Frontend** nút theo quyền và trạng thái, lý do bắt buộc, lịch sử từng vòng và giữ draft khi lỗi. **E2E** Owner phản ánh phiên 1, KTV nộp lại, Admin trả vì thiếu thông tin, Owner xác nhận phiên hợp lệ mới, Admin mới đóng hồ sơ.
10. **T10 · HQ và thực thu.** **Backend** manifest đủ, serial đã lắp, spare tốt, đồ lỗi, thiếu/nhận muộn, manifest sai và request lặp. `Available` đổi đúng một lần khi thực thu đủ điều kiện. **Frontend** danh sách theo serial, tình trạng phải chọn, bằng chứng/trạng thái nhận trễ. **E2E** KTV về trước ngày duyệt, spare tốt về kho, đồ hỏng chờ kiểm, đồ thiếu ngoài khả dụng. Duyệt báo cáo sau không tạo movement trùng.
11. **T11 · Entitlement và lịch sử.** **Backend** Zone B tiếp tục thu khi Zone A mất dữ liệu, kiểm quyền khi Zone thực sự hết hạn, khi Owner bị thu hồi membership, Gateway đổi và backlog trước/sau mốc đổi. **Frontend** tách tình trạng thiết bị và kỳ thuê, số đo/nhiệm vụ cũ giữ serial gốc. **E2E** sensor lỗi trong Farm còn quyền, các Zone khỏe tiếp tục theo lịch, swap cùng SKU, biểu đồ giữ số đo cũ theo đúng định danh.
12. **T12 · Tương thích legacy.** **Backend** báo cáo/ảnh giấy đã có vẫn đọc được, yêu cầu giấy còn đúng ở nhánh legacy, `UnclaimedLegacyDevices` vẫn chống claim chéo và đổi assignment tại `approve`. **Frontend** hiển thị giấy cho hồ sơ đúng loại, giữ lịch sử phiên bản. **E2E** đọc và tiếp tục hồ sơ giấy dở dang theo chính sách chuyển tiếp, hồ sơ điện tử mới chạy không cần ký tay. [Ca legacy thay tại approve](../../tests/FarmMonitoring.IntegrationTests/Maintenance/OperationalWorkflowTests.cs#L25-L91) · [Ca hiện có báo sự cố điện tử trên UI](https://github.com/ductrong1710/GFA26SE110/blob/FrontEnd/tests/device-incidents.test.jsx#L102)

<a id="mf03-29"></a>

### MF03-29 · Từ tiếp nhận tới công việc được giao trên Edge

1. **Sự cố do chủ vườn báo.** Owner còn quyền Farm gửi mô tả và nguồn báo theo Farm, lượt cấp giấy hoặc serial điện tử, rồi mở lại mã sự cố. Admin mở cùng hồ sơ, xác định thiết bị nếu cần, chọn KTV rảnh, giờ hẹn tương lai, giờ kết thúc tùy chọn và ghi chú. Khi giao thành công, KTV đi từ dashboard tới công việc, tải lại và đối chiếu nội dung báo, thiết bị và Farm. KTV khác mở URL nhận `403`, không đọc được hồ sơ. Người đó quay về danh sách công việc được giao. [Các trường, validation và xử lý khi thiết bị vừa trả](#mf03-10)
2. **Hai Admin giao cùng ca.** Mỗi người chọn cùng KTV trên một sự cố khác nhau. Một lệnh nhận `201`, lệnh kia nhận `409`. Một công việc được lưu. Form bên bị từ chối tải lại danh sách KTV, hiện lý do bận và giữ giờ cùng ghi chú. Admin chọn ngày còn trống rồi gửi lại thành công. [Quy tắc kiểm lịch và thông báo lỗi](#mf03-12)
3. **Kỳ bảo trì.** Lịch giấy đến hạn với thiết bị còn được giao và KTV đang hoạt động tạo một công việc cho người đã chọn. Admin mở công việc từ bảng lịch sử, tải lại và quay về lịch bằng breadcrumb. KTV mở cùng công việc từ dashboard. Lịch Zone của hợp đồng điện tử đến mốc nhắc gửi thông báo web cho Admin và chủ hợp đồng. Hai vai trò xem tên Zone và ngày dự kiến trong mục Thông báo. Chạy lại từng kỳ không sinh thêm bản ghi. Màn Lịch bảo trì diễn giải hai nguồn trên và hiển thị trạng thái công việc bằng tiếng Việt.

**Bằng chứng ngày 09/12/2026.** Edge dùng API thật và PostgreSQL tạm ở 1440/768/390 px. Ca Farm độc lập dùng SMTP loopback. Các ca hợp đồng, Mission, tranh lịch và bảo trì dùng TestMailbox. Worker được kiểm qua bộ xử lý thật với mốc đến hạn do fixture cung cấp. Độ trễ, lỗi đọc `503`, danh sách KTV rỗng và mất phản hồi được mô phỏng. Việc bắt đầu, nộp báo cáo và đóng xuyên suốt theo ba vai trò thuộc MF03-30. [Dữ liệu kỳ bảo trì và xử lý lặp](../../tests/FarmMonitoring.IntegrationTests/Fixtures/IncidentBrowserFixture.cs)

<a id="mf03-30"></a>

### MF03-30 · Sửa tại chỗ đến khi đóng việc · `TESTED`

**Tiền điều kiện.** Chủ hợp đồng còn quyền Farm và Zone có cảm biến đang được cấp theo hợp đồng điện tử. Có một KTV rảnh và một cáp nguồn khả dụng có serial trong kho. Fixture chuẩn bị hồ sơ thuê, tài khoản và tồn đầu kỳ.

1. Owner chọn cảm biến, Zone quan sát và nhập mô tả lỗi. Admin chọn lịch hẹn, KTV và ghi chú phân công. KTV bắt đầu công việc và gửi phương án sửa tại chỗ để Admin duyệt.
2. KTV ghi lý do, SKU và lượng một cáp trên phiếu. Admin duyệt lượng. KTV khai serial `MF03-30-CAP-01`, Admin duyệt xuất và mở chứng từ. KTV nộp ảnh thỏa thuận đã ký và ghi nhận thực hiện phương án.
3. KTV ghi nguyên nhân, công việc, linh kiện, kết quả kiểm tra, ghi chú, hai kết quả đạt/chưa đạt và ảnh biên bản bàn giao. Khi bản 1 ghi vận hành chưa đạt, Admin thấy nút duyệt bị khóa và trả với lý do “Cố định lại đầu nối và kiểm tra vận hành lần nữa.” Việc chuyển sang `REWORK`, sự cố còn `OPEN`. KTV xử lý rồi gửi bản 2 với cả hai phép kiểm đạt.
4. Khi thiếu xác nhận, Admin thấy “Chờ chủ nông trại xác nhận phiên bản này.” và chưa thể duyệt. Owner đọc lại bản 1 ở chế độ lịch sử, mở bản 2, ghi chú và xác nhận. Admin duyệt bản 2. Cả hai quyết định vẫn đọc được sau khi tải lại.

**Bằng chứng ngày 09/12/2026.** FE `e2e/service-closure.spec.js` đạt 1/1 ca Edge qua API thật, TestMailbox và PostgreSQL tạm. Sự cố #1, công việc #1, phương án #1, phiếu #1, bút toán #1 và báo cáo #1/#2 cùng thuộc một hồ sơ. DB ghi đủ 10 sự kiện, một lần đóng, job `CLOSED`, incident `RESOLVED` và phương án `APPLIED`. Hai lượt duyệt kho còn đủ. Phiếu `Issued` có ghi nhận `ReconciliationRequired` và một bút toán cho serial xuất. Setup, sensor node, serial lắp và thiết bị trong kho khớp lúc bắt đầu, số bản ghi thay thiết bị bằng 0.

**Nguồn truy vết.** Chạy harness với `E2E_SERVICE_CLOSURE_FIXTURE=1`, `E2E_BROWSER=msedge` và tùy chọn `-PaidBrowserTests`. Ảnh Admin 1440 px, KTV 768 px và Owner 390 px ở FE `.local/paid-browser-farm_auth_tests_8fb561a7e68e6d30/`. Thiết bị, chứng từ và phép kiểm hiện trường dùng dữ liệu mẫu. Phần cứng thật còn `UNVERIFIED`. Ca giấy có bằng chứng riêng ở [MF03-15](#mf03-15). [Runner Backend](../../tests/FarmMonitoring.PaidBrowser/Program.cs)

<a id="mf03-31"></a>

### MF03-31 · Diễn tập nâng cấp và quay về FE cũ · `TESTED`

**Tiền điều kiện.** QA chạy harness trên PostgreSQL tạm. Fixture chuẩn bị Owner, quyền Farm, hợp đồng giấy và hợp đồng điện tử có serial lắp. Ca Edge xác minh mã lượt chạy trên API trực tiếp và proxy FE, tên DB và cổng PostgreSQL trước khi ghi. API gốc dùng SMTP giả loopback, API hiện hành dùng TestMailbox.

1. Dựng schema `20261207120000_Mf01ReturnVisitScope` ở mốc FE `3f29b01b`, BE `5473f66d`. Seed ba sự cố cũ theo Farm, hợp đồng giấy và serial điện tử. Owner mở báo cáo 1 đã bị trả của công việc `REWORK`, revision 7.
2. Nâng DB tới `20261208101253_Mf03MaterialDisposition` và khởi động API ở mốc `58cfde1d`. Trên FE gốc, Owner chọn hợp đồng giấy, thiết bị và nhập mô tả. API trả `201 OPEN`. Số sự cố tăng từ 3 lên 4.
3. Trên FE `cca027a2`, Owner đọc sự cố vừa tạo rồi báo theo Farm với mô tả và triệu chứng mất dữ liệu. API trả `201`, ghi sự cố thứ 5 cùng `DATA_LOSS`.
4. Phục vụ lại đúng bundle FE gốc với API và schema sau nâng cấp. Owner mở được báo cáo cũ và sự cố số 5. DB còn đủ 5 sự cố và giữ mã triệu chứng mới.

**Quyền và đối soát.** Ở cả ba lượt sau migration, Owner đọc lịch sử kho Admin nhận HTTP `403`. Yêu cầu đọc không ghi dữ liệu. Owner xem được lịch sử báo cáo qua công việc liên quan. Cuối mỗi lượt, số hàng và hash của 24 hàng lịch sử trên 10 bảng trùng với baseline theo các cột gốc. Có đủ 43 định nghĩa khóa ngoại cũ trong 45 khóa ngoại đã xác thực sau migration. Tồn giữ 1 `Available` và 4 `Issued`, một bút toán lắp đặt, 0 phiếu vật tư dịch vụ và 0 bút toán có liên kết serial vật tư dịch vụ sau migration.

**Bằng chứng ngày 09/12/2026.** Edge đạt 4/4 lượt trên API thật, cùng DB tạm `farm_auth_tests_fad8df19c6bde086`. Bốn tệp `upgrade-evidence.json` và năm ảnh ở FE `.local/paid-browser-farm_auth_tests_fad8df19c6bde086/`, chia theo `baseline`, `old-client`, `current`, `rollback`. Kích thước tương ứng là 1440, 1440, 390 và 768 px. Từ FE, chạy `./scripts/Test-Mf03Upgrade.ps1 -BackendPath '../GFA26SE110-backend'`. Hướng dẫn demo và giới hạn của ca tổng MF03-27 nằm ở FE `docs/mf03/phase-06-acceptance.md`, mục Bàn giao. Phần cứng thực địa còn `UNVERIFIED`, các quyết định MF03-32–35 còn `PENDING`. [Runner diễn tập](../../tests/FarmMonitoring.PaidBrowser/UpgradeRehearsal.cs)

**Đối chiếu đặc tả.** Bước này bổ sung công cụ và bằng chứng nghiệm thu cho quy tắc báo sự cố, đọc lịch sử công việc và quyền kho đã ban hành. Hợp đồng API, luồng MF01 và tích hợp MF02 tiếp tục áp dụng đặc tả hiện hành. [MF01 UC-028](MF01_BUSINESS_WORKFLOWS.md#uc-028) · [Business Rules](BUSINESS_RULES.md) · [API](../api/API.md)

## 20. Checklist bàn giao cho thành viên MF03

- [ ] Audit lại Backend, Frontend và các thay đổi đang có tại checkout trước khi code. Xác nhận DTO, quyền, loại hợp đồng, route và dữ liệu dở dang. Đọc MF01 UC-013/014/018/019/020/022/028, MF02, Business Rules, API và các ca tích hợp ở mục 15–16.
- [ ] Chốt quyết định mục 21 với người phụ trách nghiệp vụ, ghi quyết định kèm bằng chứng và phạm vi. Tài chính, bảo hành, bồi thường, khác SKU cần duyệt riêng trước khi mở luồng tự động.
- [ ] Ưu tiên giao lát cắt báo sự cố và xử lý tại chỗ điện tử. Tái sử dụng scope Farm, hành động KTV, version báo cáo, vòng nghiệm thu và thông báo. Giữ luồng giấy theo loại hồ sơ.
- [ ] Tổng quát hóa công tác, kho, manifest và khóa tồn đang dùng. Kiểm một công tác/ngày và mốc về thực tế giữa MF01/MF03. Duy trì cùng hệ thống lịch và cấp phát, không tạo quy trình song song.
- [ ] Triển khai thay cùng SKU theo mốc vật lý, giữ toàn bộ lịch sử serial, snapshot hợp đồng và bản ghi kho. Bảo vệ retry, cạnh tranh, thẩm quyền và thao tác bù. Không dùng thao tác kích hoạt, ký lại hoặc thu phí thuê MF01 cho lần thay thuộc phạm vi này.
- [ ] Phối hợp MF02 trước khi sửa contract thiết bị hoặc firmware. Chốt mapping hiệu lực, ACK, scope Mission, test purpose, dữ liệu offline và provenance. Không tự động đình chỉ quyền thuê khi sensor lỗi. Đánh dấu `UNVERIFIED` cho phần cứng/firmware/bay chưa kiểm chứng.
- [ ] Chạy ma trận T01–T12 trong môi trường kiểm thử cô lập. Kiểm UI và E2E theo từng vai trò, desktop/mobile, retry và lỗi phân quyền. Bàn giao kết quả theo từng test và nguồn bằng chứng. Chỉ cập nhật API, DB, Business Rules, MF01 và handover MF02 trong lượt triển khai tương ứng theo phạm vi đã chốt.

## 21. Danh sách quyết định nghiệp vụ chưa được xác nhận

Các quyết định sau có trạng thái `BLOCKED_BY_BUSINESS_DECISION` đối với phần liên quan. Có thể triển khai phần đã chốt trong mục 1–20 độc lập nếu điều kiện của ca cụ thể đã đủ.

1. **Bảo hành, vật tư, thiệt hại và phí ngoài phạm vi.** Chủ nghiệp vụ và Admin chốt lỗi nào được bảo hành, vật tư/linh kiện có tính phí không, cách xử lý lỗi do khách hàng, mất thiết bị, hỏng không thu được và bồi thường. Cần quyết định có dấu vết và ví dụ cho các nhóm trường hợp. Ca sửa lỗi thuộc phạm vi tài liệu giữ nguyên quy tắc không phí đi lại và không thu tiền thuê mới vì thay cùng SKU.
2. **Khác SKU, hết tồn và thiết bị mượn tạm.** Chủ nghiệp vụ/MF01 xác định có cho mượn tạm hay đổi khác SKU, yêu cầu tương thích, ai duyệt, thời hạn và khi nào cần điều chỉnh phương án/hợp đồng. Trong khi chờ, MF03 chuyển Admin xem xét và giữ sự cố mở, không tự đổi điều khoản.
3. **Phạm vi hồ sơ theo triệu chứng, quyền xác nhận và thời hạn.** Chủ nghiệp vụ chốt ai nghiệm thu khi người báo không phải chủ hợp đồng, sự cố chưa phân giải được serial, có nhiều hợp đồng hoặc có người được ủy quyền. Chốt SLA phản hồi, nhắc việc, ngưỡng chuyển cấp và điều kiện mở lại sau khi đã đóng. Trước khi chốt ca ngoại lệ, dùng xác nhận của chủ hợp đồng cho ca đã phân giải và giữ hồ sơ chờ khi thiếu người có quyền. Không tự duyệt do quá hạn.
4. **Điều phối ngoài lịch chuẩn và lỗi tuyến.** Admin và chủ nghiệp vụ xác định cách xử lý khi OSRM thiếu tuyến, dữ liệu Farm thiếu tọa độ hoặc có nhu cầu điều phối khẩn/qua đêm. Cần tiêu chí chọn kế hoạch dự phòng và quyền phê duyệt. Thiết kế đang dùng giờ hẹn tại Việt Nam để tính một công tác/ngày và giữ khóa tới khi về thực tế.
5. **Tiêu chí test và dữ liệu cắt chuyển.** Mốc vận hành đã chốt tại [MF03-34](#mf03-34). MF02/KTV dùng phép kiểm MF02 hiện có, hoặc biên bản kiểm thực địa cho SKU thiếu phép kiểm. Yêu cầu thực địa, ngưỡng chất lượng và hạn ACK theo SKU chờ MF02/KTV/QA. Đối soát ngoài thời hạn grant ở mốc kích hoạt mới cần quyết định riêng. Cần bộ dữ liệu theo serial và bằng chứng thực địa ở mục 10.
6. **Thực thu lệch và hồ sơ tồn đọng.** Admin và phụ trách kho chốt quyền ghi nhận giữa KTV và người nhận, thời hạn theo dõi serial mất/chưa thu, điều kiện kiểm tra và đưa thiết bị về khả dụng, căn cứ đóng/xử lý phần còn thiếu. Trong khi chờ, giữ thiết bị lỗi hoặc chưa thu ngoài khả dụng.
7. **Chuyển tiếp hồ sơ đã mở.** Chủ nghiệp vụ và nhóm MF03 chốt mốc áp dụng điện tử, hồ sơ đang ở `EXECUTED`, `REPORT_SUBMITTED`, `OWNER_CONFIRMED` hoặc `REWORK` đi tiếp luồng cũ hay mở vòng mới có đối soát. Cần quy tắc cho lịch sử giấy, bằng chứng trước mốc chuyển, báo cáo/plan dở dang và cách xử lý serial đã thay ngoài hiện trường. Giữ khả năng đọc dữ liệu cũ và quyết định đã ghi.

<a id="mf03-35"></a>

### MF03-35 · Bàn giao chuyến dịch vụ bổ sung và đối soát vật tư

**Phạm vi bàn giao.** Luồng ở mục 9 và 12 đã có thiết kế (`DESIGNED`). Phiếu 35 ghi đầu vào MF03 cung cấp, chính sách cần bên tiếp nhận xác nhận và hai ca nghiệm thu. Quyền thực thu, tiêu chuẩn trả về tồn khả dụng và chính sách hợp đồng ngoại lệ còn `PENDING` theo mục 21.1, 21.2 và 21.6.

**Dữ liệu đang có.** Mỗi dòng serial trên chi tiết phiếu vật tư cho biết SKU, thiết bị và `issueMovementId` nếu đã xuất. Khi đổi KTV hoặc đóng việc, phiếu đã xuất có thể có `ReconciliationRequired` ở cấp phiếu. Chứng từ xuất và cờ đối soát đều thiếu người nhận, mốc thực nhận và kết quả kiểm từng serial. Ca thay cùng SKU có bằng chứng tháo/lắp riêng ở MF03-34. [Xuất serial](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceMaterialRepository.Serials.cs) · [Đối soát khi đổi người hoặc đóng việc](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceMaterialRepository.Lifecycle.cs) · [Thay cùng SKU](#mf03-34)

**Trình tự theo thiết kế.** KTV đang phụ trách một `ServiceJob` còn mở, có phạm vi công việc xác định. Owner xem tiến độ trong phạm vi hồ sơ. Admin điều phối chuyến. Vai trò ký nhận hàng và cho phép nhập lại tồn chờ phụ trách kho xác nhận.

1. KTV ghi kết quả từng hạng mục, bằng chứng đã sửa/đã kiểm, phần còn lỗi, lý do dừng, thiết bị ở Farm hay mang về, nhu cầu SKU/số lượng và khoảng quay lại đề xuất nếu có. Lấy Farm, Zone, KTV và các serial đã xuất từ hồ sơ. Khi còn hạng mục chưa đạt, lưu báo cáo tiến độ và giữ sự cố mở.
2. KTV đối chiếu bảng kê của lượt, gồm serial đã xuất và serial lỗi đã tháo theo cặp thay. Mỗi serial có đúng một tình trạng. Ghi giờ về HQ thực tế và chênh lệch của từng dòng. Người nhận ghi riêng thời điểm nhận, serial thực nhận, tình trạng, người giao và chứng từ. Lần kiểm định có người, mốc và kết quả riêng.
3. Admin kiểm lượt trước đã về thực tế, lịch KTV, quyền tại Farm, hạng mục còn mở và phiếu cấp cho lượt mới. Tạo lượt kế tiếp trên cùng công việc. Giữ số lượt, KTV, ba mốc lịch và liên kết vật tư riêng. Kiểm lại điều kiện khi lưu để hai Admin cùng thao tác chỉ tạo một lượt. Lịch sử, vật tư và bằng chứng lượt trước vẫn tra được.
4. KTV hoàn thành hạng mục còn lại, kiểm lại phần bị ảnh hưởng khi đổi cấu hình. Chuyển nghiệm thu theo MF03-33/34 khi đủ bằng chứng. Quyết định cuối liên kết đúng phiên bản báo cáo. Dòng kho chưa đủ chứng từ tiếp tục được theo dõi sau khi công việc đóng.

**Ma trận xử lý.** Các thông báo trong bảng là nội dung dự kiến để nghiệm thu. Bằng chứng ở cột cuối là dữ liệu phải đối chiếu trong cùng một lượt kiểm.

| Tình huống và thông báo dự kiến | Người xử lý, dữ liệu MF03 và bước tiếp | Điểm tích hợp và bằng chứng cần có |
|---|---|---|
| Thiếu spare · “Còn hạng mục cần xử lý.” | KTV ghi hạng mục đã đạt, hạng mục còn lỗi, lý do và lượng thiếu. Admin lập lịch bổ sung sau mốc về thực tế. | T08 · Một sự cố, một công việc, hai lượt. Có bằng chứng lượt đầu, lịch lượt sau, phiếu cấp đúng lượt và kết quả kiểm trước nghiệm thu. |
| Serial đã lắp · “Thiết bị đang lắp tại Farm.” | KTV đối chiếu serial mới với cặp thay, Farm và Zone. Dòng này ghi nhận ở Farm. | T10 · Đối chiếu chứng từ xuất và bản ghi lắp MF03-34. Số bút toán nhập lại cho serial đang lắp bằng 0. |
| Spare tốt chưa dùng · “Chờ kho xác nhận thực nhận.” | KTV kê đúng serial đã xuất. Người nhận đối chiếu thực tế. Kho đánh giá điều kiện khả dụng theo quyết định 21.6. | T10 · Đối chiếu lần xuất và biên nhận. Chỉ một lần tăng tồn sau khi đủ điều kiện, kể cả gửi lại. |
| Serial lỗi đã tháo · “Thiết bị lỗi chờ kiểm tra.” | KTV dẫn cặp tháo/lắp và nơi đang giữ. Kho ghi thực nhận và chuyển chờ kiểm/sửa. | T10 · Serial cũ có nguồn từ lần tháo. Có thể tra riêng giờ nhận và kết quả kiểm. Hàng lỗi ở ngoài tồn khả dụng. |
| Thiếu hoặc nhận trễ · “Còn serial chưa nhận.” | KTV ghi serial dự kiến, vị trí cuối và lý do nếu biết. Người nhận bổ sung bằng chứng trên đúng dòng còn mở. | T10 · Đối chiếu tồn tại mốc về HQ và mốc nhận muộn. Nhận từng phần chỉ cập nhật serial thực nhận. Hạn theo dõi chờ 21.6. |
| Mất, hỏng không thu được hoặc nghi bị tráo · “Cần đối chiếu serial và hiện trạng.” | KTV ghi riêng serial dự kiến, mã thực thấy và bằng chứng. Admin chuyển kho xác minh. Giữ dòng dự kiến còn thiếu tới khi có quyết định. | Kho đối chiếu người giữ và chứng từ. Serial thay thế ngoài bảng kê không tạo movement. Căn cứ đóng thiếu và trách nhiệm thiệt hại chờ 21.1/21.6. |
| Vật tư không quản lý theo serial · “Chưa có nguồn tồn cho vật tư này.” | KTV ghi nhu cầu, đơn vị và lượng. Admin chuyển phụ trách kho xác định danh mục và nguồn tồn. | Kho cung cấp cách truy vết cấp/hoàn theo lượng. Đối chiếu nhu cầu với chứng từ trước khi triển khai. Phiếu serial chỉ dùng cho hàng có serial thật. |
| Thiết bị mượn · “Chờ quyết định cho mượn.” | Admin ghi nhu cầu và đầu việc còn mở. Chủ nghiệp vụ và phụ trách hợp đồng xác định người duyệt, hạn trả và căn cứ thu hồi. | Cần quyết định liên kết hồ sơ, serial cho mượn, người giữ và mốc trả. Trong khi chờ, thiết bị mượn chưa được cấp quyền vận hành. |
| Đề xuất khác SKU · “Cần duyệt phương án thay khác SKU.” | Admin ghi SKU gốc, SKU đề xuất, lý do và phạm vi ảnh hưởng. Chuyển phụ trách hợp đồng xét tương thích và điều kiện điều chỉnh. | Đối chiếu phương án được duyệt, yêu cầu sửa hợp đồng và lần kiểm đúng SKU. Luồng thay cùng SKU chỉ nhận spare đúng SKU. |
| Bồi thường · “Chờ quyết định xử lý thiệt hại.” | Admin ghi sự kiện, chứng từ và liên kết serial/hạng mục. Chủ nghiệp vụ cùng phụ trách hợp đồng xác định trách nhiệm, căn cứ và người duyệt khoản tiền. | Cần quyết định truy về sự kiện và chứng từ tài chính nếu phát sinh. Khi chờ, giá và kỳ thuê giữ theo hợp đồng hiện hành. |

**Ngoại lệ khi ghi.** Nếu lượt trước chưa về, báo “Chuyến trước chưa xác nhận về HQ.” Admin kiểm mốc thực tế rồi xét lịch lại. Nếu lịch bị giữ, Admin chọn KTV hoặc giờ khác. Cả hai trường hợp giữ số lượt hiện tại. Với serial trùng, ngoài bảng kê hoặc sai công việc, báo “Vui lòng đối chiếu lại danh sách serial.” KTV sửa toàn bộ bảng kê trước khi ghi. Nếu revision cũ, người thao tác tải lại đúng lượt và đối chiếu bản nháp. Lỗi giữa giao dịch hoàn tác cả lần ghi. Gửi lại sau khi đã thành công phải trả được kết quả cũ. Các trường hợp này cần kiểm số lượt và số movement trước/sau.

**Điều kiện bàn giao tiếp.** Phụ trách kho cùng Admin xác nhận bằng văn bản ai ký thực nhận, ai cho phép khả dụng, bằng chứng kiểm, thời hạn theo dõi và căn cứ đóng thiếu. Chủ nghiệp vụ cùng phụ trách hợp đồng xác nhận phạm vi vật tư, quyền cho mượn/đổi SKU/bồi thường, thời hạn mượn và trường hợp điều chỉnh hợp đồng. MF03 cần tham chiếu quyết định, chứng từ, serial, lượt và trạng thái từ bên sở hữu mỗi nghiệp vụ. Đầu mối lịch dùng chung cần xác nhận cách nhận nguồn `ServiceJob` cho chuyến và lịch bận quy định tại mục 14.1.

**Mức kiểm chứng.** Đã đối chiếu mã cấp vật tư và vòng đời phiếu. Chuyến dịch vụ nhiều lượt và bảng kê thực nhận theo chuyến còn chờ triển khai. T08/T10 ở mục 19 là ca `UNVERIFIED` cho MF03-35. Khi có tích hợp, chạy trên API và DB tạm, lưu ID công việc, từng lượt, revision, ảnh màn theo vai trò, chứng từ xuất/nhận và chênh lệch tồn theo serial. Kiểm cả gửi lặp, sai người, sai lượt và nhận sau khi đóng việc.


<a id="mf03-34"></a>

### MF03-34 · Mốc vận hành khi thay serial cùng SKU · `IMPLEMENTED`

Ngày 09/12/2026, chủ dự án chọn thứ tự MF02 kiểm đạt → Owner xác nhận → Admin duyệt báo cáo cuối. Quyết định này thay đề xuất cho vận hành sau ACK hoặc kiểm đạt trong lúc chờ duyệt. KTV và Admin thực hiện các bước 8.1–8.2. Hợp đồng, Farm/Zone, kỳ thuê và snapshot lúc ký tiếp tục theo dòng thuê gốc.

**Luồng đã triển khai.** Tiền điều kiện là công việc sửa chữa điện tử đang thực hiện hoặc làm lại, hợp đồng còn hiệu lực, KTV đang phụ trách và có serial khác cùng SKU đã duyệt xuất cho đúng việc. Admin xem phiếu xuất, KTV xem tên và mã thiết bị trên hồ sơ.

1. KTV chọn serial thay, nhập ghi chú phương án (1–2.000 ký tự) và các dòng chi phí nếu có. Admin duyệt. Nếu tổng dương, chủ hợp đồng còn quyền Farm phải đồng ý đúng báo giá.
2. KTV đối chiếu thiết bị tại vườn, ghi tình trạng, vị trí và người giữ (1–2.000 ký tự), xác nhận tháo. Backend kiểm phạm vi, lịch bay và thu hồi, ghi giờ tháo và dừng quyền cũ. Lúc lắp, UAV/gateway cần mã phần cứng đã đăng ký đúng loại, dài tối đa 100 ký tự. Cảm biến kế thừa node và kênh. KTV giữ điểm lắp cũ hoặc nhập đủ vĩ độ và kinh độ trong miền hợp lệ. Giờ lắp do Backend ghi.
3. Các cụm bị ảnh hưởng nhận cấu hình mới, mỗi cụm cần hai ACK đúng version/hash. KTV đọc lại xác nhận gateway trên màn chi tiết. Khi có phép kiểm cảm biến, KTV chuẩn bị lần kiểm, MF02 gửi kết quả theo executionId và quyền công việc, hệ thống kiểm đúng serial, setup và phiên bản. Với SKU thiếu phép kiểm, KTV ghi biên bản thực địa đã đối chiếu với MF02. Cả hai nhánh cần ghi bằng chứng dài 1–2.000 ký tự sau cắt khoảng trắng.
4. KTV nộp báo cáo điện tử theo MF03-33. Mỗi bản lưu cặp serial, mốc tháo/lắp/kiểm, người và nội dung xác minh. Owner xác nhận đúng bản. Admin duyệt khi quyền thuê, hiện trạng, bằng chứng và bản xác nhận còn hợp lệ. Giao dịch thêm liên kết Farm/Zone, mở quyền ở mốc duyệt và ghi lịch sử hợp đồng. Sự cố mới có thể tham chiếu chính serial thay thế.

| Ngoại lệ | Xử lý và tác động dữ liệu |
|---|---|
| Danh sách thiết bị thay trống | KTV và Admin đối chiếu SKU, người nhận và chứng từ xuất. KTV chọn lại sau duyệt xuất. |
| “Thiết bị đang được Mission hoặc lịch bay sử dụng.” | KTV dừng tại bước đang làm. Admin kiểm tra lịch liên quan. Giao dịch lỗi giữ nguyên hiện trạng đã lưu ở bước trước. |
| “Chờ ACK của cả hai gateway trên cấu hình hiện hành.” hoặc kết quả MF02 chưa đạt đúng serial | MF02/KTV kiểm cấu hình, gửi ACK hoặc chạy lại phép kiểm. Công việc vẫn chờ xác minh, quyền vận hành chưa mở. |
| “Công việc đã thay đổi. Vui lòng tải lại phiên bản mới nhất.” hoặc mất phản hồi | KTV đối chiếu revision, serial và các mốc đã ghi trước khi tiếp tục. Lệnh tháo/lắp dùng revision của việc. Admin có thể gửi lại cùng quyết định duyệt cuối đã ghi. |
| Owner phản ánh, Admin trả hoặc quyền Farm thay đổi | Áp dụng MF03-33. KTV xử lý và nộp đúng bản mới khi cần. Thiết bị giữ trạng thái đã lắp, việc chỉ đóng sau đủ xác nhận và duyệt. |

**Ví dụ nghiệm thu T05.** Hai serial minh họa A và B cùng SKU tại Zone A. KTV tháo A lúc 08:00, lắp B lúc 08:10. ACK lúc 08:14, MF02 kiểm đạt lúc 08:20, Owner xác nhận lúc 08:35 và Admin duyệt lúc 09:00. Các mốc cùng ngày, giờ Việt Nam.

| Mẫu hoặc sự kiện | Kết quả dự kiến |
|---|---|
| A đo 07:58, thu 07:59, gửi đến 09:05 với grant và bằng chứng hợp lệ | Ghi cho A theo scope và quyền lúc thu. Gửi lại cùng nội dung giữ một số đo. |
| A đo 07:59, thời điểm thu đã xác minh đúng 08:00 | Từ chối mẫu vận hành theo quyền cũ đã kết thúc. |
| B gửi mẫu thử lúc 08:20 theo quyền công việc | Gắn đúng lần thử, cấu hình và serial B. Dashboard và cảnh báo vận hành loại mẫu này. |
| B thu vận hành lúc 08:40, gửi đến 09:05 | Từ chối vì lúc thu mới có Owner xác nhận. Duyệt sau đó không hợp thức hóa mẫu này. |
| B thu đúng 09:00 sau giao dịch duyệt thành công | Nhận theo quyền mới nếu toàn bộ điều kiện vận hành còn đạt. Lưu serial, setup, Farm/Zone và hợp đồng của mẫu. |
| Quyền thuê hết hạn trước 09:00 hoặc báo cáo đã đổi phiên bản | Admin nhận lý do không thể duyệt. Giữ việc mở và hiện trạng lắp đã ghi. Admin đối chiếu hợp đồng hoặc yêu cầu xác nhận lại đúng bản. |
| A có khoảng thu sớm nhất trước 08:00 và muộn nhất từ 08:00 | Lưu riêng chờ Admin đối soát trên serial A. Kể cả khi cận trên đúng 08:00. |
| B có khoảng bất định cắt qua 09:00 | Chính sách tại mốc kích hoạt mới còn `PENDING`. |

**Đối soát mẫu ngoại tuyến · Backend `IMPLEMENTED`.** Tiền điều kiện là bằng chứng ngoại tuyến của MF02 hợp lệ, khớp Mission, kênh, grant và setup/serial MF01 có mốc tháo.

1. Gateway đồng bộ mẫu. Nếu cận dưới từ mốc tháo trở đi, Backend trả `SERIAL_REMOVED_BEFORE_COLLECTION`. Nếu cả khoảng trước tháo, áp dụng kiểm quyền MF02 thông thường. Nếu khoảng cắt ngang, Backend giữ mẫu với `PENDING_TIME_REVIEW`. Riêng đăng ký thu hồi đúng mốc tháo vẫn cho lưu chờ. Mẫu chờ đứng ngoài lịch sử vận hành, cảnh báo và điều kiện bắt đầu Mission.
2. Admin mở danh sách hoặc hồ sơ bằng mã mẫu. Backend lấy serial, kênh, Farm/Zone, mốc tháo, giờ đo và hai cận từ dữ liệu gốc. Admin chọn duyệt hoặc loại, ghi bằng chứng MF02/KTV hoặc lý do loại (1–2.000 ký tự sau khi cắt khoảng trắng). Khi duyệt, nhập thời điểm thu có độ chính xác đến microsecond, trong khoảng sai số kể cả hai cận, từ lúc đo và trước lúc tháo.
3. Backend kiểm lại scope grant, đăng ký, mốc tháo và Mission tại thời điểm đã xác minh. Khi duyệt, cập nhật cùng ID số đo, giữ provenance, lưu thời điểm thu ban đầu và audit, áp dụng quy tắc bắt đầu Mission và đánh giá cảnh báo MF02 một lần. Khi loại, lưu quyết định cùng lý do, tiếp tục loại mẫu khỏi dữ liệu vận hành.
4. Thiếu bằng chứng hoặc sai giờ trả `400`, Admin sửa và gửi lại. Sai vai trò trả `403`, chuyển hồ sơ cho Admin. Mẫu không tồn tại trả `404`, Admin kiểm mã. Quyền lịch sử không khớp trả `409`, mẫu tiếp tục chờ Admin đối chiếu hoặc loại. Quyết định khác với quyết định đã lưu trả `409`, Admin đọc lại hồ sơ; gửi lại cùng quyết định nhận kết quả đã lưu.

**Phạm vi và bằng chứng.** MF01/MF03 chịu trách nhiệm lịch sử tháo/lắp và giao dịch duyệt. MF02 chịu trách nhiệm grant, ACK và nhận diện mẫu thử. SKU chưa có phép kiểm dùng biên bản thực địa MF02/KTV. MF02/KTV/QA phụ trách bằng chứng thiết bị thật (`UNVERIFIED`), hạn ACK và ngưỡng chất lượng theo SKU. Với mốc kích hoạt mới, kiểm grant hiện hành của MF02 từ chối toàn khoảng có cận dưới trước `ValidFrom` (`COLLECTION_TIME_OUTSIDE_GRANT`). Mở rộng đối soát cho trường hợp đó còn `PENDING`. [Handover MF02](../devices/HANDOVER_MF02_BACKEND_DELTA.md) · [Quyền hợp đồng](MF01_BUSINESS_WORKFLOWS.md#uc-028)

**Kiểm chứng hành trình ngày 09/12/2026.** Trên API thật, PostgreSQL tạm và TestMailbox, bốn ca thay cảm biến, UAV, gateway cảm biến và gateway UAV kiểm từ sự cố đến báo cáo, duyệt cuối và tạo sự cố mới trên spare. Ca gateway UAV phục vụ hai Zone: ACK của riêng một cụm vẫn bị từ chối. Ca UAV có Mission giữ thiết bị kiểm giao dịch lắp thất bại và gửi lại sau khi giải phóng lịch. Ca cảm biến kiểm serial thay vẫn có đơn giá 175.000 đồng/tháng và hai mốc kỳ thuê của dòng gốc trong danh mục dùng chung cho gia hạn và chuyển cây. Hai ca mẫu ngoại tuyến và ba ca hồi quy nghiệm thu dùng cùng lượt kiểm. Tổng 9/9 đạt trên bản cuối, log cục bộ `.local/mf03-34-acceptance.log`. Edge dùng API giả lập có hai kịch bản đạt ở 1440/768/390 px. KTV nhập và nộp báo cáo, Owner xác nhận đúng bản, Admin duyệt và đối soát thời điểm thu. Firmware/ACK thực địa còn `UNVERIFIED`. [Ca thay serial](../../tests/FarmMonitoring.IntegrationTests/Maintenance/DeviceIncidentTests.SerialReplacement.cs)

**Đối soát qua API · `TESTED` ngày 09/12/2026.** PostgreSQL tạm áp dụng migration. Hai biến thể của ca tích hợp dùng grant và proof MF02, một biến thể giữ registration dùng chung, biến thể kia thu hồi cùng mốc tháo. Đã kiểm hai cận chạm mốc, chữ ký sai, Owner bị chặn, lịch sử trước/sau, quyết định duyệt/loại, thu hồi độc lập, gửi lặp, tranh duyệt và chặn hạ schema có hồ sơ đã chốt. Cảnh báo và nhật ký bắt đầu Mission chỉ ghi một lần. Ca hồi quy thứ ba kiểm grant hợp lệ trước khi quyền thuê hết hạn. Fixture ghi mốc tháo trên setup, dùng TestMailbox và chưa mô phỏng KTV tháo thực tế. [Ca đối soát](../../tests/FarmMonitoring.IntegrationTests/Rentals/RentalEntitlementTests.cs)

**Kiểm chứng đồng bộ theo thời điểm · `TESTED` ngày 09/12/2026.** Nhóm unit test Backend dùng repository giả đạt 12/12. Hai ca mới gửi cùng một kênh theo hai thứ tự. Mẫu thu trước tháo giữ serial và setup cũ, mẫu thu đúng lúc tháo bị từ chối, mẫu thu đúng lúc bắt đầu quyền mới giữ serial và setup mới. Các ca còn lại kiểm định danh kênh, gửi lại và tương thích bằng chứng offline. Fixture cung cấp sẵn các khoảng quyền. Ca integration thay điện tử đã kiểm riêng việc sinh các mốc tháo và duyệt cuối trên PostgreSQL. [Ca kiểm theo từng mẫu](../../tests/FarmMonitoring.UnitTests/DeviceIntegration/DynamicMeasurementTests.cs) · [Đồng bộ số đo](../../src/FarmMonitoring.Application/Features/DeviceIntegration/Services/SyncService.cs)

<a id="mf03-32"></a>

### MF03-32 · Phản hồi lời mời và giữ lịch dịch vụ · `IMPLEMENTED`

**Quyết định ngày 09/12/2026.** Chủ dự án duyệt luồng Admin mời KTV. Quy tắc này thay thao tác giao thẳng khi Admin tạo, đổi lịch, đổi người hoặc mở lại việc. Công việc cũ và việc bảo trì định kỳ do hệ thống tạo ở `ASSIGNED` vẫn cho KTV bắt đầu trực tiếp.

**Tác nhân và tiền điều kiện.** Admin điều phối một sự cố có thiết bị đủ điều kiện hoặc mở công việc được phép phân công lại. KTV đang hoạt động và được mời mới có thể phản hồi. Owner có quyền theo hợp đồng và Farm được xem công việc.

1. Admin chọn loại dịch vụ, nhập giờ rời trụ sở, đến nông trại, về trụ sở theo giờ Việt Nam, chọn KTV và nhập ghi chú bắt buộc, tối đa 2.000 ký tự. Giờ đi ở tương lai, đi ≤ đến ≤ về, giờ về phải sau giờ đi và cách giờ đến tối đa 24 giờ. Khi đổi phân công, giữ loại dịch vụ và gửi revision đang xem.
2. Hệ thống kiểm toàn khoảng đi/về trên lịch chung MF01/MF03, ngày công tác theo giờ đến Farm và các chuyến chưa về. Giao dịch ghi lời mời `PENDING_ACCEPTANCE`, giữ lịch, ghi sự kiện `INVITED` và thông báo cho KTV cùng chủ hợp đồng. Lượt đổi phân công tăng revision. Hạn là mốc sớm hơn giữa giờ rời trụ sở và 5 giờ từ lúc mời.
3. KTV mở chi tiết và chọn nhận trước hạn. Backend kiểm quyền, revision, lấy khóa lịch, kiểm lại lịch và thời gian trước khi ghi `ACCEPTED`. Hệ thống giữ chỗ. KTV bấm “Bắt đầu công việc dịch vụ” để chuyển sang `IN_PROGRESS`.
4. KTV có thể nhập lý do và từ chối trước hạn. Hệ thống ghi `DECLINED` cùng lý do, nhả lịch và thông báo Admin phân công lại. Việc khác có thể mời KTV theo lịch còn trống. Từ chối có hiệu lực cho cùng mã việc kể cả khi đổi ngày.
5. Từ đúng hạn chót, lịch và màn chi tiết coi lời mời là hết hiệu lực. Worker hoặc thao tác ghi sẽ ghi `INVITATION_EXPIRED`, tăng revision và thông báo Admin. Admin có thể mời lại cùng KTV. Lịch mới có revision và hạn phản hồi riêng.

| Tình huống | Thông báo hoặc kết quả | Người xử lý, dữ liệu và bước tiếp |
|---|---|---|
| Thiếu mốc hoặc sai thứ tự | API trả 400. FE cũ hiển thị “Nhập giờ rời trụ sở trong tương lai, giờ đến nông trại và giờ về trụ sở theo đúng thứ tự.” | Chưa tạo việc hoặc giữ lịch. Admin mở FE mới và nhập đủ ba mốc. |
| Giờ về vượt giới hạn | “Giờ về trụ sở cách giờ đến nông trại tối đa 24 giờ.” | Admin sửa giờ. Lịch đang lưu giữ nguyên. |
| Trùng công tác trong ngày hoặc còn chuyến chưa về | “Kỹ thuật viên đã có một công tác hiện trường trong ngày theo giờ Việt Nam.” hoặc “Kỹ thuật viên còn chuyến chưa xác nhận về HQ.” | Lệnh bị chặn không ghi lời mời. Admin chọn ngày hoặc KTV khác. |
| Phản hồi sai người hoặc sai phiên bản | 403 khi sai quyền. KTV dùng revision cũ nhận 409 “Lời mời đã thay đổi. Vui lòng tải lại.” | Lời mời hiện hành giữ nguyên. Người thao tác mở lại hồ sơ theo quyền. |
| Thiếu lý do hoặc mời lại KTV đã từ chối | Nút từ chối chỉ bật khi có lý do, giới hạn 2.000 ký tự. API chặn mời lại với “Kỹ thuật viên đã từ chối công việc này.” | KTV bổ sung lý do trước hạn hoặc Admin chọn người khác cho việc này. |
| Đến hạn trong lúc chờ khóa lịch hoặc phản hồi muộn | 409 “Đã hết hạn phản hồi.” | Ghi hết hạn một lần và nhả lịch. Admin chọn lịch còn trống để mời lại. |

**Bằng chứng ngày 09/12/2026 · `TESTED`.** Edge đạt 2/2 trên API thật, PostgreSQL tạm và TestMailbox. Ca nhận đi tới xuất vật tư, trả báo cáo, Owner xác nhận và Admin đóng. Ca từ chối kiểm lý do, chặn mời lại cùng việc, cho mời ở việc khác, quyền Owner, revision cũ, mời lại sau hết hạn và bắt đầu việc `ASSIGNED` dựng bằng fixture. Ảnh ở FE `.local/paid-browser-farm_auth_tests_48f1721470845f68/` tại 1440/768/390 px. Ca Edge mô phỏng hết hạn bằng cách chỉnh deadline trong DB tạm. Sáu ca tích hợp lịch và nghiệm thu đạt. Một ca dùng đồng hồ kiểm thử và khóa PostgreSQL thật để xác minh bấm nhận trước hạn 1 ms, nhả khóa đúng hạn chỉ ghi sự kiện hết hạn. [Ca tích hợp lịch](../../tests/FarmMonitoring.IntegrationTests/Maintenance/ServiceSchedulingTests.cs)

**Nâng cấp và giới hạn.** Edge đạt cả bốn lượt trên DB tạm `farm_auth_tests_d6cf506cc98694ab`. FE cũ gửi biểu mẫu một mốc thấy lỗi tiếng Việt, không phát sinh việc mới. Đối chiếu đủ 24 hàng lịch sử trong 10 bảng và 43 khóa ngoại gốc. Quay lui bundle FE cũ đã được kiểm trên schema mới. Chạy hạ schema và tổ hợp hai Admin đồng thời mời qua hai màn MF01/MF03 sau nâng cấp còn `UNVERIFIED`. Mốc nhận vật tư ở MF03-19 còn `PENDING` với chủ nghiệp vụ và phụ trách kho. [API dịch vụ](../api/API.md) · [Lịch chung](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/TechnicianCalendar.cs) · [Ghi lời mời và phản hồi](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceJobRepository.cs)

<a id="mf03-33"></a>

### MF03-33 · Quyết định về phí và nghiệm thu trên hồ sơ điện tử · `TESTED`

**Phạm vi triển khai ngày 09/12/2026.** Áp dụng cho việc `REPAIR` tạo mới từ sự cố có hợp đồng điện tử và giữ nguyên serial. Chủ hợp đồng còn quyền Farm quyết định về phí và kết quả nghiệm thu. Thay serial điện tử thuộc MF03-34. Bồi thường và thu ngoài hệ thống chuyển phụ trách hợp đồng xử lý thủ công.

**Quy trình giấy và hồ sơ đã mở trước nâng cấp.** KTV được phân công lập phương án từ giá linh kiện đã công bố. Backend lưu phiên bản giá, số lượng, đơn giá, bảo hành, lý do và tổng. Admin duyệt trước khi KTV thực hiện. Các hồ sơ thuộc quy trình này cần ảnh thỏa thuận khi thực hiện và ảnh biên bản bàn giao khi nộp báo cáo. Chủ hợp đồng còn quyền tại Farm xác nhận báo cáo mới nhất. Admin trả làm lại được từ `REPORT_SUBMITTED` hoặc `OWNER_CONFIRMED`. Duyệt để đóng đòi hỏi Owner đã xác nhận đúng bản, đủ chứng từ và cả hai phép kiểm đạt. [Phương án và giá](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/OperationsRepository.cs) · [Quyết định theo báo cáo](../../src/FarmMonitoring.Infrastructure/Repositories/Maintenance/ServiceReportRepository.cs)

**Quy trình điện tử mới · `IMPLEMENTED`.**

1. Khi tạo công việc, Backend xác định cách nghiệm thu từ nguồn hợp đồng và mốc áp dụng. Giữ quy trình đó qua các lần đổi KTV, làm lại hoặc mở lại cùng mã việc. Hợp đồng giấy và việc tồn tại trước chuyển tiếp tiếp tục dùng chứng từ của quy trình đã mở.
2. KTV nhập ghi chú và từng dòng linh kiện. Dùng giới hạn hiện hành: tối đa 100 dòng, số lượng 1–1.000 mỗi dòng, lý do bảo hành hoặc tính phí tối đa 1.000 ký tự. Admin xem giá đã lưu và duyệt hoặc trả. Tổng 0 đồng sau bảo hành cho phép thực hiện khi Admin duyệt. Tổng dương cần đúng chủ hợp đồng còn quyền Farm chấp thuận trước khi thực hiện.
3. Owner xem và quyết định trên đúng phiên bản báo giá. Từ chối chuyển về Admin xử lý. Sửa nội dung, số lượng, giá hoặc diện bảo hành tạo phiên bản mới và yêu cầu duyệt lại theo tổng mới. Admin thu hồi bản `APPROVED` trước thực hiện và nhập lý do tối đa 2.000 ký tự. Bản đó chuyển `SUPERSEDED`. Owner từ chối phải nhập lý do tối đa 2.000 ký tự và phương án thành `REJECTED`. Lưu bản cũ cùng quyết định. Ghi nhận đồng ý báo giá chỉ cho phép thực hiện phương án.
4. Với việc điện tử mới, KTV ghi nhận thực hiện và nộp báo cáo theo đúng thiết bị cùng kết quả kiểm. Dùng bằng chứng công việc và xác nhận từ tài khoản có quyền thay cho hai ảnh giấy ký. Báo cáo hoàn tất cần đạt cả kết nối và vận hành. Owner có thể xác nhận hoặc phản ánh có lý do. Ghi chú quyết định từ 1–2.000 ký tự sau khi kiểm tra khác rỗng. Mỗi phản hồi lưu người, giờ máy chủ, mã và phiên bản báo cáo.
5. Khi có phản ánh, sự cố còn mở và chờ Admin ghi hướng xử lý. Việc chuyển `REPORT_DISPUTED` khi Owner gửi phản ánh. Admin ghi hướng xử lý để chuyển `REWORK`. KTV thực hiện phần cần sửa rồi nộp phiên bản tiếp theo. Owner quyết định lại trên bản mới. Admin chỉ đóng sau khi bản mới nhất đủ bằng chứng và đã được Owner xác nhận. Tiếp tục lưu lịch sử từng vòng.

| Tình huống cần nghiệm thu | Thông báo dự kiến và người xử lý | Dữ liệu và bước tiếp |
|---|---|---|
| Người cùng Farm nhưng sai chủ hợp đồng hoặc đã mất quyền | Báo giá trả 403 “Chỉ chủ hợp đồng còn quyền tại nông trại mới được xem và phản hồi báo giá điện tử.” Người dùng mở lại hồ sơ theo quyền. | Từ chối ghi quyết định. Nếu thiếu người đủ quyền, Admin chuyển phụ trách hợp đồng xác minh. |
| Báo giá bị thay sau khi Owner đã đọc hoặc đồng ý | “Báo giá đã thay đổi. Vui lòng xem phiên bản mới nhất.” Admin và Owner đọc lại. | Giữ quyết định cũ trên bản gốc. KTV chờ đủ duyệt cho bản mới. |
| Owner từ chối khoản phí | “Chủ hợp đồng đã từ chối báo giá.” Admin xem quyết định và trao đổi phương án. | Giữ việc mở, chặn thực hiện bản bị từ chối. Nếu thay đổi phương án, KTV lập bản mới. |
| Phản ánh thiếu lý do hoặc gửi trên báo cáo cũ | Biểu mẫu yêu cầu ghi chú. API trả 400 khi ghi chú trống hoặc quá dài. Khi chọn sai bản, API trả 409 “Vui lòng xem phiên bản báo cáo mới nhất.” Owner bổ sung hoặc đọc lại. | Lượt không hợp lệ không tạo vòng xử lý. Quyết định đã lưu chỉ có hiệu lực cho đúng bản. |
| Admin duyệt sớm, phép kiểm chưa đạt hoặc đang có phản ánh | Hiển thị lý do đang chờ Owner, kết quả kiểm hoặc xử lý phản ánh. | Giữ sự cố mở. Admin điều phối và KTV nộp lại nếu cần. Quá hạn phản hồi tiếp tục chờ xử lý. |
| Việc điện tử đang ở bước thực hiện, chờ duyệt hoặc làm lại lúc chuyển tiếp | Cho người dùng thấy chứng từ giấy và thao tác hiện hành của hồ sơ đó. | Giữ ảnh, báo cáo và xác nhận đã ghi. Dù nộp phiên bản tiếp theo, cùng mã việc vẫn dùng quy trình cũ. |

**Bằng chứng.** Ca MF03-30 và MF03-32 trên API thật xác nhận luồng hiện hành có chứng từ giấy. Ca giá niêm yết thay đổi và dòng bảo hành trên giao diện dùng API mô phỏng ở MF03-14. Ma trận nghiệm thu gồm quyền sai chủ, thay tổng sau đồng ý, phản ánh và nộp lại, từ chối quyết định bản cũ, đóng sớm và hồ sơ qua chuyển tiếp. Đã kiểm 3/3 ca tích hợp trên PostgreSQL tạm, gồm quyền Owner bị thu hồi, sai chủ cùng Farm, bản báo cáo cũ và hai tình huống giữ quy trình giấy. Log Backend `.local/mf03-33-integration-results.log`. Edge đạt luồng ba vai trò cùng một ca hồi quy lời mời trên API thật, PostgreSQL tạm và TestMailbox. Owner từ chối 150.000 đồng, bản 300.000 đồng đã chấp thuận được thu hồi; quyết định cũ trả 409. Owner đồng ý lại bản 450.000 đồng. Báo cáo 1 giữ phản ánh cùng hướng xử lý, báo cáo 2 được xác nhận rồi duyệt đóng. Chứng từ xuất và serial đã được đối chiếu trong DB. Ảnh FE `.local/paid-browser-farm_auth_tests_60fa9a8c12928f1f/`. Diễn tập client qua nâng cấp đạt 4/4 chặng, việc cũ giữ revision 7 và cách nghiệm thu giấy. Bằng chứng FE `.local/paid-browser-farm_auth_tests_54d2be87db0a620f/`. Phần cứng thật và hạ schema sau khi có dữ liệu điện tử còn `UNVERIFIED`. [Bằng chứng luồng hiện hành](#mf03-30) · [Giá và chứng từ](#mf03-14)
