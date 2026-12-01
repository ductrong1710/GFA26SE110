import { PageHeader } from '../../components/app/ui'

export default function SyncPage() {
  return <div className="app-ui">
    <PageHeader eyebrow="VẬN HÀNH" title="Đồng bộ dữ liệu" description="Trạng thái hàng đợi và lịch sử đồng bộ gateway." />
    <p role="status" className="management-note">Đồng bộ hiện chỉ được thực hiện qua thiết bị đã xác thực. Chức năng đồng bộ thủ công trên trang quản trị chưa khả dụng.</p>
  </div>
}
