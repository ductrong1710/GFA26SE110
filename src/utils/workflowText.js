import { displayStatus } from './vietnamese.js'

// Translate known system templates only; names, device codes and user notes stay intact.
const subjects = {
  'Mission created.': 'Đã tạo nhiệm vụ.', 'Mission plan updated.': 'Đã cập nhật kế hoạch nhiệm vụ.', 'Mission scheduled.': 'Đã xếp lịch nhiệm vụ.',
  'Crop support updated': 'Hỗ trợ cây trồng đã cập nhật', 'Crop support assigned': 'Đã phân công hỗ trợ cây trồng', 'Crop condition reported': 'Báo cáo tình trạng cây trồng',
  'Device data issue reported': 'Báo cáo sự cố dữ liệu thiết bị', 'Device incident reported': 'Báo cáo sự cố thiết bị',
  'Installation devices updated': 'Thiết bị lắp đặt đã cập nhật', 'Installation assignment': 'Phân công lắp đặt',
  'Installation assignment changed': 'Phân công lắp đặt đã thay đổi', 'Installation appointment updated': 'Lịch lắp đặt đã cập nhật',
  'Installation dossier review required': 'Hồ sơ lắp đặt chờ duyệt', 'Installation dossier approved': 'Hồ sơ lắp đặt đã duyệt', 'Installation dossier correction required': 'Hồ sơ lắp đặt cần bổ sung',
  'Installation handover confirmation required': 'Cần xác nhận bàn giao lắp đặt', 'Installation report submitted': 'Đã gửi báo cáo lắp đặt',
  'Installation handover confirmed': 'Đã xác nhận bàn giao lắp đặt', 'Installation approved': 'Lắp đặt đã được duyệt', 'Installation rework required': 'Lắp đặt cần làm lại',
  'Installation review decision': 'Kết quả xét duyệt lắp đặt', 'Installation request approved': 'Yêu cầu lắp đặt đã duyệt', 'Installation correction required': 'Yêu cầu lắp đặt cần chỉnh sửa',
  'Return visit requested': 'Yêu cầu quay lại', 'Return visit reviewed': 'Yêu cầu quay lại đã xét duyệt', 'Installation visit update': 'Cập nhật lịch lắp đặt',
  'Maintenance awaiting assignment': 'Bảo trì chờ phân công', 'Maintenance due': 'Đến hạn bảo trì',
  'Service assignment awaiting response': 'Phân công dịch vụ chờ phản hồi', 'Service assignment changed': 'Phân công dịch vụ đã thay đổi',
  'Device service scheduled': 'Đã xếp lịch dịch vụ thiết bị', 'Device service awaiting assignment': 'Dịch vụ thiết bị chờ phân công',
  'Service job update': 'Cập nhật công việc dịch vụ', 'Service plan awaiting review': 'Phương án dịch vụ chờ duyệt', 'Owner quote decision': 'Quyết định chi phí của chủ nông trại',
  'Service invitation accepted': 'Kỹ thuật viên đã nhận việc', 'Service invitation declined': 'Kỹ thuật viên đã từ chối việc', 'Service device replaced': 'Đã thay thiết bị dịch vụ',
  'Service report submitted': 'Đã gửi báo cáo dịch vụ', 'Service operation confirmed': 'Chủ nông trại đã xác nhận nghiệm thu',
  'Service job closed': 'Công việc dịch vụ đã đóng', 'Service rework required': 'Công việc dịch vụ cần làm lại', 'Service review decision': 'Kết quả xét duyệt dịch vụ',
  'Owner requested service rework': 'Chủ nông trại yêu cầu làm lại', 'Materials requested': 'Yêu cầu cấp vật tư', 'Materials updated': 'Vật tư đã cập nhật',
}
const jobName = kind => kind.toLowerCase() === 'installation' ? 'lắp đặt' : 'dịch vụ'
const templates = [
  [/^Mission changed to ([A-Z_]+)\.$/, (_, status) => `Trạng thái nhiệm vụ đã chuyển sang: ${displayStatus(status)}.`],
  [/^Scheduled maintenance is due for device (.+)\. Job #(\d+): ([\s\S]*)$/, (_, code, id, policy) => `Thiết bị ${code} đã đến hạn bảo trì. Công việc #${id}: ${policy}`],
  [/^Awaiting administrator assignment; maintenance schedule #(\d+): ([\s\S]*)$/, (_, id, policy) => `Chờ quản trị viên phân công; lịch bảo trì #${id}: ${policy}`],
  [/^Consultation #(\d+), dossier #(\d+): review farm information and deposit bill before assigning a technician\.$/, (_, consultation, dossier) => `Tư vấn #${consultation}, hồ sơ #${dossier}: kiểm tra thông tin nông trại và chứng từ đặt cọc trước khi phân công kỹ thuật viên.`],
  [/^Consultation #(\d+), dossier #(\d+): ([\s\S]*)$/, (_, consultation, dossier, note) => `Tư vấn #${consultation}, hồ sơ #${dossier}: ${note}`],
  [/^Installation request #(\d+) was (approved for scheduling|returned for correction)\. Open installation requests to view the decision\.$/, (_, id, action) => `Yêu cầu lắp đặt #${id} ${action === 'approved for scheduling' ? 'đã được duyệt để xếp lịch' : 'đã bị trả lại để chỉnh sửa'}. Mở yêu cầu để xem quyết định.`],
  [/^Review and accept or decline service job #(\d+)\.$/, (_, id) => `Xem và nhận hoặc từ chối công việc dịch vụ #${id}.`],
  [/^(Service|Installation) job #(\d+) is no longer assigned to you\.$/, (_, kind, id) => `Công việc ${jobName(kind)} #${id} không còn được giao cho bạn.`],
  [/^Installation job #(\d+) is assigned to you\. Open your jobs to review the appointment\.$/, (_, id) => `Bạn được giao công việc lắp đặt #${id}. Mở công việc để xem lịch hẹn.`],
  [/^Installation job #(\d+) has an updated appointment\. Open installation jobs to review it\.$/, (_, id) => `Lịch công việc lắp đặt #${id} đã thay đổi. Mở công việc để xem lịch mới.`],
  [/^Service job #(\d+) awaits administrator assignment\.$/, (_, id) => `Công việc dịch vụ #${id} đang chờ quản trị viên phân công.`],
  [/^Service job #(\d+) is scheduled for (.+)\.$/, (_, id, date) => `Công việc dịch vụ #${id} được xếp lịch vào ${date} (UTC).`],
  [/^Review (?:the latest report|the decision) for (installation|service) job #(\d+)\.$/, (_, kind, id) => `Mở công việc ${jobName(kind)} #${id} để xem báo cáo hoặc kết quả xét duyệt.`],
  [/^(Installation|Service) job #(\d+) is ready for final review\.$/, (_, kind, id) => `Công việc ${jobName(kind)} #${id} đã sẵn sàng để phê duyệt cuối cùng.`],
  [/^(Installation|Service) job #(\d+) (?:has a report awaiting handover confirmation and review|awaits operation confirmation and review)\.$/, (_, kind, id) => `Công việc ${jobName(kind)} #${id} đang chờ chủ nông trại xác nhận và quản trị viên xét duyệt.`],
  [/^Review allocated devices for installation job #(\d+) before submitting the report\.$/, (_, id) => `Kiểm tra thiết bị được cấp cho công việc lắp đặt #${id} trước khi gửi báo cáo.`],
  [/^Service work recorded for job #(\d+)\.$/, (_, id) => `Đã ghi nhận thực hiện công việc dịch vụ #${id}.`],
  [/^Executed plan #(\d+), version (\d+)\.$/, (_, id, version) => `Đã thực hiện phương án #${id}, phiên bản ${version}.`],
  [/^Device incident #(\d+) for device (.+), farm #(\d+)\.$/, (_, id, code, farm) => `Sự cố #${id} của thiết bị ${code}, nông trại #${farm}.`],
  [/^Incident #(\d+) for farm #(\d+); device identification required\.$/, (_, id, farm) => `Sự cố #${id} tại nông trại #${farm}; cần xác định thiết bị.`],
  [/^(Plan|Request) #(\d+): ([A-Z_]+)$/, (_, kind, id, status) => `${kind === 'Plan' ? 'Phương án' : 'Yêu cầu'} #${id}: ${displayStatus(status)}`],
  [/^Job #(\d+)(: ([\s\S]*))?$/, (_, id, suffix, note) => `Công việc #${id}${suffix ? `: ${note}` : ''}`],
  [/^(service-jobs|installation-jobs) #(\d+): ([\s\S]*)$/, (_, resource, id, note) => `Công việc ${resource === 'service-jobs' ? 'dịch vụ' : 'lắp đặt'} #${id}: ${/^[A-Z_]+$/.test(note) ? displayStatus(note) : note}`],
  [/^Report #(\d+), job #(\d+): ([\s\S]*)$/, (_, report, job, note) => `Báo cáo #${report}, công việc #${job}: ${note}`],
  [/^Service job #(\d+): (.+) replaced by (.+)\.$/, (_, id, oldCode, newCode) => `Công việc dịch vụ #${id}: đã thay ${oldCode} bằng ${newCode}.`],
  [/^Device (.+) replaced by (.+) for service job #(\d+); review the subsequent service report\.$/, (_, oldCode, newCode, id) => `Đã thay thiết bị ${oldCode} bằng ${newCode} trong công việc #${id}; xem báo cáo dịch vụ tiếp theo.`],
  [/^Crop condition report #(\d+) for farm #(\d+) requires review\.$/, (_, id, farm) => `Báo cáo tình trạng cây trồng #${id} tại nông trại #${farm} cần được xem xét.`],
  [/^Crop report #(\d+) was assigned to you by user #(\d+)\.$/, (_, id, actor) => `Người dùng #${actor} đã giao báo cáo cây trồng #${id} cho bạn.`],
  [/^Crop report #(\d+): (.+)\. Open the report to review the update\.$/, (_, id, action) => `Báo cáo cây trồng #${id}: ${displayStatus(action)}. Mở báo cáo để xem cập nhật.`],
]
export function workflowText(value) {
  if (typeof value !== 'string') return value
  if (Object.hasOwn(subjects, value)) return subjects[value]
  for (const [pattern, translate] of templates) if (pattern.test(value)) return value.replace(pattern, translate)
  return value
}
