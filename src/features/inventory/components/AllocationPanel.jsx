import { useState } from 'react'
import { Link } from 'react-router-dom'
import { Alert, Button, Checkbox, ConfigProvider, Dropdown, Table } from 'antd'
import { DataTable } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import CatalogProductImage from './CatalogProductImage'
import { StockReportHistory } from './StockReportDetails'
import { allocationSummary } from '../utils/stockPreparation'
import Icon from '../../../shared/components/Icon'
import '../styles/allocation.css'

const primary = 'app-ui-button app-ui-button--primary'
const scope = line => line.equipmentScope === 'FARM' ? 'Toàn nông trại' : line.zoneName || 'Chưa có tên khu vực'

function SpareControl({ row, onChange, disabled }) {
  const name = row.sku || row.name
  return <div className="allocation-counter">
    <button type="button" aria-label={'Giảm dự phòng ' + name} disabled={disabled || row.spare <= 0}
      onClick={() => onChange(row.id, row.spare - 1)}>−</button>
    <input aria-label={'Dự phòng ' + name} inputMode="numeric" value={row.input}
      disabled={disabled} aria-invalid={row.invalid} onFocus={event => event.target.select()}
      onBlur={() => { if (row.input === '') onChange(row.id, 0) }}
      onChange={event => onChange(row.id, event.target.value)} />
    <button type="button" aria-label={'Tăng dự phòng ' + name} disabled={disabled || row.spare >= 1000}
      onClick={() => onChange(row.id, row.spare + 1)}>+</button>
  </div>
}

const serialPageSize = 10
const roleLabels = new Map([
  ['SENSOR', 'Cảm biến'], ['SENSOR_GATEWAY', 'Cảm biến Gateway'],
  ['UAV', 'UAV'], ['UAV_GATEWAY', 'UAV Gateway'],
])

function equipmentRole(row) {
  const role = row?.type?.deploymentRole
  if (roleLabels.has(role)) return role
  // Stock preparation groups both main and spare units under the same product.
  const label = [row?.name, row?.sku].join(' ')
  const gateway = /gateway|\bgw\b|bộ thu|bộ kết nối/i.test(label.replaceAll('_', ' '))
  const uav = row?.lines.some(line => line.equipmentScope === 'FARM') || /uav|máy bay|thiết bị bay|raspberry/i.test(label)
  if (uav) return gateway || /raspberry/i.test(label) ? 'UAV_GATEWAY' : 'UAV'
  return gateway ? 'SENSOR_GATEWAY' : 'SENSOR'
}

function AllocatedDevices({ view, entries, rows }) {
  const [search, setSearch] = useState('')
  const [selected, setRole] = useState('all')
  const byType = new Map(rows.map(row => [row.id, row]))
  const byLine = new Map(view.requirements.map(line => [line.lineId, line]))
  const devices = entries.flatMap(entry => {
    const line = byLine.get(entry.proposalLineId)
    const type = byType.get(entry.typeId)
    const deploymentRole = equipmentRole(type)
    const spare = entry.proposalLineId == null
    return entry.serials.map(serial => ({
      role: deploymentRole, serial, name: type?.name || 'Chưa có tên thiết bị', sku: type?.sku,
      kind: spare ? 'spare' : 'main', location: spare ? '—' : line ? scope(line) : 'Chưa rõ phạm vi',
    }))
  })
  const query = search.trim().toLocaleLowerCase('vi')
  const visible = devices.filter(device => (selected === 'all' || device.role === selected) &&
    [device.name, device.sku, device.serial, device.location].some(value => value?.toLocaleLowerCase('vi').includes(query)))
  const title = view.receivedAt ? 'Thiết bị đã nhận' : 'Thiết bị được cấp'
  return <section className="allocation-serials">
    <div className="serial-toolbar">
      <h3>{title} · {devices.length} thiết bị</h3>
      <div className="serial-controls">
        <input type="search" aria-label="Tìm thiết bị đã cấp" placeholder="Tìm tên, SKU, mã serial, khu vực"
          value={search} onChange={event => setSearch(event.target.value)} />
        <Dropdown trigger={['click']} placement="bottomRight" menu={{
          selectable: true, selectedKeys: [selected],
          onClick: ({ key }) => setRole(key),
          items: [{ key: 'all', label: 'Tất cả' }, ...Array.from(roleLabels)
            .map(([key, label]) => ({ key, label }))],
        }}>
          <button type="button" className="serial-filter" aria-label="Lọc theo loại thiết bị"
            aria-haspopup="menu" data-filtered={selected !== 'all'}>
            <Icon name="listFilter" size={18} /><span>{roleLabels.get(selected) ?? 'Loại thiết bị'}</span>
          </button>
        </Dropdown>
      </div>
    </div>
    <DataTable vietnamese key={selected + ':' + query} rowKey="serial" caption={title} rows={visible}
      clientPageSize={serialPageSize}
      emptyState={<p>Không tìm thấy thiết bị phù hợp.</p>}
      columns={[
        { key: 'name', header: 'Thiết bị', render: (name, row) => <><strong>{name}</strong><small>{row.sku}</small></> },
        { key: 'serial', header: 'Mã serial', render: code => <code>{code}</code> },
        { key: 'kind', header: 'Phân loại', render: kind => <span className={'serial-kind ' + kind}>{kind === 'main' ? 'Chính' : 'Dự phòng'}</span> },
        { key: 'location', header: 'Phạm vi' },
      ]} />
  </section>
}

export function AllocationTable({ view, summary = allocationSummary(view), amounts, setAmount, disabled, admin, invalidIds = [], showSerials = true }) {
  const { rows, main, spare, total, missing, unknown } = summary
  const entries = view.report?.entries ?? []
  const pending = Boolean(setAmount) || (!entries.length && !['Discarded', 'Approved'].includes(view.report?.status))
  const number = (title, dataIndex, width = 76) => ({ title, dataIndex, width, align: 'center',
    render: n => n ?? '—' })
  return <div className="allocation-data">
    <Table size="small" tableLayout="fixed" pagination={false} rowKey="id" dataSource={rows}
      locale={{ emptyText: 'Chưa có thiết bị trong phương án.' }} scroll={{ x: setAmount ? 808 : 764 }} columns={[
      { title: 'Thiết bị và phạm vi', key: 'device', render: (_, row) => <div className="allocation-device">
        <div className="allocation-photo"><Icon name="image" size={21} />
          {row.type && <CatalogProductImage product={row.type}
            imagePath={'/api/installation-jobs/' + view.jobId + '/stock-preparation/types/' + row.id + '/image'} />}
        </div>
        <div><strong>{row.name}</strong><small>{row.sku || 'Chưa có SKU'}</small>
          {row.lines.map(line => <span key={line.lineId}>{scope(line)} × {line.quantity}</span>)}</div>
      </div> },
      number('Chính', 'main'),
      { ...number('Dự phòng', 'spare', setAmount ? 136 : 92), render: (n, row) => setAmount
        ? <SpareControl row={{ ...row, input: amounts[row.id] ?? 0, invalid: invalidIds.includes(row.id) }} onChange={setAmount} disabled={disabled} /> : n },
      { ...number('Tổng', 'total'), render: n => <strong>{n}</strong> },
      ...(pending ? [
        { ...number('Đã giữ', 'held'), render: (_, row) => row.type?.heldForJob ?? '—' },
        number('Khả dụng bổ sung', 'available', 102),
        { ...number('Thiếu', 'missing'), render: n => n > 0 ? <strong className="allocation-short">{n}</strong> : n ?? '—' },
      ] : []),
    ]} />
    <dl className="allocation-summary" aria-live="polite">
      <div><dt>Thiết bị chính</dt><dd>{main}</dd></div>
      <div><dt>Thiết bị dự phòng</dt><dd>{spare}</dd></div>
      <div><dt>Tổng yêu cầu</dt><dd>{total}</dd></div>
    </dl>
    {pending && (missing > 0
      ? <Alert type="error" showIcon title={'Kho thiếu ' + missing + ' thiết bị. Cần bổ sung hoặc điều chỉnh yêu cầu trước khi duyệt.'} />
      : unknown ? <Alert type="warning" showIcon title="Chưa xác định đủ số liệu tồn kho." />
      : admin && view.report?.status === 'AllocationPending' && <Alert type="success" showIcon title="Kho đủ số lượng thiết bị để cấp phát." />)}
    {showSerials && !setAmount && entries.length > 0 && <AllocatedDevices key={view.report.id} {...{ view, entries, rows }} />}
  </div>
}

export default function AllocationPanel({ view, path, onSaved, offline, section }) {
  const [amounts, setAmounts] = useState(() => view.report?.status === 'AllocationRejected'
    ? Object.fromEntries((view.report.spareQuantities ?? []).map(item => [item.typeId, item.quantity])) : {})
  const [invalidIds, setInvalidIds] = useState([])
  function changeAmount(id, value) {
    const valid = /^\d*$/.test(value) && Number(value) <= 1000
    setInvalidIds(old => valid ? old.filter(key => key !== id) : [...new Set([...old, id])])
    if (valid) setAmounts(old => ({ ...old, [id]: value === '' ? '' : Number(value) }))
  }
  const [checked, setChecked] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const { report } = view
  const editing = view.canRequestQuantities === true && !['AllocationPending', 'Allocated', 'Approved', 'PickupBlocked'].includes(report?.status)
  const summary = allocationSummary(view, editing ? amounts : undefined)
  const spares = view.types.map(t => ({ typeId: t.id, quantity: Number(amounts[t.id] || 0) }))
  const invalid = invalidIds.length > 0 || spares.some(s => !Number.isSafeInteger(s.quantity) || s.quantity < 0 || s.quantity > 1000)
  const disabled = busy || offline
  async function send(route, data) {
    if (disabled || (route === '/quantities' && (invalid || !summary.total || summary.total > 1000))) return
    setBusy(true)
    setError('')
    try {
      const result = await api.request(path + route, { method: 'POST', retry: false,
        body: { expectedRevision: view.jobRevision, ...data } })
      onSaved(result)
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }
  const pickup = ['Allocated', 'PickupBlocked', 'Approved'].includes(report?.status)
  if (section === 'review') return <div className="allocation-panel">
    <Alert showIcon type={pickup ? 'success' : report?.reviewReason ? 'warning' : 'info'}
      title={pickup ? 'Admin đã duyệt cấp phát' : report?.status === 'AllocationPending' ? 'Đang chờ Admin duyệt'
        : report?.status === 'AllocationRejected' ? 'Admin đã từ chối yêu cầu' : report?.status === 'Discarded' ? 'Yêu cầu đã hủy' : 'Chưa gửi yêu cầu cấp phát'}
      description={report?.reviewReason} />
    {report && <dl className="allocation-meta">
      <div><dt>Yêu cầu</dt><dd>#{report.id}</dd></div>
      {report.submittedAt && <div><dt>Thời điểm gửi</dt><dd>{time(report.submittedAt)}</dd></div>}
      {report.reviewedBy && <div><dt>Người xử lý</dt><dd>{report.reviewedBy}</dd></div>}
      {report.reviewedAt && <div><dt>Thời điểm xử lý</dt><dd>{time(report.reviewedAt)}</dd></div>}
    </dl>}
    {view.history?.length > 0 && <StockReportHistory history={view.history} />}
  </div>
  if (section === 'pickup' && !pickup) return <Alert type="info" showIcon
    title="Danh sách thiết bị sẽ hiển thị sau khi Admin duyệt cấp phát." />
  const receiving = section === 'pickup' || (!section && pickup)
  return <div className="allocation-panel">
    {receiving ? <AllocatedDevices view={view} entries={report.entries} rows={summary.rows} /> : <>
      {report?.reviewReason && <Alert type="warning" showIcon title={report.reviewReason} />}
      {editing && <p className="allocation-guide"><Icon name="info" size={17} />
        {view.supplement ? 'Thiết bị chính được lấy từ phạm vi bổ sung đã duyệt. Chỉ nhập số lượng dự phòng nếu cần.'
          : 'Thiết bị chính được lấy tự động từ phương án thuê đã duyệt. Kỹ thuật viên chỉ cần nhập số lượng thiết bị dự phòng nếu cần.'}</p>}
      <AllocationTable view={view} summary={summary} amounts={amounts} disabled={disabled} invalidIds={invalidIds}
        showSerials={false} setAmount={editing ? changeAmount : undefined} />
      {editing && <>
        {invalid && <p role="alert">Nhập lại số nguyên từ 0 đến 1.000 cho {summary.rows.filter(row => invalidIds.includes(row.id)).map(row => row.sku || row.name).join(', ')}.</p>}
        {summary.total > 1000 && <p role="alert">Mỗi yêu cầu được cấp tối đa 1.000 thiết bị.</p>}
        <div className="allocation-actions">
          <Button type="primary" loading={busy} icon={<Icon name="send" size={16} />} iconPlacement="end"
            disabled={disabled || invalid || !summary.total || summary.total > 1000}
            onClick={() => send('/quantities', { spares })}>Gửi yêu cầu cấp phát</Button>
        </div>
      </>}
      {!editing && !report && !view.automaticAllocation && <p>{view.quantityRequestBlockedReason}</p>}
    </>}
    {receiving && <>
      {view.serialEntryOpensAt && report?.status === 'PickupBlocked' && <p>Giờ nhận dự kiến {time(view.serialEntryOpensAt)}</p>}
      {view.pickupIssue && <Alert type="warning" title={<span className="pickup-issues">{view.pickupIssue}</span>} />}
      {view.receivedAt && <Alert type="success" title={'Đã nhận thiết bị lúc ' + time(view.receivedAt) +
        (view.jobStatus === 'READY_TO_TRAVEL' ? ' · Đã xuất kho. Kiểm tra lịch công tác trước khi khởi hành.' : '')} />}
      {report?.status === 'Allocated' && <>
        <div>Cần nhận <strong>{summary.total} thiết bị</strong>{view.serialEntryOpensAt && <> · Giờ nhận dự kiến <strong>{time(view.serialEntryOpensAt)}</strong></>}. Với cảm biến không có tem, đối chiếu loại, số lượng và tình trạng.</div>
        {!view.canReceiveEquipment && !view.automaticAllocation && <Alert type="info" title={view.equipmentPickupBlockedReason} />}
        <ConfigProvider theme={{ token: { colorPrimary: '#176346', colorPrimaryHover: '#114b35' } }}>
          <Checkbox checked={checked} disabled={disabled || !view.canReceiveEquipment}
            onChange={e => setChecked(e.target.checked)}>Tôi đã nhận đủ thiết bị đúng loại và tình trạng.</Checkbox>
        </ConfigProvider>
        <button className={primary} disabled={disabled || !view.canReceiveEquipment || !checked}
          onClick={() => send('/receive', { reportId: report.id, receivedInFull: true })}>Xác nhận đã nhận thiết bị</button>
        {!disabled && <Link className="app-ui-button pickup-report-link"
          to={'/app/installation-jobs/' + view.jobId + '/stock-requests/' + report.id + '/discrepancy'}>Báo thiếu hoặc hỏng tại kho</Link>}
      </>}
    </>}
    {error && <p role="alert">{error}</p>}
  </div>
}
