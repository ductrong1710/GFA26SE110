import { displayStatus } from '../../utils/vietnamese.js'
import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime } from '../../utils/display'

function IncidentForm({ onSaved }) {
  const [params] = useSearchParams()
  const [page, setPage] = useState(1)
  const [unknown, setUnknown] = useState(false)
  const [farmId, setFarmId] = useState('')
  const [receipt, setReceipt] = useState(null)
  const [contractId, setContractId] = useState('')
  const [assignmentId, setAssignmentId] = useState('')
  const [description, setDescription] = useState('')
  const [images, setImages] = useState([])
  const [reading, setReading] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const missionId = Number(params.get('missionId'))
  const validMissionId = Number.isSafeInteger(missionId) && missionId > 0
  const mission = useApiQuery(`incident-mission:${missionId}`, signal => api.request(`/api/missions/${missionId}`, { signal }), params.has('missionId') && validMissionId)
  const farms = useApiQuery('incident-farms', signal => listAll('/api/farms', {}, signal), unknown)
  const contracts = useApiQuery(`incident-rentals:${page}`, signal => api.request('/api/rental-contracts', { query: { page }, signal }), !unknown)
  const contract = useApiQuery(`incident-rental:${contractId}`, signal => api.request(`/api/rental-contracts/${contractId}`, { signal }), !unknown && Boolean(contractId))
  const devices = contract.data?.status !== 'ENDED' ? (contract.data?.devices ?? []).filter(device => !device.returnedAt) : []
  const selectedDevice = assignmentId || devices.find(device => device.uavId && device.uavId === mission.data?.uav?.id)?.id || ''
  async function submit(event) {
    event.preventDefault()
    if (pending || reading || receipt) return
    setError('')
    const validSelection = unknown
      ? !farms.loading && !farms.error && farms.data?.some(farm => farm.id === Number(farmId))
      : !contract.loading && !contract.error && devices.some(device => device.id === Number(selectedDevice))
    if (!validSelection || !description.trim()) {
      setError(unknown ? "Chọn nông trại của bạn và mô tả sự cố." : "Chọn thiết bị được giao và mô tả sự cố.")
      return
    }
    const body = { ...(unknown ? { rentalDeviceAssignmentId: null, farmId: Number(farmId) } : { rentalDeviceAssignmentId: Number(selectedDevice) }), description: description.trim(), images }
    if (params.has('missionId')) {
      if (!validMissionId || !mission.data) { setError("Nhiệm vụ liên kết chưa khả dụng. Hãy mở lại báo cáo từ nhiệm vụ."); return }
      const device = devices.find(item => item.id === Number(selectedDevice))
      if (unknown ? Number(farmId) !== mission.data.farm.id : contract.data.farmId !== mission.data.farm.id || !((device.uavId && device.uavId === mission.data.uav?.id) || (device.gatewayId && device.gatewayId === mission.data.gateway?.id) || (device.sensorNodeId && mission.data.targets?.some(target => target.sensorNodeId === device.sensorNodeId)))) {
        setError("Chọn thiết bị thuộc nhiệm vụ liên kết."); return
      }
      body.missionId = missionId
    }
    setPending(true)
    try {
      const saved = await api.request('/api/device-incidents', { method: 'POST', toastMessage: "Đã báo sự cố thiết bị.", body })
      setReceipt(saved.id); onSaved(saved)
    } catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  if (receipt) return <SectionCard title="Đã gửi sự cố"><p role="status">Sự cố #{receipt} đã được ghi nhận. Theo dõi tiến độ bên dưới; tải lại trang không gửi lại sự cố.</p><button onClick={() => { setReceipt(null); setDescription(''); setImages([]); setAssignmentId(''); setContractId(''); setFarmId('') }}>Báo sự cố khác</button></SectionCard>
  return <SectionCard title="Báo sự cố thiết bị">
    <ApiState loading={contracts.loading} error={contracts.error} reload={contracts.reload} />
    <form className="management-form" onSubmit={submit} aria-label="Báo sự cố thiết bị">
      {error && <p role="alert">{error}</p>}
      <fieldset disabled={pending || reading} className="management-form"><legend>Chi tiết sự cố</legend>
        {params.has('missionId') && <><ApiState loading={mission.loading} error={mission.error} reload={mission.reload} />
          {!validMissionId && <p role="alert">Nhiệm vụ liên kết không hợp lệ.</p>}
          {mission.data && <p>Nhiệm vụ liên kết #{mission.data.id}: {mission.data.name}. Chọn thiết bị gặp sự cố trong hợp đồng thuê.</p>}</>}
        <label>Xác định thiết bị<select value={unknown ? 'UNKNOWN' : 'KNOWN'} onChange={e => { setUnknown(e.target.value === 'UNKNOWN'); setAssignmentId(''); setContractId(''); setFarmId('') }}><option value="KNOWN">Chọn thiết bị thuê</option><option value="UNKNOWN">Chưa xác định thiết bị</option></select></label>
        {unknown ? <><ApiState loading={farms.loading} error={farms.error} reload={farms.reload} /><label>Nông trại bị ảnh hưởng<select required value={farmId} disabled={farms.loading || !!farms.error} onChange={e => setFarmId(e.target.value)}><option value="">Chọn nông trại của bạn</option>{farms.data?.filter(farm => !mission.data || farm.id === mission.data.farm.id).map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}</select></label><p>Mô tả dấu hiệu và vị trí. Quản trị viên sẽ xác định thiết bị trước khi xếp lịch dịch vụ.</p></> : <>
        <label>Hợp đồng thuê<select required value={contractId} onChange={event => { setContractId(event.target.value); setAssignmentId('') }}>
          <option value="">Chọn hợp đồng thuê</option>
          {(contracts.data?.items ?? []).filter(row => row.status !== 'ENDED').map(row => <option key={row.id} value={row.id}>Hợp đồng #{row.id} · Nông trại #{row.farmId} · {displayStatus(row.status)}</option>)}
        </select></label>
        <div className="management-row-actions"><button type="button" disabled={page === 1 || contracts.loading} onClick={() => { setPage(page - 1); setContractId(''); setAssignmentId('') }}>Hợp đồng trước</button>
          <span>Trang hợp đồng {page}</span><button type="button" disabled={contracts.loading || page * 20 >= (contracts.data?.pagination.totalItems ?? 0)} onClick={() => { setPage(page + 1); setContractId(''); setAssignmentId('') }}>Hợp đồng tiếp theo</button></div>
        {contracts.data && !contracts.data.items.some(row => row.status !== 'ENDED') && <p>Trang này chưa có hợp đồng thuê phù hợp để báo lỗi.</p>}
        <ApiState loading={contract.loading} error={contract.error} reload={contract.reload} />
        <label>Thiết bị được giao<select required value={selectedDevice} disabled={!contract.data || contract.loading} onChange={event => setAssignmentId(event.target.value)}>
          <option value="">Chọn thiết bị được giao</option>
          {devices.map(device => <option key={device.id} value={device.id}>{device.code} · {device.name} · {device.installationLocation}</option>)}
        </select></label>
        {contract.data && !devices.length && <p>Hợp đồng không còn thiết bị chưa trả.</p>}
        </>}
        <label>Mô tả sự cố<textarea required maxLength={4000} rows={4} value={description} onChange={event => setDescription(event.target.value)} /></label>
        <EvidenceImages images={images} onChange={setImages} onBusyChange={setReading} />
        <button type="submit" disabled={pending || reading || (unknown ? !farmId || farms.loading || !!farms.error : !selectedDevice || contract.loading || !!contract.error) || (params.has('missionId') && !mission.data)}>Gửi báo cáo sự cố</button>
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
  return <><PageHeader title="Sự cố thiết bị" description="Báo lỗi thiết bị được giao và xem bằng chứng đã ghi nhận." />
    {can(P.INCIDENTS_CREATE) && <IncidentForm onSaved={incident => { setSelected(incident); setNotice("Đã báo sự cố."); query.reload() }} />}
    {notice && <p role="status">{notice}</p>}{error && <p role="alert">{error}</p>}{pending && <p role="status">Đang tải sự cố…</p>}
    {selected && <SectionCard title={`Sự cố thiết bị #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Thiết bị</dt><dd>{selected.rentalDeviceAssignmentId ? selected.deviceCode : "Chưa xác định"}</dd><dt>Nông trại</dt><dd>#{selected.farmId}</dd>
        <dt>Người báo cáo</dt><dd>Người dùng #{selected.reporterId}</dd><dt>Thời điểm báo cáo</dt><dd>{displayTime(selected.reportedAt)}</dd></dl>
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p>
      {selected.missionId != null && <p><Link to={`/app/missions/${selected.missionId}`}>Nhiệm vụ liên kết #{selected.missionId}</Link></p>}
      <EvidenceImages images={selected.images} />
      {selected.serviceJobId && <p>Trạng thái dịch vụ: {selected.serviceJobStatus ?? "Mở công việc để xem tiến độ"}</p>}
      {!selected.serviceJobId && selected.status === 'OPEN' && <p>Chờ quản trị viên xác định thiết bị và xếp lịch dịch vụ.</p>}
      <button disabled={pending} onClick={() => open(selected.id)}>Cập nhật tiến độ sự cố</button>
      {selected.serviceJobId && <Link to={`/app/service-jobs?jobId=${selected.serviceJobId}`}>Xem công việc dịch vụ #{selected.serviceJobId}</Link>}
      {can(P.SERVICE_JOBS_MANAGE) && selected.status === 'OPEN' && selected.rentalDeviceAssignmentId && !selected.serviceJobId && <ServiceJobAssignmentForm key={selected.id} incidentId={selected.id}
        onSaved={job => {
          setSelected({ ...selected, serviceJobId: job.id })
          setNotice(`Công việc dịch vụ #${job.id} đã tạo.`)
        }} />}
    </SectionCard>}
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Sự cố thiết bị" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: "Sự cố" }, { key: 'farmId', header: "Nông trại" }, { key: 'deviceCode', header: "Thiết bị" },
      { key: 'description', header: "Mô tả" }, { key: 'reportedAt', header: "Thời điểm báo cáo", render: displayTime },
      { key: 'status', header: "Trạng thái", render: value => <StatusBadge status={value} /> },
      { key: 'action', header: "Thao tác", render: (_, row) => <button disabled={pending} onClick={() => open(row.id)}>Mở sự cố #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang sự cố" />} />
  </>
}
