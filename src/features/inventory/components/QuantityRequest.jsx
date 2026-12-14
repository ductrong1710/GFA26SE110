import { useState } from 'react'
import { Alert, Button, Collapse, Table, Tabs, Tag } from 'antd'
import { api } from '../../../shared/api'
import { quantityRows, quantityError, stockScope } from '../utils/stockPreparation.js'

function MainEquipmentList({ lines }) {
  return <ul className="quantity-request-list">{lines.map(line => <li key={line.lineId}>
    <div><strong>{line.name}</strong><small>{line.sku || 'Chưa có SKU'}</small></div>
    <span>× {line.quantity}</span>
  </li>)}</ul>
}

export function QuantityRequest({ view, path, editable, onSaved, onRefresh, stockVerified }) {
  const [tab, setTab] = useState('main')
  const [entries, setEntries] = useState(() => Object.fromEntries((view.report?.spareQuantities ?? [])
    .map(item => [item.typeId, item])))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const rows = quantityRows(view, stockVerified)
  const validMain = view.requirements.length > 0 && view.requirements.every(line =>
    Number.isSafeInteger(line.typeId) && line.typeId > 0 && Number.isSafeInteger(line.quantity) && line.quantity > 0)
  const spares = rows.filter(row => entries[row.id]?.quantity > 0)
    .map(({ id }) => ({ typeId: id, quantity: entries[id].quantity, reason: entries[id].reason?.trim() || undefined }))
  const removedSelections = Object.keys(entries).some(id => entries[id].quantity > 0 && !rows.some(row => row.id === Number(id)))
  const invalidRows = rows.filter(row => quantityError(row, entries[row.id]))
  const missingReason = spares.some(spare => !spare.reason)
  const canSubmit = editable && !missingReason && validMain && spares.length <= 100 && !removedSelections && !invalidRows.length
  const mainTotal = rows.reduce((sum, row) => sum + row.main, 0)
  const spareTotal = spares.reduce((sum, item) => sum + item.quantity, 0)
  const groups = [...Map.groupBy(view.requirements, line => line.equipmentScope === 'FARM'
    ? 'farm' : 'zone-' + (line.zoneId ?? line.zoneName))]
  const farmLines = groups.find(([key]) => key === 'farm')?.[1]
  const zoneGroups = groups.filter(([key]) => key !== 'farm')
  const quantityStatus = view.report?.status.startsWith('Quantity') ? view.report.status
    : view.history?.find(item => item.status.startsWith('Quantity'))?.status
  const approvalLabel = {
    QuantityPending: 'Chờ Admin phê duyệt',
    QuantityReturned: 'Admin đã trả lại yêu cầu',
    QuantityApproved: 'Đã phê duyệt yêu cầu cấp phát',
  }[quantityStatus]
  const useHold = view.canUseConfirmedHold === true && !spares.length && editable
  const showSubmit = editable || (view.requiresQuantityApproval && (!quantityStatus || quantityStatus === 'QuantityReturned'))

  function updateEntry(id, fields) {
    setEntries(previous => ({ ...previous, [id]: { ...previous[id], ...fields } }))
  }

  async function submit(event) {
    event.preventDefault()
    if (tab !== 'summary' || busy || !canSubmit) return
    setBusy(true)
    setError('')
    try {
      const latest = await api.request(path)
      const latestRows = quantityRows(latest, true)
      if (!latest.canRequestQuantities || (useHold && !latest.canUseConfirmedHold) || latest.jobStatus !== view.jobStatus || latest.jobRevision !== view.jobRevision ||
          spares.some(spare => !latestRows.some(row => row.id === spare.typeId)) ||
          latestRows.some(row => quantityError(row, entries[row.id]))) {
        onRefresh(latest)
        setError(latest.quantityRequestBlockedReason || 'Nhiệm vụ hoặc tồn kho đã thay đổi. Kiểm tra lại yêu cầu trước khi gửi.')
        return
      }
      onSaved(await api.request(path + '/quantities', {
        method: 'POST', retry: false, body: { expectedRevision: view.jobRevision, spares, ...(useHold ? { useConfirmedHold: true } : {}) },
      }))
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  const mainTab = <>
    <div className="quantity-request-heading">
      <div><h3>Thiết bị cần lắp đặt</h3><p>Theo phương án khảo sát và đề xuất đã được phê duyệt.</p></div>
      {validMain && <Tag>{mainTotal} thiết bị</Tag>}
    </div>
    {farmLines && <section className="quantity-request-group">
      <h4>Dùng chung toàn Farm</h4>
      <MainEquipmentList lines={farmLines} />
    </section>}
    {zoneGroups.length === 1 && <section className="quantity-request-group">
      <h4>{stockScope(zoneGroups[0][1][0])}</h4>
      <MainEquipmentList lines={zoneGroups[0][1]} />
    </section>}
    {zoneGroups.length > 1 && <Collapse size="small" defaultActiveKey={[zoneGroups[0][0]]}
      items={zoneGroups.map(([key, lines]) => ({
        key, label: stockScope(lines[0]), children: <MainEquipmentList lines={lines} />,
      }))} />}
    {validMain && <p className="quantity-request-muted">Số lượng lắp chính được lấy từ phương án đã duyệt.</p>}
  </>

  const sparesTab = <>
    <div className="quantity-request-heading">
      <div><h3>Đề xuất thiết bị dự phòng</h3><p>Chọn số lượng dự phòng dựa trên tồn kho khả dụng.</p></div>
    </div>
    <div className="quantity-request-spares">
      <div className="quantity-request-spare-grid quantity-request-spare-header">
        <span>Thiết bị</span><span>Lắp chính</span><span>Kho khả dụng</span>
        <span>Dự phòng tối đa</span><span>Số lượng đề nghị</span>
      </div>
      <ul className="quantity-request-list quantity-request-spare-list">
      {rows.map(row => {
        const entry = entries[row.id]
        const quantity = entry?.quantity ?? 0
        const overLimit = row.maximum != null && quantity > row.maximum
        return <li key={row.id}>
          <div className="quantity-request-spare-grid">
            <div><strong>{row.name}</strong><small>{[...new Set(row.lines.map(stockScope))].join(' · ')} · {row.sku || 'Chưa có SKU'}</small></div>
            <div><small>Lắp chính</small>{row.main}</div>
            <div><small>Kho khả dụng</small>{row.available == null ? <span>Chưa xác định</span>
              : row.available > 0 ? <Tag color="green">Còn {row.available}</Tag> : <span>Không còn dự phòng</span>}</div>
            <div><small>Dự phòng tối đa</small>{row.maximum == null ? '—' : <Tag color={row.maximum > 0 ? 'green' : undefined}>Tối đa {row.maximum}</Tag>}</div>
            <div>
              <small>Số lượng đề nghị</small>
              {editable ? <div className="quantity-request-stepper" role="group" aria-label={'Số lượng đề nghị cho ' + row.name}>
                <Button htmlType="button" shape="round" aria-label={'Giảm số lượng ' + row.name}
                  disabled={busy || quantity === 0}
                  onClick={() => updateEntry(row.id, { quantity: quantity - 1 })}>−</Button>
                <output aria-live="polite">{quantity}</output>
                <Button htmlType="button" shape="round" aria-label={'Tăng số lượng ' + row.name}
                  disabled={busy || row.maximum == null || quantity >= row.maximum}
                  onClick={() => updateEntry(row.id, { quantity: quantity + 1 })}>+</Button>
              </div> : quantity}
            </div>
          </div>
          {quantity > 0 && <label>Lý do dự phòng · {row.name}
            <textarea maxLength={1000} disabled={!editable || busy} value={entry.reason ?? ''}
              onChange={event => updateEntry(row.id, { reason: event.target.value })} />
          </label>}
          {editable && overLimit && <Alert type="warning" showIcon title={quantityError(row, entry)}
            action={row.maximum === 0 && <Button htmlType="button" size="small" disabled={busy}
              onClick={() => updateEntry(row.id, { quantity: 0 })}>Đặt về 0</Button>} />}
        </li>
      })}
      </ul>
    </div>
    {editable && removedSelections && <Alert type="warning" showIcon title="Một SKU đã rời khỏi yêu cầu."
      action={<Button htmlType="button" disabled={busy} onClick={() => setEntries(previous =>
        Object.fromEntries(rows.filter(row => previous[row.id]).map(row => [row.id, previous[row.id]])))}>
        Bỏ lựa chọn của SKU đó
      </Button>} />}
  </>

  const summaryTab = <>
    <div className="quantity-request-heading">
      <h3>Tổng hợp yêu cầu cấp phát</h3><Tag>{mainTotal + spareTotal} thiết bị</Tag>
    </div>
    <Table className="quantity-request-summary-table" size="small" rowKey="id" dataSource={rows} pagination={false} tableLayout="fixed"
      locale={{ emptyText: 'Chưa có thiết bị trong yêu cầu.' }} columns={[
        { title: 'Thiết bị', key: 'name', render: (_, row) => <div>
          <strong>{row.name}</strong><small>{row.sku || 'Chưa có SKU'}</small>
        </div> },
        { title: 'Lắp chính', dataIndex: 'main', align: 'right', width: '18%' },
        { title: 'Dự phòng', key: 'spare', align: 'right', width: '18%', render: (_, row) => entries[row.id]?.quantity ?? 0 },
        { title: 'Tổng', key: 'total', align: 'right', width: '14%', render: (_, row) => row.main + (entries[row.id]?.quantity ?? 0) },
      ]} />
    <dl className="quantity-request-totals">
      <div><dt>Thiết bị lắp chính</dt><dd>{mainTotal}</dd></div>
      <div><dt>Thiết bị dự phòng</dt><dd>{spareTotal}</dd></div>
      <div><dt>Tổng yêu cầu cấp phát</dt><dd>{mainTotal + spareTotal}</dd></div>
    </dl>
    {editable && invalidRows.length > 0 && <Alert type="warning" showIcon
      title={invalidRows[0].name + ' · ' + quantityError(invalidRows[0], entries[invalidRows[0].id])}
      action={<Button size="small" htmlType="button" onClick={() => setTab('spares')}>Xem dự phòng</Button>} />}
    {editable && removedSelections && <Alert type="warning" title="Kiểm tra SKU đã rời khỏi yêu cầu ở tab Thiết bị dự phòng." />}
    {editable && spares.length > 100 && <Alert type="warning" title="Mỗi yêu cầu được đề nghị tối đa 100 SKU dự phòng." />}
    {showSubmit && !editable && <Alert type="warning" showIcon title={!stockVerified ? 'Chưa xác định tồn kho.'
      : view.quantityRequestBlockedReason || 'Backend chưa xác nhận nhiệm vụ có thể gửi yêu cầu số lượng.'} />}
    {editable && missingReason && <Alert type="warning" title="Nhập lý do cho từng SKU dự phòng trước khi gửi."
      action={<Button htmlType="button" onClick={() => setTab('spares')}>Bổ sung lý do</Button>} />}
    {useHold && <p>Thiết bị chính đã được giữ theo phương án. Admin xác nhận bàn giao sau khi bạn chọn serial.</p>}
    {showSubmit && <div className="quantity-request-actions">
      <Button type="primary" htmlType="submit" loading={busy} disabled={!canSubmit}>
        {useHold ? 'Nhận thiết bị theo phương án' : 'Gửi yêu cầu Admin duyệt'}
      </Button>
    </div>}
  </>

  return <form onSubmit={submit} className="quantity-request">
    <header><span>Công việc #{view.jobId} · {view.farmName}</span>{approvalLabel &&
      <Tag color={quantityStatus === 'QuantityApproved' ? 'green' : undefined}>{view.authorizedHoldId ? 'Tự cấp theo lượt giữ #' + view.authorizedHoldId : approvalLabel}</Tag>}</header>
    {quantityStatus === 'QuantityReturned' && view.report?.reviewReason &&
      <Alert type="warning" showIcon title={view.report.reviewReason} />}
    {view.report?.status === 'QuantityApproved' &&
      <Alert type="success" title="Số lượng đã duyệt. Kiểm tra điều kiện nhận hàng và chọn serial trong phần Chuẩn bị thiết bị." />}
    {!validMain && <Alert type="warning" showIcon title="Thiếu dữ liệu thiết bị lắp chính hợp lệ." />}
    {error && <Alert type="error" showIcon title={error} />}
    <Tabs activeKey={tab} onChange={setTab} destroyOnHidden items={[
      { key: 'main', label: 'Thiết bị lắp chính', children: mainTab },
      { key: 'spares', label: 'Thiết bị dự phòng', children: sparesTab },
      { key: 'summary', label: 'Tổng hợp yêu cầu', children: summaryTab },
    ]} />
  </form>
}
