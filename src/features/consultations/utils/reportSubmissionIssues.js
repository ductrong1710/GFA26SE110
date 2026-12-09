import { farmSubmissionFields, zoneSubmissionFields } from './surveySubmission.js'
import { polygonHa, zonesHa } from './surveyArea.js'
import { defaultFarmRoles, emptyFarmDevices } from './farmDeviceProposal.js'
import { cropFlexLabels, cropFlexQuote, paidCropFlex, sumRentalMoney } from '../../crop-management/utils/reportCropFlex.js'

export function reportSubmissionIssues({ canSubmit, submitBlockedReason, pendingInput, editingWorkspace,
  legacyFarmItems, form, showFarmDevices, farmDefaultsReady, catalogById, catalogLoaded, surveyChannel, expansion }) {
  const issues = []
  const add = (scope, message, target, field, zoneKey) => issues.push({ scope, message, target, field, zoneKey })
  if (!canSubmit) add('Tiến độ khảo sát', submitBlockedReason ?? 'Hồ sơ chưa ở trạng thái cho phép gửi báo cáo.')
  if (pendingInput) add('Thao tác đang xử lý', 'Chờ xử lý xong ảnh hoặc tọa độ rồi thử lại.')
  if (editingWorkspace) add('Bản nháp đang chỉnh sửa', 'Hoàn tất hoặc hủy thao tác trên khu vực hay ranh giới trước khi gửi.', 1)
  if (legacyFarmItems.length)
    add('Thiết bị cấp trang trại', 'Chuyển UAV và UAV Gateway ra khỏi các khu vực trước khi gửi.', 1, 'farmDevices')
  const farm = form.farmDevices ?? emptyFarmDevices
  if (showFarmDevices && (!farmDefaultsReady || farm.devices.length !== 2 ||
    defaultFarmRoles.some(role => !farm.devices.some(item => item.deploymentRole === role && item.quantity === 1))))
    add('Thiết bị cấp trang trại', 'Mỗi trang trại cần một UAV và một UAV Gateway khả dụng trước khi gửi.', 1, 'farmDevices')
  for (const item of farm.devices) {
    const product = catalogById.get(item.publicContentId)
    const scope = item.sku ?? product?.sku ?? 'Thiết bị cấp trang trại'
    if (catalogLoaded && (!product || item.quantity > product.availableQuantity))
      add(scope, 'Kiểm tra SKU và số lượng còn khả dụng trong danh mục cho thuê.', 1, 'farmDevices')
  }
  for (const [field, message] of Object.entries(farmSubmissionFields(form, surveyChannel === 'ON_SITE')))
    if (!expansion || field === 'requestedInstallationAt') add('Thông tin trang trại', message, 0, field)
  if (!form.boundary) add('Bản đồ và ranh giới', 'Chưa xác định ranh giới trang trại trên bản đồ.', 1)
  else if (zonesHa(form.zones) - polygonHa(form.boundary) > .0001)
    add('Bản đồ và ranh giới', 'Tổng diện tích các khu vực vượt diện tích trang trại đo từ bản đồ.', 1)
  if (!form.zones.length) add('Khu vực', 'Hãy thêm ít nhất một khu vực canh tác.', 1)
  if (expansion && form.zones.length && (form.zones.length !== 1 || !form.zones[0].boundary))
    add('Khu vực', 'Xác định ranh giới cho đúng một khu vực mới.', 1)
  const quotes = form.zones.map(zone => {
    const scope = zone.name?.trim() || 'Khu vực chưa có tên'
    const zoneIssue = (message, field) => add(scope, message, 1, field, zone.key)
    for (const [field, message] of Object.entries(zoneSubmissionFields(zone, surveyChannel === 'ON_SITE')))
      if (!expansion || field !== 'rentalMonths') zoneIssue(message, field)
    const quote = cropFlexQuote(zone)
    if (!quote) {
      if (paidCropFlex(zone.cropFlex)) zoneIssue(`Gói ${cropFlexLabels[zone.cropFlex.packageCode]} chưa đủ điều kiện tính phí.`, 'cropFlex')
      else zoneIssue('Kiểm tra thiết bị, thời hạn, gói CropFlex và giới hạn số tiền của báo cáo.', 'devices')
    }
    return quote
  })
  if (quotes.every(Boolean) && sumRentalMoney(quotes.map(quote => quote.zoneTotalVnd)) === null)
    add('Thiết bị và CropFlex', 'Tổng chi phí báo cáo vượt giới hạn hệ thống.')
  return issues
}
