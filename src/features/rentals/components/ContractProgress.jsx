export function ContractProgress({ row }) {
  const signed = Boolean(row.document?.acceptedAt)
  const cancelled = row.status === 'CANCELLED_AWAITING_RETRIEVAL'
  const installationComplete = Boolean(row.acceptanceId || ['WAITING_ACCEPTANCE', 'ACCEPTANCE_DISPUTED'].includes(row.status))
  const steps = [
    ['Đặt cọc', Boolean(row.requestId || row.document)], ['Bổ sung thông tin', Boolean(row.document || ['WAITING_TENANT_REVIEW', 'WAITING_DOCUMENT'].includes(row.status))],
    ['Quản trị viên kiểm tra', Boolean(row.document || row.status === 'WAITING_DOCUMENT')], ['Ký hợp đồng', signed],
    ['Lắp đặt', installationComplete], ['Nghiệm thu', Boolean(row.acceptanceId)],
    [row.acceptanceId && row.balanceVnd === 0 ? 'Không cần thanh toán thêm' : 'Thanh toán đợt 2',
      Boolean(row.balanceVerifiedAt || row.acceptanceId && row.balanceVnd === 0)],
    ['Kích hoạt hợp đồng', Boolean(row.activatedAt)],
  ]
  const current = steps.findIndex(([, complete]) => !complete)
  return <>
    <ol aria-label="Tiến trình hợp đồng" className="rental-stepper rental-stepper--lifecycle">
      {steps.map(([label, complete], index) => <li key={index} data-complete={complete}
        aria-current={!cancelled && index === current ? 'step' : undefined}>
        <span aria-hidden="true">{complete ? '✓' : index + 1}</span>{label}
      </li>)}
    </ol>
    {cancelled && <p role="status">Quy trình thuê đã dừng.</p>}
  </>
}
