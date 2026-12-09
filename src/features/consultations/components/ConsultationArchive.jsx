import { useState } from 'react'
import Icon from '../../../shared/components/Icon'
import SiteVisitPanel from './SiteVisitPanel'
import ProposalPanel from './ProposalPanel'
import ConsultationBinding from './ConsultationBinding'
import { adjustmentLabels } from '../constants/consultationStatus.js'
import { AssignmentTiming } from './ConsultationAssignment.jsx'
import { ConsultationHistory } from './ConsultationHistory.jsx'

export function ConsultationArchive({ row, visit, showVisit, showProposal, admin }) {
  const [open, setOpen] = useState(false)
  const content = <div className="consultation-dashboard__archive-body" role="region" aria-label="Bản ghi xử lý">
      {admin && row.assignment && row.status !== 'PENDING_ACCEPTANCE' && <AssignmentTiming assignment={row.assignment} />}
      {admin && row.rentalAdjustment && <p>Đang điều chỉnh phương án thuê · {adjustmentLabels[row.rentalAdjustment.status]}</p>}
      <ConsultationHistory row={row} admin={admin} />
      {showVisit && visit?.current && <SiteVisitPanel consultationId={row.id} visit={visit} readOnly />}
      {showProposal && <ProposalPanel consultationId={row.id} />}
      {admin && row.farmId && <ConsultationBinding consultation={row} />}
    </div>
  if (admin) return <section className="consultation-archive consultation-dashboard__archive" aria-label="Lịch sử xử lý">
    <h2 className="consultation-history-heading"><Icon name="history" size={17} /> Lịch sử xử lý <span>{row.history.length}</span></h2>
    {content}
  </section>
  return <details className="consultation-archive consultation-dashboard__archive" onToggle={event => setOpen(event.currentTarget.open)}>
    <summary><span className="consultation-dashboard__archive-label"><Icon name="history" size={17} /><span>Lịch sử xử lý</span><span className="consultation-dashboard__history-count" aria-label={row.history.length + ' bản ghi'}>{row.history.length}</span></span><Icon name="down" size={17} /></summary>
    {open && content}
  </details>
}
