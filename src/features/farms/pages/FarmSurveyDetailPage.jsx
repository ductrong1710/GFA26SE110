import { Link, useParams, useOutletContext } from 'react-router-dom'
import { PageHeader } from '../../../shared/ui'
import SurveyPanel from '../../consultations/components/SurveyPanel'
import ProposalPanel from '../../consultations/components/ProposalPanel'
import '../../../shared/styles/admin-workspace.css'

export default function FarmSurveyDetailPage() {
  const { farmId, consultationId } = useParams()
  const { farmWorkspace } = useOutletContext()
  const farm = farmWorkspace.farms.find(item => item.id === Number(farmId))
  return <div key={consultationId} className="app-ui farm-survey-detail-page">
    <PageHeader eyebrow="HỒ SƠ NÔNG TRẠI" title={`Khảo sát và hướng dẫn thiết bị · Yêu cầu #${consultationId}`}
      description={`${farm?.name ?? 'Nông trại'} · xem các phiên bản khảo sát của AE và phương án thiết bị do Admin lập, duyệt.`}
      actions={<Link className="app-ui-button" to={`/app/farms?farmId=${farmId}`}>← Quay lại nông trại</Link>} />
    <SurveyPanel consultationId={Number(consultationId)} editable={false} />
    <ProposalPanel consultationId={Number(consultationId)} detailsInDialog />
  </div>
}
