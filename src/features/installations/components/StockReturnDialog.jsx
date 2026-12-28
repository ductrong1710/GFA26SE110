import './InstallationDeviceSummary.css'
import './StockReturnDialog.css'
import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { button, primary, stockReturnLabels } from '../constants/fieldWork.js'

const choices = { good: 'Còn tốt', damaged: 'Bị hỏng', missing: 'Chưa thu hồi' }

export function StockReturnDialog({ rows, retained, job, pending, error, save, close }) {
  const [conditions, setConditions] = useState({})
  const [reasons, setReasons] = useState({})
  const checkedGood = rows.filter(row => (row.canReturnGood ?? row.condition === 'good') &&
    row.condition !== 'damaged' && !conditions[row.serialId])
  const needsReason = row => row.requiresMissingReason && conditions[row.serialId] === 'missing' || row.condition !== 'damaged' && conditions[row.serialId] === 'damaged'
  const ready = rows.filter(row => conditions[row.serialId] && (!needsReason(row) || reasons[row.serialId]?.trim())).length
  return <ManagementDialog className="stock-return" title="Xác nhận đã về trụ sở" closeLabel="Đóng"
    description={`Nhiệm vụ #${job.id}${job.farmName ? ' · ' + job.farmName : ''}`} onClose={() => { if (!pending) close() }} closeDisabled={pending}>
    <form onSubmit={event => {
      event.preventDefault()
      if (pending || ready !== rows.length) return
      save(rows.map(row => ({ serialId: row.serialId, condition: conditions[row.serialId], reason: needsReason(row) ? reasons[row.serialId]?.trim() : undefined })))
    }}>
      <div className="stock-return__body">
      <dl className="stock-return__counts">
        <div><dt>Đã xuất kho</dt><dd>{rows.length + retained}</dd></div>
        <div><dt>Giữ tại trại</dt><dd>{retained}</dd></div>
        <div><dt>Cần đối soát</dt><dd>{rows.length}</dd></div>
      </dl>
      {rows.length ? <div className="stock-return__tools">
      <strong>Chọn tình trạng từng thiết bị</strong>
      {checkedGood.length > 1 && <button type="button" className={button} disabled={pending} onClick={() =>
        setConditions(previous => ({ ...previous, ...Object.fromEntries(checkedGood.map(row => [row.serialId, 'good'])) }))}>
        Đánh dấu {checkedGood.length} thiết bị còn tốt
      </button>}
      </div> : <p>Chuyến này không có thiết bị cần đối soát.</p>}
      {Object.keys(stockReturnLabels).map(key => {
        const candidates = rows.filter(row => row.condition === key)
        return candidates.length > 0 && <section key={key} className="stock-return__group">
          <h3>{key === 'good' ? 'Dự phòng chưa sử dụng' : key === 'damaged' ? 'Thiết bị đã báo lỗi' : 'Thiết bị chính chưa lắp'} ({candidates.length})</h3>
          {candidates.map(row => <div className="stock-return__row" key={row.serialId}>
          <div><strong>{row.name}</strong><DeviceIdentifier inline ambiguous label="số sê-ri" value={row.serial} /></div>
          <div className="stock-return__choices" role="radiogroup" aria-label={row.name + ' · ' + row.serial}>
            {Object.entries(choices).map(([value, label]) => value === 'good' && !(row.canReturnGood ?? key === 'good') ? null :
              <label key={value} data-condition={value}>
                <input type="radio" required disabled={pending} name={'condition-' + row.serialId} value={value}
                  checked={conditions[row.serialId] === value}
                  onChange={() => setConditions(previous => ({ ...previous, [row.serialId]: value }))} />
                {label}
              </label>)}
          </div>
          {needsReason(row) && <label>{conditions[row.serialId] === 'missing' ? 'Lý do chưa thu hồi hoặc thất lạc' : 'Nguyên nhân hỏng'}<textarea disabled={pending} required maxLength={900} value={reasons[row.serialId] ?? ''}
            onChange={event => setReasons(previous => ({ ...previous, [row.serialId]: event.target.value }))} /></label>}
          </div>)}
        </section>
      })}
      </div>
      <footer>
        {error && <p role="alert">{error}</p>}
        {rows.length > 0 && <div aria-live="polite" className="stock-return__progress">
          <strong>{ready}/{rows.length} đã kiểm tra</strong>
          <small>{Object.entries(choices).map(([value, label]) =>
            label + ' ' + rows.filter(row => conditions[row.serialId] === value).length).join(' · ')}</small>
        </div>}
        <button type="button" className={button} onClick={close} disabled={pending}>Hủy</button>
        <button className={primary} disabled={pending || ready !== rows.length}>{pending ? 'Đang lưu…' : rows.length ? 'Xác nhận về và hoàn trả' : 'Xác nhận đã về trụ sở'}</button>
      </footer>
    </form>
  </ManagementDialog>
}

export function WarehouseReturns({ view, pending, change, error }) {
  const [selected, setSelected] = useState([])
  const rows = view.warehousePending ?? []
  const totals = view.stockSummary
  if (!totals) return null
  const items = rows.filter(row => selected.includes(row.serialId))
  const good = rows.filter(row => row.condition === 'good')
  return <section className="installation-stock-summary">
    <h3 className="installation-stock-heading">Đối soát thiết bị</h3>
    <dl className="installation-stock-totals">
      <div><dt>Đã nhận</dt><dd>{totals.received}</dd></div>
      <div><dt>Đã lắp</dt><dd>{totals.installed}</dd></div>
      <div><dt>Dự phòng đã dùng</dt><dd>{totals.spareUsed}</dd></div>
      <div><dt>Dự phòng chưa dùng</dt><dd>{totals.spareUnused}</dd></div>
      <div><dt>Hỏng</dt><dd>{totals.damaged}</dd></div>
      <div><dt>Chưa thu hồi hoặc thất lạc</dt><dd>{totals.missing}</dd></div>
      <div className={totals.pending > 0 ? 'pending' : ''}><dt>Cần hoàn trả</dt><dd>{totals.pending}</dd></div>
    </dl>
    {rows.length > 0 && <fieldset disabled={pending}>
      <legend>Chờ kho xác nhận ({rows.length})</legend>
      {view.canReview && good.length > 0 && <button type="button" className={button}
        onClick={() => setSelected(good.map(row => row.serialId))}>Chọn tất cả thiết bị tốt ({good.length})</button>}
      {rows.map(row => <p key={row.serialId}><label>
        {view.canReview && <input type="checkbox" checked={selected.includes(row.serialId)}
          onChange={e => setSelected(e.target.checked ? [...selected, row.serialId] : selected.filter(id => id !== row.serialId))} />}
        {' '}{row.name} · {row.sku} · {row.serial} · {stockReturnLabels[row.condition]} {row.reason}
      </label></p>)}
      {view.canReview && <>
        <p>Chỉ xác nhận sau khi kiểm tra thực tế. Thiết bị hỏng hoặc chưa thu hồi sẽ không trở lại tồn khả dụng.</p>
        <button type="button" className={primary} disabled={!items.length || pending}
          onClick={() => change('/devices/receive-batch', { stockReturns: items.map(({ serialId, condition }) => ({ serialId, condition })) })}>
          Xác nhận đối soát ({items.length})
        </button>
        {error && <p role="alert">{error}</p>}
      </>}
    </fieldset>}
  </section>
}
