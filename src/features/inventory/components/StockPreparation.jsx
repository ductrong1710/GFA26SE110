import { PreparationChecklist } from '../../installations/components/JobChecklist'
import AllocationPanel from './AllocationPanel'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard, StatusBadge } from '../../../shared/ui'
import '../styles/installation-quantity-request.css'
import '../styles/installation-stock-pickup.css'
import { status } from '../utils/stockPreparation.js'
import { StockReportDetails } from './StockReportDetails.jsx'
import { QuantityRequest } from './QuantityRequest.jsx'
import { StockPreparationForm } from './StockPickupForm.jsx'

export { stockReportLabels } from '../utils/stockPreparation.js'
export { StockReportHistory, StockReportDetails } from './StockReportDetails.jsx'

export default function StockPreparation({ job, onChanged, paidJob }) {
  const path = '/api/installation-jobs/' + job.id + '/stock-preparation'
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000)
  const view = query.data
  const requiresQuantities = view?.requiresQuantityApproval ??
    (view?.requirements.some(line => line.equipmentScope === 'FARM') && !view.supplement)
  const reportStatus = view?.report?.status
  const receiving = Boolean(view && (!requiresQuantities ||
    (reportStatus && !['QuantityPending', 'QuantityReturned'].includes(reportStatus))))
  function saved(fresh) { query.replaceData(fresh); onChanged(fresh) }
  const canRequestQuantities = view?.canRequestQuantities === true && !query.error
  if (view?.automaticAllocation) return <>
    <PreparationChecklist view={view} />
    <SectionCard className="allocation-section" title="Yêu cầu cấp phát thiết bị"
      actions={<StatusBadge status={reportStatus ?? 'Draft'} label={status(reportStatus)} />}>
      <ApiState vietnamese {...query} />
      <AllocationPanel key={job.id + ':' + view.jobRevision} view={view} path={path} onSaved={saved} offline={Boolean(query.error)} />
    </SectionCard>
  </>
  if (paidJob && !receiving) return <SectionCard title="Yêu cầu cấp phát thiết bị">
    <ApiState vietnamese {...query} />
    {!view && query.error && <p>Chưa xác định tồn kho.</p>}
    {view && <QuantityRequest key={view.jobId + ':' + (view.report?.id ?? 'new')} view={view} path={path}
      editable={canRequestQuantities} onSaved={saved} onRefresh={query.replaceData}
      stockVerified={!query.error} />}
  </SectionCard>
  return <SectionCard title={paidJob ? 'Nhận thiết bị' : 'Chuẩn bị thiết bị'} actions={view?.report &&
    <StatusBadge status={view.report.status} label={status(view.report.status)} />}>
    <ApiState vietnamese {...query} />
    {view && (view.jobStatus === 'ACCEPTED' && view.report?.status !== 'QuantityPending'
      ? requiresQuantities && (!view.report || view.report.status === 'QuantityReturned')
        ? <QuantityRequest view={view} path={path} editable={canRequestQuantities} onSaved={saved} onRefresh={query.replaceData}
            stockVerified={!query.error} />
        : <StockPreparationForm key={view.jobId} view={view} path={path} onSaved={saved} fixedSpares={requiresQuantities} />
      : <StockReportDetails view={view} />)}
  </SectionCard>
}
