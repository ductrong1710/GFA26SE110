import './InstallationDeviceSummary.css'
import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { button, primary, stockReturnLabels } from '../constants/fieldWork.js'

export function StockReturnDialog({ rows, retained, job, pending, error, save, close }) {
  const [conditions, setConditions] = useState({})
  const [reasons, setReasons] = useState({})
  const checkedGood = rows.filter(row => (row.canReturnGood ?? row.condition === 'good') &&
    row.condition !== 'damaged' && !conditions[row.serialId])
  const needsReason = row => row.requiresMissingReason && conditions[row.serialId] === 'missing' || row.condition !== 'damaged' && conditions[row.serialId] === 'damaged'
  return <ManagementDialog title="Xác nhận đã về trụ sở" closeLabel="Đóng" onClose={close} closeDisabled={pending}>
    <form className="management-form" onSubmit={event => {
      event.preventDefault()
      save(rows.map(row => ({ serialId: row.serialId, condition: conditions[row.serialId], reason: needsReason(row) ? reasons[row.serialId]?.trim() : undefined })))
    }}>
      <p>Nhiệm vụ #{job.id}{job.farmName && ' · ' + job.farmName}</p>
      <dl className="farm-detail-grid" style={{ gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: '8px 16px' }}>
        <div><dt>Số sê-ri đã xuất cần đối soát</dt><dd>{rows.length + retained}</dd></div>
        <div><dt>Giữ tại nông trại</dt><dd>{retained}</dd></div>
        {Object.entries(stockReturnLabels).map(([key, label]) => <div key={key}><dt>{label}</dt>
          <dd>{rows.filter(row => conditions[row.serialId] === key).length}</dd></div>)}
      </dl>
      {rows.length ? <p>Chọn tình trạng thực tế của từng thiết bị khi về trụ sở.</p> : <p>Chuyến này không có thiết bị cần đối soát.</p>}
      {checkedGood.length > 1 && <button type="button" className={button} disabled={pending} onClick={() =>
        setConditions(previous => ({ ...previous, ...Object.fromEntries(checkedGood.map(row => [row.serialId, 'good'])) }))}>
        Tôi đã kiểm tra {checkedGood.length} thiết bị chưa chọn đủ điều kiện trả tốt
      </button>}
      {Object.keys(stockReturnLabels).map(key => {
        const candidates = rows.filter(row => row.condition === key)
        return candidates.length > 0 && <fieldset key={key}>
          <legend>{key === 'good' ? 'Dự phòng chưa sử dụng' : key === 'damaged' ? 'Thiết bị đã báo lỗi' : 'Thiết bị chính chưa lắp'}</legend>
          {candidates.map(row => <div key={row.serialId}><DeviceIdentifier label="Số sê-ri" value={row.serial} /><label>{row.name}
            <select disabled={pending} required value={conditions[row.serialId] ?? ''} onChange={event => setConditions(previous => ({
              ...previous, [row.serialId]: event.target.value,
            }))}>
              <option value="">Xác nhận tình trạng</option>
              {(row.canReturnGood ?? key === 'good') && <option value="good">{stockReturnLabels.good}</option>}
              <option value="damaged">{stockReturnLabels.damaged}</option>
              <option value="missing">{stockReturnLabels.missing}</option>
            </select>
          </label>
          {needsReason(row) && <label>{conditions[row.serialId] === 'missing' ? 'Lý do chưa thu hồi hoặc thất lạc' : 'Nguyên nhân hỏng'}<textarea disabled={pending} required maxLength={900} value={reasons[row.serialId] ?? ''}
            onChange={event => setReasons(previous => ({ ...previous, [row.serialId]: event.target.value }))} /></label>}
          </div>)}
        </fieldset>
      })}
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        <button type="button" className={button} onClick={close} disabled={pending}>Hủy</button>
        <button className={primary} disabled={pending || rows.some(row => !conditions[row.serialId] || needsReason(row) && !reasons[row.serialId]?.trim())}>Xác nhận về và hoàn trả</button>
      </div>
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
