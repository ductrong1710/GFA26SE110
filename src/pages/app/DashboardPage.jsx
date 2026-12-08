import { useAuth } from '../../context/AuthContext'
import { Link } from 'react-router-dom'
import { ROLES } from '../../config/roles'
import AccessDeniedPage from './AccessDeniedPage'
import FarmOwnerDashboard from './FarmOwnerDashboard'
import AdminDashboard from './AdminDashboard'
import { PageHeader } from '../../components/app/ui'

export default function DashboardPage() {
  const { activeRole } = useAuth()
  if (activeRole === ROLES.ADMINISTRATOR) return <AdminDashboard />
  if (activeRole === ROLES.AGRICULTURAL_ENGINEER) return <PageHeader title="Không gian làm việc của kỹ sư nông nghiệp" description="Xem yêu cầu tư vấn mới và theo dõi khách hàng được phân công."
    actions={<Link className="app-ui-button" to="/app/consultations">Mở danh sách tư vấn</Link>} />
  if (activeRole === ROLES.TECHNICIAN) return <PageHeader title="Không gian làm việc của kỹ thuật viên" description="Xem lịch lắp đặt được phân công và lịch sử công việc."
    actions={<Link className="app-ui-button" to="/app/installation-jobs">Mở công việc của tôi</Link>} />
  return activeRole === ROLES.FARM_OWNER
    ? <FarmOwnerDashboard />
    : <AccessDeniedPage />
}
