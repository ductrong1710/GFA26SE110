import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time } from '../../utils/display'
import ApiState from './ApiState'
import CatalogProductImage from './CatalogProductImage'
import ManagementDialog from './ManagementDialog'
import { DataTable, SectionCard, StatusBadge } from './ui'

export const stockReportLabels = { Draft: 'Bản nháp', Pending: 'Chờ duyệt xuất kho', Returned: 'Cần chỉnh sửa', Approved: 'Đã xuất kho',
  QuantityPending: 'Chờ duyệt số lượng', QuantityApproved: 'Đã duyệt số lượng', QuantityReturned: 'Cần sửa số lượng' }
const status = value => stockReportLabels[value] ?? 'Chưa gửi'
const fieldKey = (entry, index) => (entry.proposalLineId ?? 'spare-' + entry.typeId) + ':' + index

export function StockReportHistory({ history, admin = false }) {
  if (!history?.length) return null
  return <DataTable vietnamese caption="Lịch sử báo cáo xuất kho" rows={history} columns={[
    { key: 'version', header: 'Phiên bản', render: (version, row) => admin
      ? <Link to={'/app/inventory/stock-requests/' + row.id}>Phiên bản {version}</Link> : version },
    { key: 'status', header: 'Trạng thái', render: status },
    { key: 'submittedAt', header: 'Thời điểm gửi', render: time },
    { key: 'reviewedBy', header: 'Người duyệt' },
    { key: 'reviewedAt', header: 'Thời điểm xử lý', render: value => value ? time(value) : '—' },
    { key: 'reviewReason', header: 'Lý do chỉnh sửa' },
  ]} />
}

export function StockReportDetails({ view, admin = false }) {
  const row = view.report
  if (!row) return null
  const types = new Map(view.types.map(type => [type.id, type]))
  if (row.status.startsWith('Quantity')) return <>
    <ul>{view.requirements.map(line => <li key={line.lineId}>{line.zoneName} · {line.name} × {line.quantity}</li>)}</ul>
    {row.spareQuantities?.length ? <ul aria-label="Thiết bị dự phòng">
      {row.spareQuantities.map(spare => <li key={spare.typeId}>{types.get(spare.typeId)?.name} × {spare.quantity} · {spare.reason}
        {row.status === 'QuantityPending' && ` · Khả dụng ${types.get(spare.typeId)?.available ?? 0}`}</li>)}
    </ul> : <p>Không đề nghị thiết bị dự phòng.</p>}
    {row.reviewReason && <p role="status">{row.reviewReason}</p>}
    <StockReportHistory history={view.history} admin={admin} />
  </>
  const requirements = new Map(view.requirements.map(item => [item.lineId, item]))
  const entries = row.entries.flatMap(entry => {
    const line = requirements.get(entry.proposalLineId)
    const type = types.get(entry.typeId)
    return entry.serials.filter(Boolean).map((serial, index) => ({
      id: fieldKey(entry, index), serial, name: line?.name ?? type?.name, sku: line?.sku ?? type?.sku,
      group: line ? line.zoneName : 'Dự phòng', reason: line ? null : entry.reason, spare: !line,
    }))
  })
  const columns = [
    { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
    { key: 'status', header: 'Trạng thái', render: () => row.status === 'Pending' ? 'Đang khóa'
      : row.status === 'Approved' ? 'Đã xuất kho' : row.status === 'Returned' ? 'Đã giải phóng khóa' : 'Chưa khóa' },
  ]
  const main = entries.filter(x => !x.spare)
  const spare = entries.filter(x => x.spare)
  const sharedJob = view.requirements.some(line => line.equipmentScope === 'FARM')
  const serialList = items => <ul>{items.map(item => <li key={item.id}>
    <strong>{item.serial}</strong> · {item.name} · SKU {item.sku ?? '—'}{item.reason && ` · ${item.reason}`}
  </li>)}</ul>
  return <>
    <p>Thiết bị chính {main.length} · Dự phòng {spare.length} · Tổng {entries.length}</p>
    {[...new Set(main.map(x => x.group))].map(zone => <SectionCard key={zone} title={zone}>
      {sharedJob ? serialList(main.filter(x => x.group === zone)) :
        <DataTable vietnamese caption={'Thiết bị chính – ' + zone} columns={columns} rows={main.filter(x => x.group === zone)} />}
    </SectionCard>)}
    <SectionCard title="Thiết bị dự phòng">
      {spare.length ? (sharedJob ? serialList(spare) : <DataTable vietnamese caption="Thiết bị dự phòng" rows={spare}
        columns={[...columns, { key: 'reason', header: 'Lý do đề xuất' }]} />) : <p>Không có thiết bị dự phòng.</p>}
    </SectionCard>
    {row.note && <p>Ghi chú KTV: {row.note}</p>}
    {row.reviewReason && <p role="status">Lý do cần chỉnh sửa: {row.reviewReason}</p>}
    <StockReportHistory history={view.history} admin={admin} />
  </>
}

export default function StockPreparation({ job, onChanged }) {
  const path = '/api/installation-jobs/' + job.id + '/stock-preparation'
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000)
  const view = query.data
  const requiresQuantities = view?.requiresQuantityApproval ??
    (view?.requirements.some(line => line.equipmentScope === 'FARM') && !view.supplement)
  function saved(fresh) { query.replaceData(fresh); onChanged(fresh) }
  return <SectionCard title="Chuẩn bị thiết bị" actions={view?.report &&
    <StatusBadge status={view.report.status} label={status(view.report.status)} />}>
    <ApiState vietnamese {...query} />
    {view && (view.jobStatus === 'ACCEPTED' && view.report?.status !== 'QuantityPending'
      ? requiresQuantities && (!view.report || view.report.status === 'QuantityReturned')
        ? <QuantityRequest view={view} path={path} onSaved={saved} />
        : <StockPreparationForm key={view.jobId} view={view} path={path} onSaved={saved} fixedSpares={requiresQuantities} />
      : <StockReportDetails view={view} />)}
  </SectionCard>
}

function QuantityRequest({ view, path, onSaved }) {
  const [entries, setEntries] = useState({})
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const spares = Object.entries(entries).filter(([, item]) => item.quantity > 0)
    .map(([id, item]) => ({ typeId: Number(id), quantity: item.quantity, reason: item.reason ?? '' }))
  async function submit(event) {
    event.preventDefault()
    setBusy(true); setError('')
    try {
      onSaved(await api.request(path + '/quantities', { method: 'POST', retry: false, body: { expectedRevision: view.jobRevision, spares } }))
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }
  return <form className="management-form" onSubmit={submit}>
    <h3>Đề nghị cấp phát</h3>
    <ul>{view.requirements.map(line => <li key={line.lineId}>{line.zoneName} · {line.name} × {line.quantity}</li>)}</ul>
    {view.report?.reviewReason && <p role="alert">{view.report.reviewReason}</p>}
    {view.types.map(type => <div key={type.id}>
      <label>Dự phòng {type.name} ({type.sku})<input type="number" min="0" max={Math.min(1000, type.available)}
        value={entries[type.id]?.quantity ?? 0}
        onChange={event => setEntries({ ...entries, [type.id]: { ...entries[type.id], quantity: Number(event.target.value) } })} /></label>
      {entries[type.id]?.quantity > 0 && <label>Lý do dự phòng<textarea required maxLength={1000} value={entries[type.id]?.reason ?? ''}
        onChange={event => setEntries({ ...entries, [type.id]: { ...entries[type.id], reason: event.target.value } })} /></label>}
    </div>)}
    {error && <p role="alert">{error}</p>}
    <button className="app-ui-button app-ui-button--primary" type="submit" disabled={busy}>Gửi yêu cầu duyệt số lượng</button>
  </form>
}

function StockPreparationForm({ view, path, onSaved, fixedSpares = false }) {
  const report = view.supplement && view.report?.status === 'Approved' ? null : view.report
  const [main, setMain] = useState(() => view.requirements.map(line => ({
    proposalLineId: line.lineId, typeId: line.typeId, serials: Array.from({ length: line.quantity }, (_, i) =>
      report?.entries.find(x => x.proposalLineId === line.lineId)?.serials[i] ?? ''),
  })))
  const [spares, setSpares] = useState(() => fixedSpares
    ? (view.report?.spareQuantities ?? []).map(item => ({ ...item, proposalLineId: null,
      serials: Array.from({ length: item.quantity }, (_, index) =>
        view.report?.entries.find(entry => entry.proposalLineId == null && entry.typeId === item.typeId)?.serials[index] ?? '') }))
    : view.supplement ? [] : view.report?.entries.filter(x => x.proposalLineId == null) ?? [])
  const [note, setNote] = useState(report?.note ?? '')
  const [checks, setChecks] = useState({})
  const [pending, setPending] = useState(false)
  const [checking, setChecking] = useState({})
  const [error, setError] = useState('')
  const [confirm, setConfirm] = useState(false)
  const [draftNotice, setDraftNotice] = useState('')
  const [addSpare, setAddSpare] = useState(false)
  const [spareType, setSpareType] = useState('')
  const entries = [...main, ...spares]
  const seen = new Map()
  for (const entry of entries) for (const serial of entry.serials) {
    const code = serial.trim()
    if (code) seen.set(code, (seen.get(code) ?? 0) + 1)
  }
  const codeCount = groups => groups.reduce((sum, entry) => sum + entry.serials.filter(value => value.trim()).length, 0)
  const totalMain = view.requirements.reduce((sum, line) => sum + line.quantity, 0)
  const filledMain = codeCount(main)
  const spareCount = spares.reduce((sum, entry) => sum + entry.serials.length, 0)
  const allowedSpare = entry => fixedSpares ? entry.quantity : view.types.find(type => type.id === entry.typeId)?.available ?? 0
  const serialChecked = (entry, index) => {
    const code = entry.serials[index].trim()
    const result = checks[fieldKey(entry, index)]
    return code && seen.get(code) === 1 && result?.serial === code && result.valid
  }
  const ready = totalMain + spareCount <= 1000 && filledMain === totalMain && spares.every(x => x.reason?.trim() && x.serials.length > 0 && x.serials.length <= allowedSpare(x)) &&
    entries.every(entry => entry.serials.every((_, index) => serialChecked(entry, index)))

  async function check(entry, index) {
    const serial = entry.serials[index].trim()
    const key = fieldKey(entry, index)
    if (!serial || seen.get(serial) > 1 || checking[key] || pending) return
    setChecking(state => ({ ...state, [key]: true }))
    try {
      const response = await api.request(path + '/check-serial', { method: 'POST', retry: false,
        body: { typeId: entry.typeId, proposalLineId: entry.proposalLineId, serial } })
      setChecks(state => ({ ...state, [key]: { ...response, serial } }))
    } catch (err) { setChecks(state => ({ ...state, [key]: { serial, valid: false, message: err.message } })) }
    finally { setChecking(state => ({ ...state, [key]: false })) }
  }

  async function save(submit) {
    if (pending || (submit && !ready)) return
    setPending(true); setError(''); setDraftNotice('')
    try {
      const result = await api.request(path + (submit ? '/submit' : ''), { method: submit ? 'POST' : 'PUT', retry: false,
        toastMessage: submit ? 'Đã gửi báo cáo đề nghị xuất kho.' : 'Đã lưu nháp.',
        body: { expectedRevision: view.jobRevision, entries, note } })
      setConfirm(false)
      if (!submit) setDraftNotice('Đã lưu nháp.')
      onSaved(result)
    } catch (err) {
      setConfirm(false); setError(err.message)
      if (submit) setChecks({})
    }
    finally { setPending(false) }
  }

  function updateEntry(entry, patch) {
    const change = items => items.map(item => item === entry ? { ...item, ...patch } : item)
    if (entry.proposalLineId == null) setSpares(change)
    else setMain(change)
  }

  function serialFields(entry) {
    return entry.serials.map((value, index) => {
      const key = fieldKey(entry, index)
      const serial = value.trim()
      const duplicate = serial && seen.get(serial) > 1
      const result = checks[key]?.serial === serial ? checks[key] : null
      return <div key={key} className="app-ui-grid stock-serial-fields">
        <label>Số sê-ri {index + 1}<input value={value} maxLength={120} autoComplete="off" placeholder="Nhập số sê-ri trên thiết bị"
          aria-invalid={Boolean(duplicate || result?.valid === false)}
          onChange={event => {
            updateEntry(entry, { serials: entry.serials.map((x, i) => i === index ? event.target.value : x) })
            setChecks(state => ({ ...state, [key]: null }))
          }}
          onKeyDown={event => { if (event.key === 'Enter') { event.preventDefault(); void check(entry, index) } }} /></label>
        <div><button type="button" className="app-ui-button" disabled={!serial || duplicate || checking[key]}
          onClick={() => check(entry, index)}>{checking[key] ? 'Đang kiểm tra…' : 'Kiểm tra'}</button>
          {duplicate ? <p role="alert">Số sê-ri bị trùng trong báo cáo.</p>
            : result ? <p role={result.valid ? 'status' : 'alert'}>{result.message}</p> : serial && <p>Chưa kiểm tra</p>}</div>
      </div>
    })
  }

  const summary = <p>Chính đã nhập {filledMain}/{totalMain} · Dự phòng {spareCount} · Tổng đề nghị xuất {totalMain + spareCount}</p>
  const waitingForPickup = view.serialEntryOpensAt && view.serverTime &&
    Date.parse(view.serverTime) < Date.parse(view.serialEntryOpensAt)
  return <>
    {view.report?.reviewReason && <p role="alert">Lý do cần chỉnh sửa: {view.report.reviewReason}</p>}
    {view.serialEntryOpensAt && <p>Giờ bắt đầu nhận thiết bị theo lịch {time(view.serialEntryOpensAt)}</p>}
    <p>{waitingForPickup ? 'Chưa đến giờ nhận thiết bị tại kho HQ.' :
      'Đến kho lấy thiết bị và nhập số sê-ri trên từng thiết bị trước khi gửi đề nghị xuất kho.'}</p>
    <fieldset disabled={pending || waitingForPickup} className="management-form">
      {[...new Map(view.requirements.map(line => [line.zoneId, line.zoneName]))].map(([id, name]) =>
        <details key={id} open><summary>{name}</summary>
          {view.requirements.filter(line => line.zoneId === id).map(line => {
            const entry = main.find(x => x.proposalLineId === line.lineId)
            const product = view.types.find(x => x.id === line.typeId)
            return <SectionCard key={line.lineId} title={line.name}>
              {product && <CatalogProductImage product={product} imagePath={path + '/types/' + product.id + '/image'} />}
              <p>SKU {line.sku ?? '—'} · Đã nhập {codeCount([entry])}/{line.quantity}</p>
              {serialFields(entry)}
            </SectionCard>
          })}
        </details>)}
      {(!view.supplement || fixedSpares) && <SectionCard title="Thiết bị dự phòng">
        {!fixedSpares && <div className="app-ui-actions">
          <button className="app-ui-button" type="button" aria-pressed={!addSpare && !spares.length} onClick={() => {
            setAddSpare(false); setSpares([])
          }}>Không cần thiết bị dự phòng</button>
          <button className="app-ui-button" type="button" onClick={() => setAddSpare(true)}>Thêm thiết bị dự phòng</button>
        </div>}
        {addSpare && <div className="app-ui-actions"><label>Loại thiết bị<select value={spareType} onChange={e => setSpareType(e.target.value)}>
          <option value="">Chọn loại thiết bị</option>
          {view.types.filter(type => type.available > 0 && !spares.some(x => x.typeId === type.id)).map(type =>
            <option key={type.id} value={type.id}>{type.name} · {type.sku} · Khả dụng {type.available}</option>)}
        </select></label>
          <button type="button" className="app-ui-button" disabled={!spareType} onClick={() => {
            const typeId = Number(spareType)
            if (spares.some(x => x.typeId === typeId)) return
            setSpares(items => [...items, { proposalLineId: null, typeId, serials: [''], reason: '' }]); setSpareType('')
          }}>Thêm loại</button>
        </div>}
        {spares.map(entry => {
          const product = view.types.find(x => x.id === entry.typeId)
          return <SectionCard title={product?.name ?? 'Thiết bị dự phòng'} key={entry.typeId}
            actions={!fixedSpares && <button type="button" className="app-ui-button" onClick={() => setSpares(items => items.filter(x => x !== entry))}>Bỏ loại này</button>}>
            <p>SKU {product?.sku ?? '—'} · {fixedSpares ? 'Đã duyệt' : 'Khả dụng'} {allowedSpare(entry)}</p>
            {!fixedSpares && <label>Số lượng dự phòng<input type="number" min="0" max={Math.min(1000, allowedSpare(entry))}
              value={entry.serials.length} onChange={e => {
                const value = Math.min(Math.max(entry.serials.length, allowedSpare(entry)), 1000, Number(e.target.value))
                if (Number.isInteger(value) && value >= 0)
                  updateEntry(entry, { serials: Array.from({ length: value }, (_, i) => entry.serials[i] ?? '') })
              }} /></label>}
            {serialFields(entry)}
            {fixedSpares ? <p>{entry.reason}</p> : <label>Lý do đề xuất<textarea maxLength={1000} value={entry.reason ?? ''}
              onChange={e => updateEntry(entry, { reason: e.target.value })} /></label>}
          </SectionCard>
        })}
      </SectionCard>}
      <label>Ghi chú của kỹ thuật viên<textarea maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      {summary}
      {error && <p role="alert">{error}</p>}{draftNotice && <p role="status">{draftNotice}</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" onClick={() => save(false)}>Lưu nháp</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={!ready} onClick={() => setConfirm(true)}>Gửi đề nghị xuất kho</button>
      </div>
    </fieldset>
    {confirm && <ManagementDialog title="Gửi báo cáo đề nghị xuất kho" onClose={() => setConfirm(false)} closeDisabled={pending} closeLabel="Đóng">
      {summary}{note.trim() && <p>Ghi chú: {note}</p>}
      <p>Sau khi gửi, báo cáo sẽ khóa chỉnh sửa cho đến khi quản trị viên xử lý.</p>
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={pending || !ready} onClick={() => save(true)}>Xác nhận gửi</button>
    </ManagementDialog>}
    <StockReportHistory history={view.history} />
  </>
}
