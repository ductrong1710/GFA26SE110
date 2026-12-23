# Thiết lập ESP8266 trong MF01

## Trạng thái và phạm vi
IMPLEMENTED trong source local: Wizard ba bước, chuẩn bị identity trong transaction hiện có, setup intent bền vững, Pi tự enrollment/publish/reconcile và signed provisioning hiện hành. Không tự nghiệm thu, kích hoạt rental, mở operational collection hoặc điều khiển UAV. Source Pi đang dùng là nhánh `pi` trong thư mục RaspberryPi; nhánh `RaspberryPi` là implementation khác và không được cập nhật hay merge trong task này.

## Administrator chuẩn bị một lần
- Sau migration `SystemDriverPublisher`, khởi động lại API. Backend tự công bố [manifest ESP8266 vật lý 1.3.0](devices/DRIVER_CATALOG.md#official-esp8266-release) gồm DHT11 và SOIL_MOISTURE. Admin không cần tải JSON cho hai driver này. Nếu có xung đột, đối chiếu cảnh báo khởi động và danh mục hiện có trước khi xử lý.
- Cấp serial đúng SKU/Zone, xác nhận vị trí theo MF01, khai báo hardware profile ESP8266 và chọn đúng loại cảm biến cho SKU. Driver phải ACTIVE và khớp manifest thật. Không hardcode SKU/GPIO.
- Đưa Pi vào hệ thống bằng gateway credential hiện có, cấu hình HTTPS Backend, AP thật, interface/IP/subnet, service account và thư mục dữ liệu riêng. Với lắp mới, chọn **Xác nhận Raspberry Pi** để thiết lập tại mặt đất. Chỉ chọn **Xác nhận liên kết** khi đã gắn UAV thật. Pi đã có danh tính không cần đăng ký lại. Xác nhận serial không sinh khóa truy cập.
- Bật `MANAGED_SETUP_ENABLED=true`, `PROVISIONING_ENABLED=true`, `DRIVER_CATALOG_ENABLED=true` trên Pi. Cấp `ESP_SETUP_GATEWAY_SSID`, `ESP_SETUP_GATEWAY_PASSWORD` từ AP thực tế. Không đổi AP đang hoạt động bằng worker.
- Khi chạy API trong Development, khởi động lại API sau khi cập nhật. Nếu chưa đặt `DeviceBootstrap__Directory`, API dùng `LocalApplicationData/SmartFarm/Development/DeviceBootstrap` của tài khoản chạy API (trên Windows là `%LOCALAPPDATA%\SmartFarm\Development\DeviceBootstrap`). Thư mục được tạo khi lưu. Cấu hình đường dẫn tuyệt đối có sẵn được ưu tiên. Nếu không có thư mục hồ sơ người dùng hợp lệ, cần đặt đường dẫn tuyệt đối riêng ngoài repo/webroot. Chỉ cấp quyền cho tài khoản dịch vụ và giữ khóa Data Protection bền vững. Kiểm thử tự động phải dùng kho tạm riêng.
- Cần URL HTTPS cho Pi với chứng chỉ hợp lệ và mạng cho phép Pi truy cập. Riêng profile `device-http` không cung cấp HTTPS. Bật `INSTALLATION_GROUND_TEST_ENABLED=true` cho Pi kiểm thử chưa ghép UAV, đặt `uav_id` thành null, bật chế độ trực tuyến, tắt `GROUND_COLLECTION_ENABLED` và `OFFLINE_COLLECTION_ENABLED`.
- Bảo vệ data_dir Pi bằng quyền OS. `managed-setup.json` chứa credential, mode 0600 trên Linux; không đưa vào Git/log/backup plaintext. Trên Windows thử nghiệm phải dùng ACL thư mục riêng; mode POSIX không thay thế ACL.

## Technician thực hiện
**Công việc có bản đồ xác nhận vị trí.** KTV được phân công mở **Lắp đặt thiết bị → Tổng quan vị trí lắp đặt**, chọn Zone và xem dòng serial ESP8266 ngay dưới bản đồ. Sau khi xác nhận vị trí và chân nối, hệ thống tự chuẩn bị cấu hình. Khi Pi đã gửi cấu hình còn hiệu lực, bấm **Copy cấu hình ESP8266 → Sao chép JSON cấu hình**, rồi thực hiện Quick Setup như bước 3 dưới đây. Nếu nút bị khóa, kiểm tra trạng thái liên kết và Pi ngay tại dòng thiết bị. Nếu chưa có khóa Pi, quản trị viên cần tạo khóa truy cập cho đúng bộ thu và cấu hình Pi để kết nối máy chủ. Nếu không tải được trạng thái, KTV bấm **Tải lại trạng thái** tại đúng serial. Thao tác này chỉ đọc lại trạng thái, không gửi lại đấu nối hay đọc JSON chứa khóa. Trong lúc lỗi, hệ thống đóng hộp thoại và ẩn nút Copy đến khi xác minh lại được quyền. Khi mất quyền hoặc đổi phân công, đóng hộp thoại và kiểm tra lại công việc với quản trị viên. Mở và sao chép không lưu lại vị trí, không tạo phiên bản và không xác nhận kiểm thử.

**Công việc dùng trình thiết lập từng bước**

1. Công việc được phân công → Lắp đặt → Thiết bị → Kết nối thiết bị → card ESP → **Thiết lập thiết bị**.
2. Bước Cấu hình tự hiển thị Farm/Zone/serial/board, Pi và cảm biến đã xác nhận vị trí. Một Pi hợp lệ được chọn sẵn. Chọn cảm biến, GPIO đúng thực tế, xác nhận serial/đấu nối, bấm **Lưu và chuẩn bị cấu hình**. Không nhập ID hoặc chọn lại driver. GPIO đã lưu được gợi lại. Driver nhiều chân hoặc cấu hình tùy biến không đủ default được giữ ở luồng nâng cao, không bỏ validation.
3. Bước Kết nối chờ Pi tự nhận target, tạo hoặc dùng lại trusted credential, publish bootstrap. Với board mới chọn Ghép nối ESP8266 không dây theo hướng dẫn cuối trang. Nếu dùng Quick Setup dự phòng, giữ FLASH năm giây sau khi khởi động, bấm Copy, nối AP ESP, mở http://192.168.4.1, Quick Setup → Preview → Save. Quay lại mạng truy cập SmartFarm.
4. Bước Kiểm tra hiển thị heartbeat/capability/ACK/kết quả kiểm thử hiện hành. Sau ACK thật có thể hoàn tất thiết lập và chuyển sang tab Kiểm thử. Thao tác này không hoàn tất công việc/nghiệm thu.

## Backend tự động xử lý
- Prepare giữ locks, revision, transaction và guard job/assignment/serial/Zone/position hiện có. Nếu serial vật lý đã xác nhận chưa có Gateway, tạo bản ghi IoT OFFLINE không cấp gateway credential; tái sử dụng Gateway đúng serial nếu không bị chiếm dụng. Sensor Node theo MF01-SG-{gatewayId}, registration và channel tiếp tục dùng SaveCluster.
- Setup intent nằm trong JSON snapshot `InstallationGatewayConfiguration`, không tạo EF migration. Trường mới nullable bị bỏ khỏi serialization khi null để giữ hash/snapshot cũ.
- Chuẩn hóa kênh firmware về chính channel đã bind trong Backend, dùng alias protocol AIR_TEMPERATURE/TEMPERATURE và AIR_HUMIDITY/HUMIDITY; loại đo không khớp bị chặn để Admin đối soát.
- GET setup chỉ trả metadata; secret chỉ ở GET bootstrap có authorization/no-store. ACK cũ không chứng minh intent mới đã áp dụng.
- Reconcile chỉ từ Pi đúng scope; recheck hash intent dưới job lock, capability, driver, pins và channels bằng SaveDynamicSensors. Không ghi đè cấu hình nâng cao mới hơn khác intent.

## Pi tự động xử lý
- Poll `installation-setup-targets` mỗi 30 giây (backoff khi lỗi), chỉ có target của Pi với setup intent do KTV đang được phân công xác nhận.
- Giữ riêng manual trusted_nodes và managed nodes; không sửa file cấu hình manual. Credential mới do Pi sở hữu, sinh một lần cho identity đã được Backend xác nhận, lưu atomic + fsync + readback trước publish. ESP chưa được xem là biết secret cho đến khi KTV paste và đăng ký có xác thực.
- Restart đọc credential đã lưu nhưng không cấp registration từ cache cho đến khi có authority mới. Lease registration managed tối đa 60 giây, hết hạn khi WAN lỗi; không xóa queue/credential. Job bị thu hồi không còn cấp lease setup. Khi chuyển vận hành, chỉ duy trì node nếu collection-targets vận hành hiện hành khớp identity.
- Mỗi target publish lại tối đa mỗi 5 phút; mất ACK/restart dùng lại cùng key. Không rotate khi Copy. GET bootstrap TTL vẫn 24 giờ nhưng quyền job/mapping được kiểm mỗi lần.
- Worker POST reconcile để chuyển intent sang firmware revision sau capability thật. Catalog và ProvisioningWorker hiện có relay `/drivers`, signed `/config`, outbox ACK. SAVED khác APPLIED.
- `publish-setup DEVICE_CODE --job-id JOB_ID` vẫn là fallback manual. Với managed identity, retry worker dùng kho managed; không tự xuất secrets qua command line.

## Khôi phục và ngoại lệ
- Chưa vị trí/thiếu Pi/driver: Wizard giải thích, Admin/KTV hoàn tất dữ liệu rồi mở lại; không tạo giá trị mặc định giả.
- Pi offline/thiếu AP profile/chưa bật worker: chưa bật Copy; operator kiểm tra cấu hình service và logs chỉ có loại lỗi, không payload. **PENDING:** chuyển mã lỗi chi tiết từ worker về UI; hiện UI chỉ phân biệt chờ bootstrap và tiền điều kiện Backend, không biết chính xác lỗi mạng/đĩa/AP của Pi.
- Đổi assignment: intent cũ ngừng enrollment/reconcile; KTV mới phải xác nhận lại. Không đổi identity đang hoạt động của job khác.
- Chặn tự đổi Farm/Zone/Node ngoài quy trình tái cấp phát được duyệt ở cuối tài liệu. Nếu mất kho credential, cần khôi phục kho trước khi tiếp tục. Không ghi đè manual key, không giả định ESP nhận key mới.
- Firmware/capability sai hoặc GPIO không hợp lệ: server từ chối, không bỏ validation; chỉnh catalog/firmware hoặc intent rồi retry. ACK ERROR được hiển thị.
- Refresh/đóng dialog: resume từ snapshot Backend; bản nháp chưa lưu có cảnh báo đóng. Không lưu secret vào localStorage/sessionStorage/query cache.

## Ranh giới còn lại
- **TESTED:** luồng HTTP mặt đất trong Testing với PostgreSQL 18 dùng một lần. Xem [phạm vi kiểm chứng](devices/HANDOVER_MF02_BACKEND_DELTA.md). **UNVERIFIED:** toàn bộ wizard qua trình duyệt với Backend và thiết bị thật.
- **UNVERIFIED:** Pi/ESP thật, mất nguồn thực tế, AP/STA, firmware capability và ACK qua mạng thật.
- **IMPLEMENTED trong Development và Testing** cho [phiên kiểm thử mặt đất](api/API.md#mf01-installation-ground-test) trước nghiệm thu. Pi cần được xác nhận riêng, chưa ghép UAV, có credential và registration đúng hồ sơ, chuyến, Farm và Zone. Kiểm tra heartbeat, manifest thật, ACK cụm của Pi, ACK APPLIED đúng cấu hình ESP. Chỉ thu trong phiên RUNNING có quyền online. Khi bị thu hồi, dừng thu và kiểm tra lại hồ sơ. Không dùng quyền setup cho thu vận hành.
- KTV đọc **GET chi tiết phiên** để xem `evaluation.sensors`. Khi chưa có dữ liệu, kiểm tra kết nối và thời điểm bắt đầu. Với MISSING_CHANNELS hoặc INVALID_DATA, kiểm tra driver, ánh xạ kênh và đấu nối theo serial. Khi CONFIGURATION_INVALIDATED, kiểm tra lại phạm vi và phiên bản trước khi thử lại. Chỉ VERIFIED khi tất cả cảm biến đạt sau khi đối soát. Thử lại mở phiên mới. **IMPLEMENTED Giai đoạn 7** tại tab Kiểm thử của công việc lắp đặt. KTV chọn bộ thu theo khu vực, bắt đầu, xem phiên đang mở hoặc kết quả gần nhất, hủy phiên đang mở hoặc thử lại sau khi xử lý lỗi. Web chỉ gọi API theo công việc. Chỉ Development và Testing cho phép kiểm thử này và cấp cấu hình theo hồ sơ lắp mới khi Farm chưa kích hoạt. Nếu API trả 404 sau xác thực, kiểm tra môi trường, phiên bản Backend và đường dẫn. Nếu bị từ chối quyền, kiểm tra KTV, hồ sơ, chuyến, serial, registration và credential của Pi.
- Kiểm thử bay và nghiệm thu UAV vẫn cần xác nhận liên kết UAV và bằng chứng riêng. Không suy từ kết quả mặt đất ra trạng thái bay.
- Physical wiring cũ và intent mới được đối chiếu qua GPIO khi nhập; không migrate/xóa báo cáo đấu nối lịch sử. Firmware dùng GPIO từ intent mới đã xác nhận. Kiểm tra tính nhất quán của báo cáo/acceptance trên PostgreSQL vẫn UNVERIFIED.

## Nâng cấp và kiểm chứng
Riêng wizard dùng file credential managed, opt-in false mặc định. Kiểm thử mặt đất dùng các migration phiên và outbox của những giai đoạn trước. Giai đoạn 6 không thêm migration. Cập nhật Backend/Frontend/Pi đồng bộ; không cần đổi schema Quick Setup hoặc nạp firmware mới nếu ESP đã hỗ trợ schema1, measurements v2 và signed runtime config. Không tự deploy/push.

Bằng chứng: xem logs local setup-wizard ở Backend/Frontend và setup-isolated ở Pi. Browser dùng API fixtures, không Backend thật. Graphify AST report tại D:/Learning/SEP/graphify-out là chỉ mục source; có cảnh báo parser/edges, không thay thế bằng chứng runtime.

## Dùng lại cặp Pi và ESP8266 tại Farm khác

Áp dụng migration ApproveGatewayRedeployment và cập nhật Backend, web, dịch vụ Pi và firmware ESP8266 hỗ trợ rebind. Giữ nguyên LittleFS, thư mục trạng thái Pi, khóa API và mạng cảm biến. Dùng đúng Pi có managed_setup_enabled, driver_catalog_enabled và provisioning_enabled, có kết nối HTTPS đến Backend. Đảm bảo đường Internet của Pi vẫn hoạt động tại địa điểm mới.

Sau khi đóng thu hồi, Admin duyệt riêng hai bộ thu trong hồ sơ. Khi công việc mới đã nhận đúng thiết bị, KTV xác nhận Pi, vị trí và đấu nối như bình thường. Với thiết bị được cấp lại, theo dõi trạng thái tái cấp phát thay cho dán Quick Setup. Nếu chờ lâu, kiểm tra đúng cặp serial, còn khóa managed, dung lượng flash, phiên bản firmware và kết nối. Không xóa dữ liệu hay đổi khóa để ép chạy. Khi mất khóa, cần xử lý bảo trì riêng trước khi tiếp tục.

## Chuyển riêng ESP8266 sang Pi khác

1. Hoàn tất thu hồi, kiểm định và đóng hồ sơ theo phạm vi hợp đồng. Admin chọn **Xác nhận sẵn sàng tái cấp phát** trên từng sê-ri cần dùng lại. Không cần thu hồi Pi nếu công việc chỉ thu thiết bị Zone. Không xóa LittleFS, thư mục bootstrap bảo mật, khóa Data Protection hoặc dữ liệu Pi.
2. Cập nhật đồng bộ Backend, web, firmware SmartFarm và dịch vụ Pi đích có hỗ trợ ghép không dây. Pi cũ không cần trực tuyến. Sau cấp kho và nhận thiết bị, KTV phụ trách xác nhận Pi đích, vị trí và đấu nối tại Zone mới. Pi đích chuẩn bị khóa ESP mới và gửi cấu hình qua HTTPS. Khóa API các Pi không đổi.
3. Đợi ESP khởi động xong, giữ FLASH khoảng 3 giây rồi thả. Tại **Lắp đặt → Thiết bị** dưới đúng sê-ri, chọn **Ghép ESP8266 với Pi mới**, chọn mã chip, đối chiếu đủ 7 nhóm đèn. Chỉ khi trùng mới bấm **Đèn nháy đúng**, đợi hết một lượt rồi nhấn thả FLASH khoảng 1 giây. Không dùng RST, dán JSON hoặc xóa bộ nhớ.
4. Kiểm tra đăng ký, khả năng phần cứng, phiên bản và ACK sau khởi động lại. KTV mở kiểm thử mặt đất riêng và kiểm tra dữ liệu mới đúng Farm, Zone và serial. Lịch sử cũ ở nguyên Farm cũ. Không tự phát lại mẫu tồn sang lần cấp mới.
5. Khi sai đèn, hủy phiên. Thiếu hồ sơ mã hóa, sai khóa, thay đổi phân công hoặc sai board thì dừng và đối soát với Admin. Khi mất phản hồi lưu, kiểm tra board và dấu truyền trên Pi trước khi xử lý tiếp. Không tự thử lại với board khác. Không có cơ chế khôi phục dữ liệu đã bị xóa.

TESTED bằng PostgreSQL tạm, mô phỏng trình duyệt và giao thức Pi với firmware biên dịch trên máy tính. UNVERIFIED với hai Pi thật, mất điện lúc ghi và đo thực địa.

## Ghép nối từ thẻ nhớ Pi mới

Dùng image có dịch vụ pi-gateway đã cập nhật, kết nối Internet, chứng chỉ máy chủ tin cậy và cấu hình tương ứng config/gateway.pairing.example.json trong nhánh pi. Chỉ cần thiết lập image một lần. Không dùng chung image chứa trạng thái đã ghép hoặc khóa của Pi khác. Để trống GATEWAY_API_KEY cho Pi mới. Cài nhóm phụ thuộc Python discovery và quy tắc udev cho ACT theo README nhánh pi. Bật auto_discovery_enabled trên image sạch, không kèm tệp vé. Pi chủ động liên lạc qua HTTPS nên không yêu cầu đổi Wi-Fi hoặc quét mạng LAN. Admin đăng ký thiết bị từ kho, mở Bộ thu dữ liệu → Ghép nối Raspberry Pi, chọn sê-ri kho rồi nhận diện bo bằng bốn nhóm nháy ACT. Chỉ dùng smartfarm-pairing.json dự phòng khi cần theo mục Ghép nối Raspberry Pi lần đầu trong MF01. Không tải tệp cho Pi đã có khóa. Giao thức này không cấp Wi-Fi, cài chứng chỉ hay thay đổi mạng tại Farm.

## Cài lại cùng Raspberry Pi đã có lịch sử khóa

Dùng image sạch có Auto Discovery và đèn ACT. Admin giữ nguyên bộ thu đã đăng ký trong kho và chọn **Ghép nối lại Raspberry Pi** trên bo được phát hiện. Xác nhận bốn nhóm nháy theo mục Ghép nối lại Raspberry Pi trong MF01. Không tải tệp mới hoặc cấp khóa thủ công trước khi ghép. Thao tác chỉ khôi phục kết nối Gateway với Backend. Kiểm tra riêng trạng thái ESP và hàng đợi nếu thẻ đã bị xóa.

## Ghép nối không dây qua Pi cho ESP8266 mới

**KTV được phân công** có thể chọn cách này thay cho bước sao chép JSON. Pi đã xác nhận tại Farm, có khóa, HTTPS và worker ghép nối đang chạy. Xác nhận vị trí rồi lưu đấu nối của đúng serial và Zone như trước. Thiết bị cũ đi theo luồng tái cấp phát hiện hành.

1. Cấp nguồn cho một board mới đã chuẩn bị LittleFS và firmware vật lý hỗ trợ SmartFarm-Link. Giữ điện thoại hoặc máy tính trên mạng đang truy cập SmartFarm.
2. Mở công việc → Lắp đặt → Thiết bị. Tại dòng serial ESP dưới bản đồ hoặc bước Kết nối trong trình thiết lập, chọn **Ghép nối ESP8266 không dây**. Chọn đúng Chip ID mà Pi phát hiện. Nếu không phân biệt được các board, hủy và chỉ cấp nguồn cho một board mới.
3. Nhìn đèn tích hợp trên **ESP8266**. Sau khoảng nghỉ dài, đếm đủ bảy nhóm nháy. Chỉ khi mọi nhóm trùng với số hiển thị mới bấm **Đèn nháy đúng**. Chờ hết một lượt nháy, nhấn và thả **FLASH** khoảng một giây. Không bấm RST. Nếu đèn không khớp, hủy và không nhấn FLASH.
4. Chờ xác nhận lưu và ESP tự khởi động lại. Kiểm tra đăng ký, capability thật và ACK firmware của đúng phiên bản. Mở Kiểm thử IoT mặt đất riêng để đối soát mẫu đo.

Mỗi Pi xử lý một phiên tối đa bốn phút. Nếu Pi chưa bật tính năng, kiểm tra dịch vụ và cấu hình theo README nhánh pi. Nếu không thấy board, kiểm tra kênh 6 và cửa sổ mười phút kể từ khi bật nguồn. Sau khi hủy, khởi động lại riêng board chưa lưu để mở lại cửa sổ. Nếu mất biên nhận, kiểm tra đăng ký và trạng thái thực trước khi làm gì thêm. Không gửi sang board khác, xóa file hoặc đổi khóa để thử lại. Với firmware mới, chỉ dùng Quick Setup dự phòng tại nơi tin cậy bằng cách giữ FLASH năm giây sau khi khởi động. Wi-Fi thủ công là mạng mở.

Đã kiểm thử ở mức ứng dụng, giao diện dùng API mô phỏng và trao đổi Python–C++ trên máy. Ghép qua sóng và xác nhận trên thiết bị thật còn UNVERIFIED.

## Kiểm tra danh sách sau ghép nối

Sau khi áp dụng migration `EspRegistrationPresence`, cập nhật Backend, Frontend và dịch vụ Pi. Nạp firmware mới để bổ sung Chip ID, giữ LittleFS và khóa đang dùng. Không cần thu hồi hoặc ghép lại. Vào Quản lý thiết bị → Bộ thu dữ liệu → Chi tiết của Pi → ESP8266 đã ghép bằng tài khoản quản trị. Danh sách làm mới mỗi 30 giây khi đang xem. Nếu chưa có báo cáo, kiểm tra phiên bản dịch vụ Pi, đồng hồ UTC và đăng ký ESP. Mở Cảm biến đã cấu hình để xem sơ đồ đã lưu. Kiểm tra thực tế bằng cách đối chiếu mỗi Pi với board của nó, theo dõi lần liên lạc khi board ngừng gửi và kiểm tra lịch sử khi có lượt thu hồi hợp lệ.
