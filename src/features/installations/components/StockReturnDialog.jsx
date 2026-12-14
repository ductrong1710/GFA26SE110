import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { button, primary, stockReturnLabels } from '../constants/fieldWork.js'

export function StockReturnDialog({ rows, retained, job, pending, error, save, close }) {
  const [conditions, setConditions] = useState({})
  const [reasons, setReasons] = useState({})
  const checkedGood = rows.filter(row => (row.canReturnGood ?? row.condition === 'good') &&
    row.condition !== 'damaged' && !conditions[row.serialId])
  const needsReason = row => row.condition !== 'damaged' && conditions[row.serialId] === 'damaged'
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
          <legend>{key === 'good' ? 'Spare chưa sử dụng' : key === 'damaged' ? 'Thiết bị đã báo lỗi' : 'Thiết bị chính chưa lắp'}</legend>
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
          {needsReason(row) && <label>Nguyên nhân hỏng<textarea disabled={pending} required maxLength={900} value={reasons[row.serialId] ?? ''}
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
