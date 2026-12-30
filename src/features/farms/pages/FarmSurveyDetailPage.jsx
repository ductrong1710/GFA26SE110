import { useSearchParams, useParams, useOutletContext } from 'react-router-dom'
import { positiveRouteNumber } from '../../../shared/utils/routeParams'
import { farmListCrumb, farmCrumb } from '../utils/farmNavigation'
import { PageHeader } from '../../../shared/ui'
import SurveyPanel from '../../consultations/components/SurveyPanel'
import ProposalPanel from '../../consultations/components/ProposalPanel'
import '../../../shared/styles/admin-workspace.css'

export default function FarmSurveyDetailPage() {
  const { farmId, consultationId } = useParams()
  const [params] = useSearchParams()
  const { farmWorkspace } = useOutletContext()
  if (!positiveRouteNumber(farmId) || !positiveRouteNumber(consultationId)) return <>
    <PageHeader title="Hồ sơ khảo sát" breadcrumbs={[farmListCrumb(params)]} />
    <p role="alert">Mã nông trại hoặc yêu cầu khảo sát không hợp lệ.</p>
  </>
  const farm = farmWorkspace.farms.find(item => item.id === Number(farmId))
  return <div key={consultationId} className="app-ui farm-survey-detail-page">
    <PageHeader breadcrumbs={[farmListCrumb(params), farmCrumb(farmId, farm?.name, params)]} title={`Khảo sát và hướng dẫn thiết bị · Yêu cầu #${consultationId}`}
      description={`${farm?.name ?? 'Nông trại'} · xem các phiên bản khảo sát của AE và phương án thiết bị do Admin lập, duyệt.`} />
    <SurveyPanel consultationId={Number(consultationId)} editable={false}
      farmZones={farmWorkspace.zones?.filter(zone => zone.farmId === Number(farmId))} />
    <ProposalPanel consultationId={Number(consultationId)} detailsInDialog />
  </div>
}
