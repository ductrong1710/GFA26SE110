import { useState } from 'react'
import { Alert, Button, Progress } from 'antd'
import { api } from '../../../shared/api'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import CatalogProductImage from './CatalogProductImage'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { SectionCard } from '../../../shared/ui'
import { fieldKey, stockScope } from '../utils/stockPreparation.js'
import { StockReportHistory } from './StockReportDetails.jsx'
import { StockSerialSelect, StockPickupModal } from './StockPickupModal.jsx'

export function StockPreparationForm({ view, path, onSaved, fixedSpares = false }) {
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
  const [note, setNote] = useState(report?.status === 'QuantityApproved' ? '' : report?.note ?? '')
  const [checks, setChecks] = useState({})
  const [pending, setPending] = useState(false)
  const [checking, setChecking] = useState({})
  const [error, setError] = useState('')
  const [confirm, setConfirm] = useState(false)
  const [draftNotice, setDraftNotice] = useState('')
  const [addSpare, setAddSpare] = useState(false)
  const [spareType, setSpareType] = useState('')
  const [picker, setPicker] = useState(null)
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
  const ready = totalMain + spareCount <= 1000 && filledMain === totalMain && spares.every(x => (fixedSpares || x.reason?.trim()) && x.serials.length > 0 && x.serials.length <= allowedSpare(x)) &&
    entries.every(entry => entry.serials.every((_, index) => serialChecked(entry, index)))

  async function check(entry, index, serial = entry.serials[index].trim()) {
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
        <div><span>Số sê-ri {index + 1}</span>
          <StockSerialSelect path={path} typeId={entry.typeId} proposalLineId={entry.proposalLineId}
            value={value} seen={seen} label={'Số sê-ri ' + (index + 1) + ' · ' + (view.types.find(type => type.id === entry.typeId)?.name ?? '')}
            disabled={Boolean(pickupLocked || checking[key])} invalid={Boolean(duplicate || result?.valid === false)}
          onChange={selected => {
            if (selected && selected !== value && seen.has(selected)) return
            updateEntry(entry, { serials: entry.serials.map((x, i) => i === index ? selected ?? '' : x) })
            setChecks(state => ({ ...state, [key]: null }))
            if (selected) void check(entry, index, selected)
          }}
          /></div>
        <div>{serial && !duplicate && !result?.valid && <button type="button" className="app-ui-button" disabled={checking[key]}
          onClick={() => check(entry, index)}>{checking[key] ? 'Đang kiểm tra…' : 'Kiểm tra'}</button>}
          {duplicate ? <p role="alert">Số sê-ri bị trùng trong báo cáo.</p>
            : result ? <p role={result.valid ? 'status' : 'alert'}>{result.message}</p> : serial && <p>Chưa kiểm tra</p>}</div>
      </div>
    })
  }

  const summary = <p>Thiết bị chính đã chọn {filledMain}/{totalMain} · Dự phòng {spareCount} · Tổng đề nghị xuất {totalMain + spareCount}</p>
  const waitingForPickup = view.canReceiveEquipment == null && view.serialEntryOpensAt && view.serverTime &&
    Date.parse(view.serverTime) < Date.parse(view.serialEntryOpensAt)
  const groups = fixedSpares ? Array.from(Map.groupBy(entries, entry => entry.typeId), ([id, group]) => {
    const product = view.types.find(type => type.id === id)
    const lines = view.requirements.filter(line => line.typeId === id)
    return { id, entries: group, name: product?.name ?? lines[0]?.name ?? 'Thiết bị',
      sku: product?.sku ?? lines[0]?.sku, scopes: [...new Set(lines.map(stockScope))],
      main: group.reduce((sum, entry) => sum + (entry.proposalLineId == null ? 0 : entry.serials.length), 0),
      spare: group.find(entry => entry.proposalLineId == null)?.serials.length ?? 0 }
  }) : []
  const picking = groups.find(group => group.id === picker)
  const scopeGroups = Map.groupBy(groups, group => group.scopes.includes('Dùng chung toàn Farm')
    ? 'Dùng chung toàn Farm' : 'Thiết bị theo Zone')
  const selectedCount = codeCount(entries)
  const total = totalMain + spareCount
  const pickupBlocked = view.canReceiveEquipment === false
  const pickupLocked = pending || pickupBlocked || Boolean(waitingForPickup)
  return <>
    {view.report?.reviewReason && <p role="alert">Lý do cần chỉnh sửa: {view.report.reviewReason}</p>}
    {fixedSpares ? <div className="stock-pickup">
      <div className="stock-pickup-heading">
        <div><strong>Công việc #{view.jobId} · {view.farmName}</strong>
          {view.serialEntryOpensAt && <p>Được nhận thiết bị từ {time(view.serialEntryOpensAt)}</p>}</div>
        <strong>Đã chọn {selectedCount}/{total} thiết bị</strong>
      </div>
      <Progress percent={total ? Math.round(selectedCount * 100 / total) : 0} showInfo={false} strokeColor="#176346" />
      {view.canReceiveEquipment === true && <Alert type="success" showIcon title={view.authorizedHoldId
        ? 'Tự cấp theo lượt giữ #' + view.authorizedHoldId + ' · Chưa bàn giao vật lý.'
        : 'Đã duyệt số lượng. Có thể nhận thiết bị tại kho.'} />}
      {pickupBlocked && <Alert type="info" showIcon title={view.equipmentPickupBlockedReason || 'Chưa đủ điều kiện nhận thiết bị.'} />}
      {waitingForPickup && <Alert type="info" showIcon title="Chưa đến giờ nhận thiết bị tại kho HQ." />}
      <section className="stock-pickup-list">
        <h3>Thiết bị cần nhận</h3>
        <div className="stock-pickup-row stock-pickup-labels"><span>Thiết bị</span><span>Chính</span>
          <span>Dự phòng</span><span>Đã chọn</span><span>Thao tác</span></div>
        {[...scopeGroups].map(([scope, devices]) => <div key={scope}>
          <h4>{scope}</h4>
          {devices.map(group => <div key={group.id} className="stock-pickup-row">
          <div><strong>{group.name}</strong><small>{[...group.scopes, group.sku].filter(Boolean).join(' · ')}</small></div>
          <div><small>Chính</small>{group.main}</div>
          <div><small>Dự phòng</small>{group.spare}</div>
          <div><small>Đã chọn</small>{codeCount(group.entries)}/{group.main + group.spare}<small>Còn thiếu {group.main + group.spare - codeCount(group.entries)}</small></div>
          <Button disabled={pickupLocked} onClick={() => setPicker(group.id)}>Chọn thiết bị</Button>
          </div>)}
        </div>)}
      </section>
      <section className="stock-pickup-list">
        <h3>Serial đã chọn</h3>
        {selectedCount === 0 ? <p>Chưa chọn thiết bị.</p> : groups.filter(group => codeCount(group.entries)).map(group =>
          <div key={group.id} className="stock-pickup-selected"><strong>{group.name}</strong>
            <ul>{group.entries.flatMap(entry => entry.serials.map((serial, index) => serial && <li key={fieldKey(entry, index)}>
              <span>{serial} · {entry.proposalLineId == null ? 'Dự phòng' : stockScope(view.requirements.find(line => line.lineId === entry.proposalLineId))}</span>
              <Button size="small" type="link" disabled={pickupLocked} aria-label={'Bỏ chọn ' + serial}
                onClick={() => updateEntry(entry, { serials: entry.serials.map((code, slot) => slot === index ? '' : code) })}>Bỏ chọn</Button>
            </li>))}</ul>
          </div>)}
        {selectedCount < total && <p>Còn thiếu {total - selectedCount} thiết bị.</p>}
        {selectedCount === total && total > 0 && !ready &&
          <p>Mở «Chọn thiết bị» để xác nhận lại các serial đã chọn trước khi gửi báo cáo.</p>}
      </section>
    </div> : <>
      {view.serialEntryOpensAt && <p>Giờ bắt đầu nhận thiết bị theo lịch {time(view.serialEntryOpensAt)}</p>}
      <p>{waitingForPickup ? 'Chưa đến giờ nhận thiết bị tại kho HQ.' :
        'Chọn mã serial khớp với từng thiết bị thực tế nhận tại kho trước khi gửi đề nghị xuất kho.'}</p>
    </>}
    <fieldset disabled={pickupLocked} className={fixedSpares ? 'management-form stock-pickup-note' : 'management-form'}>
      {!fixedSpares && [...new Map(view.requirements.map(line => [line.zoneId, line.zoneName]))].map(([id, name]) =>
        <details key={id} open><summary>{name}</summary>
          {view.requirements.filter(line => line.zoneId === id).map(line => {
            const entry = main.find(x => x.proposalLineId === line.lineId)
            const product = view.types.find(x => x.id === line.typeId)
            return <SectionCard key={line.lineId} title={line.name}>
              {product && <CatalogProductImage product={product} imagePath={path + '/types/' + product.id + '/image'} />}
              <p>SKU {line.sku ?? '—'} · Đã chọn {codeCount([entry])}/{line.quantity}</p>
              {serialFields(entry)}
            </SectionCard>
          })}
        </details>)}
      {!view.supplement && !fixedSpares && <SectionCard title="Thiết bị dự phòng">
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
            {!fixedSpares && <label>Lý do đề xuất<textarea maxLength={1000} value={entry.reason ?? ''}
              onChange={e => updateEntry(entry, { reason: e.target.value })} /></label>}
          </SectionCard>
        })}
      </SectionCard>}
      <label>Ghi chú của kỹ thuật viên<textarea maxLength={2000} value={note} onChange={e => setNote(e.target.value)} /></label>
      {!fixedSpares && summary}
      {error && <p role="alert">{error}</p>}{draftNotice && <p role="status">{draftNotice}</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" onClick={() => save(false)}>Lưu nháp</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={!ready} onClick={() => setConfirm(true)}>
          {fixedSpares ? 'Gửi báo cáo nhận thiết bị cho Admin' : 'Gửi đề nghị xuất kho'}
        </button>
      </div>
    </fieldset>
    {picking && <StockPickupModal key={picking.id} group={picking} path={path} disabled={pickupLocked}
      usedElsewhere={new Set(entries.filter(entry => entry.typeId !== picking.id).flatMap(entry => entry.serials).filter(Boolean))}
      onClose={() => setPicker(null)} onApply={(next, verified) => {
        const replace = items => items.map(entry => next.find(item =>
          item.typeId === entry.typeId && item.proposalLineId === entry.proposalLineId) ?? entry)
        setMain(replace)
        setSpares(replace)
        setChecks(previous => ({ ...previous, ...verified }))
        setPicker(null)
      }} />}
    {confirm && <ManagementDialog title="Gửi báo cáo đề nghị xuất kho"
      onClose={() => { if (!pending) setConfirm(false) }} closeDisabled={pending} closeLabel="Đóng">
      <div className="management-form">
        {summary}
        <p>#{view.jobId} · {view.farmName}</p>
        <ul>{entries.map(entry => {
          const requirement = view.requirements.find(line => line.lineId === entry.proposalLineId)
          return <li key={fieldKey(entry, 0)}>{requirement ? stockScope(requirement) : 'Dự phòng'} ·
            {' '}{view.types.find(type => type.id === entry.typeId)?.sku ?? requirement?.name} · {entry.serials.join(', ')}</li>
        })}</ul>
        {note.trim() && <p>Ghi chú: {note}</p>}
        <p>Sau khi gửi, báo cáo sẽ khóa chỉnh sửa cho đến khi quản trị viên xử lý.</p>
      </div>
      <footer>
        <button type="button" className="app-ui-button" disabled={pending} onClick={() => setConfirm(false)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={pickupLocked || !ready}
          onClick={() => save(true)}>{pending ? 'Đang gửi…' : 'Xác nhận gửi'}</button>
      </footer>
    </ManagementDialog>}
    <StockReportHistory history={view.history} />
  </>
}
