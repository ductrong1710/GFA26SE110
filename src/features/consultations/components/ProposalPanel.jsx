import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DataTable, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime as displayTime, parseVietnamDateTime, formatVnd } from '../../../shared/utils/display'

const emptyLine = () => ({ surveyZoneId: '', publicContentId: '', deviceType: '', quantity: 1, installationLocation: '' })

const proposalStatusLabels = {
  CANCELLED: 'Đã hủy phương án', SUPERSEDED: 'Đã được thay thế',
  WAITING_CUSTOMER_RESPONSE: 'Chờ phản hồi khách hàng',
  WAITING_DEPOSIT: 'Chờ xử lý đặt cọc',
  DRAFT: 'Bản nháp', PLAN_CONFIRMED: 'Đã xác nhận phương án', DEPOSIT_CONFIRMED: 'Đã xác nhận đặt cọc',
  SUBMITTED: 'Đã gửi hồ sơ', WAITING_ADMIN: 'Chờ quản trị viên duyệt', RETURNED: 'Đã trả để chỉnh sửa',
}

export default function ProposalPanel({ consultationId, editable = false, canConfirmDeposit = editable, onSubmitted, focusLatest = false, linked = true, customerName = '', customerEmail = '', detailsInDialog = false }) {
  const [page, setPage] = useState(1)
  const [revising, setRevising] = useState(false)
  const [draft, setDraft] = useState(null)
  const [selectedId, setSelectedId] = useState(null)
  const [pending, setPending] = useState(false)
  const [note, setNote] = useState('')
  const [name, setName] = useState(customerName)
  const [email, setEmail] = useState(customerEmail)
  const [bills, setBills] = useState([])
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = `/api/consultations/${consultationId}/proposals`
  const query = useApiQuery(`proposals:${consultationId}:${page}`, signal => api.request(path, { query: { page }, signal }), true, focusLatest ? 15000 : 0)
  const latestPage = useApiQuery(`proposals:${consultationId}:latest`, signal => api.request(path, { query: { page: 1 }, signal }), page !== 1, focusLatest ? 15000 : 0)
  const latest = (page === 1 ? query : latestPage).data?.items[0]
  const reportRental = ['WAITING_DEPOSIT', 'WAITING_CUSTOMER_RESPONSE', 'CANCELLED', 'SUPERSEDED'].includes(latest?.status)
  const visibleId = selectedId ?? (focusLatest && (!draft || reportRental) ? latest?.id : null)
  const detail = useApiQuery(`proposal:${consultationId}:${visibleId}`, signal => api.request(`${path}/${visibleId}`, { signal }), Boolean(visibleId), focusLatest ? 15000 : 0)
  const selected = detail.data
  const latestSurvey = useApiQuery(`proposal-latest-survey:${consultationId}`, signal =>
    api.request(`/api/consultations/${consultationId}/surveys`, { query: { page: 1, pageSize: 1 }, signal }),
    focusLatest && Boolean(selected) && !selected.sourceReportId && (editable || canConfirmDeposit), 15000)
  const surveys = useApiQuery(`proposal-surveys:${consultationId}:${!!draft}`, signal => api.request(`/api/consultations/${consultationId}/surveys`, { signal }), !!draft)
  const catalog = useApiQuery(`proposal-products:${!!draft}`, async signal =>
    (await api.request('/api/public-devices', { signal })).filter(product => product.supplyStatus !== 'STOPPED'), !!draft)
  const products = catalog.data?.filter(entry => entry.estimatedMonthlyRentVnd != null) ?? []
  const survey = useApiQuery(`proposal-survey:${consultationId}:${draft?.surveyId}`, signal => api.request(`/api/consultations/${consultationId}/surveys/${draft.surveyId}`, { signal }), !!draft?.surveyId)
  function open(id) {
    setError(''); setNotice(''); setNote(''); setBills([])
    setSelectedId(id); setDraft(null)
  }
  async function save(event) {
    event.preventDefault(); if (pending) return
    setPending(true); setError(''); setNotice('')
    try {
      const saved = await api.request(path, { method: 'POST', body: { ...draft, surveyId: Number(draft.surveyId), rentalMonths: Number(draft.rentalMonths),
        requestedInstallationAt: parseVietnamDateTime(draft.requestedInstallationAt).toISOString(), notes: draft.notes || null,
        lines: draft.lines.map(line => ({ ...line, publicContentId: Number(line.publicContentId), surveyZoneId: Number(line.surveyZoneId), quantity: Number(line.quantity) })) } })
      setSelectedId(saved.id); setDraft(null); setPage(1); query.reload(); detail.reload(); setNotice(`Đã lưu phương án số ${saved.revision}.`)
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function transition(action) {
    if (pending || !(action === confirmation || (action === 'submit-installation' && canSubmit))) return
    setPending(true); setError(''); setNotice('')
    try {
      if (action === 'submit-installation') {
        const dossier = await api.request('/api/installation-dossiers/' + selected.id + '/submit', {
          method: 'POST', toastMessage: 'Đã gửi yêu cầu lắp đặt.', body: { expectedRevision: selected.revision, note, bills, ...(!linked && { customer: { fullName: name.trim(), email: email.trim() } }) },
        })
        setBills([])
        setNotice(`Đã gửi hồ sơ #${dossier.proposalId} để quản trị viên duyệt.`)
        onSubmitted?.()
      } else {
        await api.request(`${path}/${selected.id}/${action}`, { method: 'POST', body: { note } })
        setNotice(action === 'confirm-plan' ? 'Đã ghi nhận khách hàng xác nhận phương án.' : 'Đã ghi nhận xác nhận tiền đặt cọc bên ngoài hệ thống.')
      }
      setNote(''); query.reload(); latestPage.reload(); detail.reload()
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const field = name => ({ value: draft[name], onChange: event => setDraft({ ...draft, [name]: event.target.value }) })
  const lineField = (index, name) => ({ value: draft.lines[index][name], onChange: event => setDraft({ ...draft,
    lines: draft.lines.map((line, i) => i === index ? { ...line, [name]: event.target.value } : line) }) })
  const canActOnSelected = Boolean(!reportRental && selected && !detail.error && !(page === 1 ? query.error : latestPage.error) && latest && latest.id === selected.id &&
    latest.revision === selected.revision && latest.status === selected.status &&
    (!focusLatest || (!latestSurvey.error && latestSurvey.data?.items[0]?.id === selected.surveyId)))
  const canSubmit = canActOnSelected && editable && selected.status === 'DEPOSIT_CONFIRMED'
  const confirmation = canActOnSelected && selected.status === 'DRAFT' && editable ? 'confirm-plan' :
    canActOnSelected && selected.status === 'PLAN_CONFIRMED' && canConfirmDeposit ? 'confirm-deposit' : null
  const selectedDetail = selected && <section className="consultation-proposal__detail" aria-label="Chi tiết phương án">
    {!detailsInDialog && <h3>Phiên bản phương án {selected.revision}</h3>}<StatusBadge status={selected.status} label={proposalStatusLabels[selected.status] ?? 'Không xác định'} />
    <dl className="consultation-visit__facts">
      <div><dt>Khảo sát</dt><dd>#{selected.surveyId}</dd></div>
      {selected.sourceReportId ? <div><dt>Báo cáo đã phê duyệt</dt><dd>#{selected.sourceReportId} · Phiên bản {selected.sourceReportRevision}</dd></div> :
        <div><dt>Thời hạn thuê</dt><dd>{selected.rentalMonths} tháng</dd></div>}
      <div><dt>Lịch lắp đặt mong muốn</dt><dd>{selected.requestedInstallationAt ? displayTime(selected.requestedInstallationAt) : 'Chưa ghi nhận'}</dd></div>
    </dl>
    {selected.notes && <p><strong>Ghi chú phương án</strong> · {selected.notes}</p>}
    {selected.sourceReportId ? <ApprovedRentalDetails key={selected.id} proposal={selected} interactive={detailsInDialog} /> : <>
    <DataTable vietnamese caption="Thiết bị đề xuất" rows={selected.lines} columns={[
      { key: 'deviceType', header: 'Thiết bị', render: (value, line) => <span><strong>{value}</strong>
        {line.productName && <small>{line.productName}{line.priceRevision != null && <> · Phiên bản giá {line.priceRevision}</>}</small>}</span> },
      { key: 'surveyZoneId', header: 'Khu vực khảo sát', render: value => '#' + value },
      { key: 'quantity', header: 'Số lượng', align: 'end' },
      { key: 'monthlyRentVnd', header: 'Đơn giá thuê/tháng', align: 'end', render: value => value == null ? '—' : formatVnd(value) },
    ]} />
    {selected.lines.length > 0 && selected.lines.every(line => line.monthlyRentVnd != null) &&
      <p>Tiền thuê đã thỏa thuận ban đầu: {formatVnd(selected.lines.reduce((sum, line) => sum + line.monthlyRentVnd * line.quantity, 0) * selected.rentalMonths)}</p>}
    </>}
    {!selected.sourceReportId && selected.planConfirmedAt && <p>Phương án được xác nhận lúc {displayTime(selected.planConfirmedAt)} bởi người dùng #{selected.planConfirmedByUserId}: {selected.planConfirmationNote}</p>}
    {selected.depositConfirmedAt && <p>Tiền đặt cọc được xác nhận lúc {displayTime(selected.depositConfirmedAt)}{selected.depositConfirmedByUserId && <> bởi người dùng #{selected.depositConfirmedByUserId}</>}: {selected.depositConfirmationNote}</p>}
    {!reportRental && focusLatest && editable && latest?.id === selected.id && latestSurvey.data?.items[0] &&
      latestSurvey.data.items[0].id !== selected.surveyId && <p>Bản khảo sát đã thay đổi. Hãy lập phiên bản phương án mới từ bản khảo sát mới nhất.</p>}
    {confirmation && <form className="management-form" onSubmit={event => { event.preventDefault(); transition(confirmation) }}><fieldset disabled={pending}>
      <label>Minh chứng hoặc mã tham chiếu xác nhận<textarea required maxLength={2000} value={note} onChange={event => setNote(event.target.value)} /></label>
      <button type="submit">{confirmation === 'confirm-plan' ? 'Ghi nhận khách hàng xác nhận phương án' : 'Ghi nhận xác nhận tiền cọc bên ngoài hệ thống'}</button>
    </fieldset></form>}
    {selected.dossierReviewNote && <p>Ý kiến của quản trị viên: {selected.dossierReviewNote}</p>}
    <EvidenceImages vietnamese images={selected.depositBills} />
    {canSubmit && (<form onSubmit={event => { event.preventDefault(); transition('submit-installation') }}>
      <fieldset disabled={pending}><legend>Hồ sơ lắp đặt</legend>
        {!linked && <><p>Quản trị viên sẽ xác minh thông tin trước khi tạo hoặc liên kết tài khoản chủ nông trại và nông trại.</p>
          <label>Tên tài khoản khách hàng<input required maxLength={150} value={name} onChange={e => setName(e.target.value)} /></label>
          <label>Email tài khoản khách hàng<input required maxLength={255} type="email" value={email} onChange={e => setEmail(e.target.value)} /></label></>}
        <label>Ghi chú hồ sơ<textarea required maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
        <EvidenceImages vietnamese images={bills} onChange={setBills} onBusyChange={setReading} />
        <button disabled={reading || !bills.length}>Gửi yêu cầu lắp đặt</button>
      </fieldset></form>)}
  </section>
  return <SectionCard className="consultation-proposal" title={confirmation === 'confirm-plan' ? 'Xác nhận phương án' : confirmation === 'confirm-deposit' ? 'Xác nhận tiền cọc' :
    canSubmit ? 'Hồ sơ lắp đặt' : 'Phương án thiết bị'}>
    <ApiState vietnamese {...query} /><ApiState vietnamese {...detail} /><ApiState vietnamese {...latestSurvey} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {editable && !reportRental && !draft && (!focusLatest || !latest || latest.status === 'RETURNED' || revising) && page === 1 && !query.loading && !query.error && !['SUBMITTED', 'WAITING_ADMIN'].includes(query.data?.items[0]?.status) && <button className="app-ui-button" disabled={pending} onClick={() => {
      setDraft({ expectedRevision: query.data?.items[0]?.revision ?? 0, surveyId: '', rentalMonths: '', requestedInstallationAt: '', notes: '', lines: [emptyLine()] })
      setSelectedId(null); setRevising(false); setError(''); setNotice('')
    }}>Lập phương án</button>}
    {draft && !reportRental && <form aria-label="Phương án thiết bị" className="management-form" onSubmit={save}><fieldset disabled={pending} className="management-form"><legend>Phiên bản phương án {draft.expectedRevision + 1}</legend>
      <ApiState vietnamese {...surveys} /><ApiState vietnamese {...survey} />
      <ApiState vietnamese {...catalog} />
      {catalog.data && !products.length && <p>Chưa có thiết bị công khai nào có giá thuê theo tháng. Quản trị viên có thể đăng thiết bị trong mục Nội dung trang chủ.</p>}
      <div className="consultation-form-grid">
      <label>Phiên bản khảo sát<select required value={draft.surveyId} onChange={event => setDraft({ ...draft, surveyId: event.target.value, lines: [emptyLine()] })}>
        <option value="">Chọn bản khảo sát mới nhất</option>{surveys.data?.items.slice(0, 1).map(row => <option key={row.id} value={row.id}>Phiên bản {row.revision}: {row.farmName}</option>)}</select></label>
      <label>Thời hạn thuê (tháng)<input required type="number" min="1" max="120" step="1" {...field('rentalMonths')} /></label>
      <label>Thời gian lắp đặt mong muốn<input required type="datetime-local" {...field('requestedInstallationAt')} /></label>
      <label>Ghi chú phương án<textarea maxLength={4000} {...field('notes')} /></label></div>
      {draft.lines.map((line, index) => <fieldset key={index} className="management-form"><legend>Thiết bị {index + 1}</legend><div className="consultation-form-grid">
        <label>Khu vực khảo sát<select required {...lineField(index, 'surveyZoneId')}><option value="">Chọn khu vực</option>{survey.data?.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}</select></label>
        <label>Loại thiết bị<input required maxLength={150} {...lineField(index, 'deviceType')} /></label>
        <label>Thiết bị cho thuê đã công khai<select required {...lineField(index, 'publicContentId')}><option value="">Chọn thiết bị có giá thuê</option>
          {products.map(entry => <option key={entry.id} value={entry.id}>{entry.title} · {formatVnd(entry.estimatedMonthlyRentVnd)}/tháng</option>)}
        </select></label>
        <label>Số lượng<input required type="number" min="1" max="1000" step="1" {...lineField(index, 'quantity')} /></label>
        </div>{draft.lines.length > 1 && <button type="button" onClick={() => setDraft({ ...draft, lines: draft.lines.filter((_, i) => i !== index) })}>Xóa thiết bị {index + 1}</button>}
      </fieldset>)}
      <button type="button" disabled={draft.lines.length >= 100} onClick={() => setDraft({ ...draft, lines: [...draft.lines, emptyLine()] })}>Thêm thiết bị đề xuất</button>
      <button type="submit" className="app-ui-button app-ui-button--primary" disabled={!survey.data || !!survey.error}>Lưu phiên bản phương án</button>
      <button type="button" onClick={() => { setDraft(null); setError('') }}>Hủy bản nháp phương án</button>
    </fieldset></form>}
    {detailsInDialog && selected && <ManagementDialog title={`Chi tiết phương án · Phiên bản ${selected.revision}`} description={`Yêu cầu tư vấn #${consultationId}`} onClose={() => setSelectedId(null)} className="proposal-version-dialog">{selectedDetail}</ManagementDialog>}
    {!detailsInDialog && selectedDetail}
    <ProposalVersions collapsed={focusLatest}>
      {latest && selectedId && selectedId !== latest.id && <button type="button" onClick={() => open(latest.id)}>Về phương án mới nhất</button>}
      {editable && !reportRental && latest && !['SUBMITTED', 'WAITING_ADMIN', 'RETURNED'].includes(latest.status) &&
        <button type="button" disabled={pending} onClick={() => {
          setPage(1); setRevising(true); setSelectedId(null)
        }}>Chuẩn bị phiên bản mới</button>}
    {(!query.error || query.data) && <DataTable vietnamese caption="Các phiên bản phương án" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Phiên bản' }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={proposalStatusLabels[value] ?? 'Không xác định'} /> },
      { key: 'createdAt', header: 'Ngày ghi nhận', render: displayTime },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button className={detailsInDialog ? "app-ui-button" : undefined} disabled={pending} onClick={() => open(row.id)}>{detailsInDialog ? `Xem phương án ${row.revision}` : `Xem phiên bản phương án ${row.revision}`}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang các phiên bản phương án" />} />}
    </ProposalVersions>
  </SectionCard>
}

function ApprovedRentalDetails({ proposal, interactive }) {
  const [selectedKey, setSelectedKey] = useState(null)
  const zones = proposal.zones ?? []
  const groups = [...zones]
  if (proposal.farmEquipment) groups.push({
    ...proposal.farmEquipment, name: 'Thiết bị dùng chung', sourceZoneKey: 'farm',
    totalVnd: proposal.farmEquipment.rentalTotalVnd,
  })
  const active = groups.find(group => group.sourceZoneKey === selectedKey) ?? groups[0]
  return <>
    <dl className="consultation-visit__facts consultation-proposal__totals">
      {!interactive && <div><dt>Tổng tiền thuê</dt><dd>{formatVnd(proposal.rentalTotalVnd)}</dd></div>}
      {proposal.cropFlexFeeVnd > 0 && <div><dt>Tổng phí CropFlex</dt><dd>{formatVnd(proposal.cropFlexFeeVnd)}</dd></div>}
      <div><dt>Tổng chi phí thuê</dt><dd>{formatVnd(proposal.totalVnd)}</dd></div>
    </dl>
    {proposal.planConfirmedAt && <p>Quản trị viên #{proposal.planConfirmedByUserId} duyệt báo cáo lúc {displayTime(proposal.planConfirmedAt)}.</p>}
    {interactive && active ? <section className="proposal-equipment" aria-label="Phân bổ thiết bị">
      <h3>Thiết bị theo phạm vi <span>· {zones.length} khu vực{proposal.farmEquipment && ' và thiết bị dùng chung'}</span></h3>
      {groups.length > 1 && <div className="proposal-scope-picker" role="group" aria-label="Chọn phạm vi thiết bị">
        {groups.map(group => <button type="button" key={group.sourceZoneKey}
          aria-pressed={active === group} onClick={() => setSelectedKey(group.sourceZoneKey)}>
          <strong>{group.name}</strong><span>{formatVnd(group.totalVnd)}</span>
        </button>)}
      </div>}
      <div className="proposal-scope" aria-live="polite">
        <h4>{active.name} · {active.devices.length} loại thiết bị</h4>
        <RentalGroupDetails zone={active} />
      </div>
    </section> : groups.map(zone => <details className="consultation-proposal__zone" key={zone.sourceZoneKey}>
      <summary>{zone.name} · {formatVnd(zone.totalVnd)}</summary>
      <RentalGroupDetails zone={zone} />
    </details>)}
    {!active && <p>Phương án chưa có thông tin phân bổ thiết bị.</p>}
  </>
}

function RentalGroupDetails({ zone }) {
  return <>
    <dl className="consultation-visit__facts">
      {zone.rentalMonths != null && <div><dt>Thời hạn thuê</dt><dd>{zone.rentalMonths} tháng</dd></div>}
      <div><dt>Tiền thuê mỗi tháng</dt><dd>{formatVnd(zone.monthlyRentalVnd)}</dd></div>
      <div><dt>Tiền thuê toàn kỳ</dt><dd>{formatVnd(zone.rentalTotalVnd)}</dd></div>
      {zone.cropFlexFeeVnd > 0 && <>
        <div><dt>Gói CropFlex</dt><dd>{zone.cropFlex?.packageCode}</dd></div>
        <div><dt>Phí CropFlex</dt><dd>{formatVnd(zone.cropFlexFeeVnd)}</dd></div>
      </>}
      {zone.cropFlex?.policyVersionCode && <div><dt>Chính sách CropFlex</dt><dd>{zone.cropFlex.policyVersionCode}</dd></div>}
      {zone.cropFlex?.supportLimitVnd > 0 && <div><dt>Hạn mức hỗ trợ</dt><dd>{formatVnd(zone.cropFlex.supportLimitVnd)}</dd></div>}
    </dl>
    {zone.devices.length === 0 && <p>Chưa có thiết bị trong nhóm này.</p>}
    {zone.devices.length > 0 && <DataTable vietnamese caption={'Thiết bị tại ' + zone.name}
      rows={zone.devices.map(({ snapshot, termTotalVnd }) => ({ ...snapshot, id: snapshot.publicContentId, termTotalVnd }))}
      columns={[
        { key: 'productName', header: 'Thiết bị', render: (value, device) => <>{value}{device.sku && <small> {device.sku}</small>}</> },
        { key: 'quantity', header: 'Số lượng', align: 'end' },
        { key: 'monthlyRentVnd', header: 'Đơn giá thuê/tháng', align: 'end', render: formatVnd },
        { key: 'termTotalVnd', header: 'Thành tiền', align: 'end', render: formatVnd },
      ]} />}
  </>
}

function ProposalVersions({ collapsed, children }) {
  return collapsed ? <details className="consultation-archive"><summary>Lịch sử phương án</summary>{children}</details> : children
}
