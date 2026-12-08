import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

const reportableContractsPath = '/api/device-incidents/reportable-contracts'
const equipmentStatus = {
  ONLINE: 'Đang kết nối',
  OFFLINE: 'Mất kết nối',
  READY: 'Sẵn sàng',
  FAULTY: 'Đang lỗi',
  WAITING_REPAIR: 'Chờ sửa chữa',
}

function belongsToMission(device, mission) {
  return device.farmId === mission.farm.id && (
    (device.uavId && device.uavId === mission.uav?.id) ||
    (device.gatewayId && device.gatewayId === mission.gateway?.id) ||
    (device.sensorNodeId && mission.targets?.some(target => target.sensorNodeId === device.sensorNodeId))
  )
}

function detailError(error, message) {
  if (!error) return null
  return { message: error.status === 403 ? 'Bạn không có quyền báo sự cố theo hợp đồng này.' : message }
}

function deviceLabel(device) {
  if (device.kind === 'LEGACY') return [device.serial, device.name, device.installationLocation].filter(Boolean).join(' · ')
  const location = device.zoneId ? `Khu vực ${device.zoneName}` : `Cấp nông trại ${device.farmName}`
  return [device.name, device.serial, device.sku, location].filter(Boolean).join(' · ')
}

function IncidentForm({ onSaved }) {
  const [params] = useSearchParams()
  const [page, setPage] = useState(1)
  const [contractId, setContractId] = useState('')
  const [deviceId, setDeviceId] = useState('')
  const [description, setDescription] = useState('')
  const [images, setImages] = useState([])
  const [reading, setReading] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const missionId = Number(params.get('missionId'))
  const validMissionId = Number.isSafeInteger(missionId) && missionId > 0
  const mission = useApiQuery(`incident-mission:${missionId}`, signal => api.request(`/api/missions/${missionId}`, { signal }), params.has('missionId') && validMissionId)
  const contracts = useApiQuery(`incident-rentals:${page}`, signal => api.request(reportableContractsPath, { query: { page }, signal }))
  const contract = useApiQuery(`incident-rental:${contractId}`, signal => api.request(`${reportableContractsPath}/${contractId}/devices`, { signal }), Boolean(contractId))
  const devices = contract.data?.devices ?? []
  const matchingMissionDevices = mission.data ? devices.filter(device => belongsToMission(device, mission.data)) : devices
  const selectedDevice = matchingMissionDevices.find(device => device.id === Number(deviceId)) ||
    (mission.data && matchingMissionDevices.length === 1 ? matchingMissionDevices[0] : null)
  function changeContract(value) {
    setContractId(value); setDeviceId(''); setError('')
  }
  async function submit(event) {
    event.preventDefault()
    if (pending || reading) return
    setError('')
    if (!selectedDevice || !description.trim()) { setError('Hãy chọn thiết bị và mô tả sự cố.'); return }
    const equipment = contract.data.electronicRentalId
      ? { rentalContractId: Number(contractId), stockSerialId: selectedDevice.id }
      : { rentalDeviceAssignmentId: selectedDevice.id }
    const body = { ...equipment, description: description.trim(), images }
    if (params.has('missionId')) {
      if (!validMissionId || !mission.data) { setError('Hãy mở lại báo cáo từ nhiệm vụ cần liên kết.'); return }
      body.missionId = missionId
    }
    setPending(true)
    try {
      onSaved(await api.request('/api/device-incidents', { method: 'POST', toast: false, body }))
      setDescription(''); setImages([])
    } catch (cause) {
      setError(detailError(cause, [400, 409, 422].includes(cause.status)
        ? 'Không thể gửi báo cáo với thiết bị đã chọn. Vui lòng kiểm tra hợp đồng, thiết bị và nội dung báo cáo.'
        : 'Không thể gửi báo cáo sự cố. Vui lòng thử lại.').message)
    } finally { setPending(false) }
  }
  return <SectionCard title="Báo sự cố thiết bị">
    <ApiState vietnamese loading={contracts.loading} error={detailError(contracts.error, 'Không tải được danh sách hợp đồng.')} reload={contracts.reload} />
    <form className="management-form" onSubmit={submit} aria-label="Báo sự cố thiết bị">
      {error && <p role="alert">{error}</p>}
      <fieldset disabled={pending || reading} className="management-form"><legend>Chi tiết sự cố</legend>
        {params.has('missionId') && <><ApiState vietnamese loading={mission.loading} error={mission.error && { message: 'Không tải được nhiệm vụ liên kết.' }} reload={mission.reload} />
          {!validMissionId && <p role="alert">Nhiệm vụ liên kết không hợp lệ.</p>}
          {mission.data && <p>Nhiệm vụ bay liên kết #{mission.data.id}: {mission.data.name}. Chọn thiết bị gặp sự cố trong hợp đồng thuê tương ứng.</p>}</>}
        <label>Hợp đồng thuê<select required value={contractId} disabled={contracts.loading || !!contracts.error} onChange={event => changeContract(event.target.value)}>
          <option value="">Chọn hợp đồng thuê</option>
          {(contracts.data?.items ?? []).map(row => <option key={row.id} value={row.id}>{row.electronicRentalId ? 'Hợp đồng điện tử' : 'Hợp đồng'} #{row.id} · {row.farmName}</option>)}
        </select></label>
        <div className="management-row-actions"><button type="button" disabled={page === 1 || contracts.loading} onClick={() => { setPage(page - 1); changeContract('') }}>Danh sách hợp đồng trước</button>
          <span>Trang hợp đồng {page}</span><button type="button" disabled={contracts.loading || page >= (contracts.data?.pagination.totalPages ?? 0)} onClick={() => { setPage(page + 1); changeContract('') }}>Danh sách hợp đồng tiếp theo</button></div>
        {contracts.data && !contracts.data.items.length && <p>Không có hợp đồng đủ điều kiện báo sự cố.</p>}
        <ApiState vietnamese loading={contract.loading} error={detailError(contract.error, 'Không tải được danh sách thiết bị của hợp đồng.')} reload={contract.reload} />
        <label>Thiết bị được gán<select required value={selectedDevice?.id ?? ''} disabled={!contract.data || contract.loading || !!contract.error} onChange={event => { setDeviceId(event.target.value); setError('') }}>
          <option value="">Chọn thiết bị đã được gán</option>
          {matchingMissionDevices.map(device => <option key={device.id} value={device.id}>{deviceLabel(device)}</option>)}
        </select></label>
        {contract.data && !matchingMissionDevices.length && <p>{mission.data ? 'Không có thiết bị liên kết với nhiệm vụ trong hợp đồng này.' : 'Hợp đồng này không có thiết bị đủ điều kiện báo sự cố.'}</p>}
        {contract.data?.electronicRentalId && selectedDevice && <dl style={{ overflowWrap: 'anywhere' }}>
          <dt>Thiết bị đã chọn</dt><dd>{selectedDevice.name}</dd>
          <dt>Số sê-ri</dt><dd>{selectedDevice.serial}</dd>
          {selectedDevice.sku && <><dt>SKU</dt><dd>{selectedDevice.sku}</dd></>}
          <dt>Vị trí</dt><dd>{selectedDevice.farmName} · {selectedDevice.zoneName || 'Cấp nông trại'}</dd>
          {selectedDevice.status && <><dt>Trạng thái</dt><dd>{equipmentStatus[selectedDevice.status] ?? 'Không xác định'}</dd></>}
        </dl>}
        <label>Mô tả sự cố<textarea required maxLength={4000} rows={4} value={description} onChange={event => setDescription(event.target.value)} /></label>
        <EvidenceImages images={images} onChange={setImages} onBusyChange={setReading} />
        <button type="submit" disabled={pending || reading || !selectedDevice || contract.loading || !!contract.error || (params.has('missionId') && !mission.data)}>Gửi báo cáo sự cố</button>
      </fieldset>
    </form>
  </SectionCard>
}

export default function DeviceIncidentsPage() {
  const { can } = useAuth()
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`device-incidents:${page}`, signal => api.request('/api/device-incidents', { query: { page }, signal }))
  async function open(id) {
    setPending(true); setError(''); setSelected(null)
    try { setSelected(await api.request(`/api/device-incidents/${id}`)) }
    catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  return <><PageHeader title="Sự cố thiết bị" description="Báo sự cố của thiết bị được gán và xem minh chứng đã ghi nhận." />
    {can(P.INCIDENTS_CREATE) && <IncidentForm onSaved={incident => { setSelected(incident); setNotice('Đã gửi báo cáo sự cố.'); query.reload() }} />}
    {notice && <p role="status">{notice}</p>}{error && <p role="alert">{error}</p>}{pending && <p role="status">Đang tải sự cố…</p>}
    {selected && <SectionCard title={`Sự cố thiết bị #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Thiết bị</dt><dd>{selected.deviceCode}</dd><dt>Nông trại</dt><dd>#{selected.farmId}</dd>
        <dt>Người báo cáo</dt><dd>Người dùng #{selected.reporterId}</dd><dt>Thời điểm báo cáo</dt><dd>{displayTime(selected.reportedAt)}</dd></dl>
      {selected.installedDevice && <p>{selected.installedDevice.name} · {selected.installedDevice.sku} · {selected.installedDevice.serial} · {selected.installedDevice.farmName}
        {' · '}{selected.installedDevice.zoneName || 'Cấp nông trại'} · Hợp đồng #{selected.installedDevice.rentalContractId}</p>}
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p>
      {selected.missionId != null && <p><Link to={`/app/missions/${selected.missionId}`}>Nhiệm vụ bay liên kết #{selected.missionId}</Link></p>}
      <EvidenceImages images={selected.images} />
      {selected.serviceJobId && <Link to={`/app/service-jobs?jobId=${selected.serviceJobId}`}>Xem công việc dịch vụ #{selected.serviceJobId}</Link>}
      {can(P.SERVICE_JOBS_MANAGE) && selected.status === 'OPEN' && !selected.serviceJobId && <ServiceJobAssignmentForm key={selected.id} incidentId={selected.id}
        onSaved={job => {
          setSelected({ ...selected, serviceJobId: job.id })
          setNotice(`Đã tạo công việc dịch vụ #${job.id}.`)
        }} />}
    </SectionCard>}
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Sự cố thiết bị" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Sự cố' }, { key: 'farmId', header: 'Nông trại' }, { key: 'deviceCode', header: 'Thiết bị' },
      { key: 'description', header: 'Mô tả' }, { key: 'reportedAt', header: 'Thời điểm báo cáo', render: displayTime },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở sự cố #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang danh sách sự cố" />} />
  </>
}
