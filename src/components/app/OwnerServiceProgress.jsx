import { displayStatus } from '../../utils/vietnamese.js'
import { displayTime } from '../../utils/display'
const progress = {
  UNASSIGNED: "Chờ quản trị viên phân công kỹ thuật viên.",
  ASSIGNED: "Chờ kỹ thuật viên nhận việc.",
  ACCEPTED: "Kỹ thuật viên đã nhận; chờ bắt đầu công việc.",
  IN_PROGRESS: "Kỹ thuật viên đang kiểm tra hoặc thực hiện công việc đã duyệt.",
  REWORK: "Cần làm thêm hoặc chỉnh sửa báo cáo.",
  REPORT_SUBMITTED: "Đã gửi báo cáo. Xem kết quả trước khi xác nhận nghiệm thu.",
  OWNER_CONFIRMED: "Chủ nông trại đã xác nhận. Chờ quản trị viên phê duyệt cuối.",
  CLOSED: "Dịch vụ đã hoàn tất và được quản trị viên đóng.",
}
export default function OwnerServiceProgress({ job, onRefresh, loading }) {
  return <section aria-label="Tiến độ dịch vụ của chủ nông trại"><h3>Tiến độ dịch vụ</h3>
    <p>{progress[job.status] ?? job.status}</p>
    <p>{job.technicianId ? `Kỹ thuật viên #${job.technicianId}` : "Chưa phân công kỹ thuật viên"}</p>
    <p>Ngày giờ đến: {job.scheduledAt ? displayTime(job.scheduledAt) : "Chưa xếp lịch"} · Hoàn tất: {displayTime(job.scheduledEndAt)}</p>
    <p>Ngày giờ đi: {displayTime(job.departureAt)} · Về: {displayTime(job.returnAt)}</p>
    {job.latestPlan && <p>Phiên bản phương án {job.latestPlan.version}: {displayStatus(job.latestPlan.status)}. {job.latestPlan.status === 'AWAITING_OWNER' ? "Bạn cần duyệt chi phí trước khi thực hiện công việc." : ''}</p>}
    <p>Duyệt chi phí và nghiệm thu công việc là hai bước riêng biệt.</p>
    <button disabled={loading} onClick={onRefresh}>Cập nhật tiến độ dịch vụ</button>
  </section>
}
