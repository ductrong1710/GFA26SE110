import ServiceJobAssignmentForm from '../../components/app/ServiceJobAssignmentForm'
import { useEffect, useRef, useState } from 'react'
import { Link, Navigate, useLocation, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import ConsultationDraftGuard from '../../components/app/ConsultationDraftGuard'
import { clearIncidentDraft, incidentSubmission, loadIncidentDraft, saveIncidentDraft } from './incidentDraft'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS as P } from '../../config/permissions'
import ApiState from '../../components/app/ApiState'
import EvidenceImages from '../../components/app/EvidenceImages'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../components/app/ui'
import { displayTime, displayVietnameseTime, parseVietnamDateTime } from '../../utils/display'

const reportableContractsPath = '/api/device-incidents/reportable-contracts'
const listPath = '/app/device-incidents'
const positiveId = value => /^[1-9]\d*$/.test(value) && Number.isSafeInteger(Number(value))
const unidentifiedDevice = 'Chưa xác định thiết bị'
const symptoms = { DATA_LOSS: 'Mất dữ liệu', ABNORMAL_DATA: 'Dữ liệu bất thường', OPERATIONAL_ERROR: 'Lỗi vận hành', OTHER: 'Khác' }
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

function detailError(error, message, forbidden = 'Bạn không có quyền báo sự cố theo hợp đồng này.') {
  if (!error) return null
  return { message: error.status === 403 ? forbidden : message }
}

function deviceLabel(device) {
  if (device.kind === 'LEGACY') return [device.serial, device.name, device.installationLocation].filter(Boolean).join(' · ')
  const location = device.zoneId ? `Khu vực ${device.zoneName}` : `Cấp nông trại ${device.farmName}`
  return [device.name, device.serial, device.sku, location].filter(Boolean).join(' · ')
}

function observationTimestamp(value) {
  const instant = parseVietnamDateTime(value)
  return Number.isFinite(instant.getTime()) && instant.getTime() <= Date.now() ? instant.toISOString() : null
}

function IncidentForm({ onSaved, draftKey }) {
  const [params] = useSearchParams()
  const linkedFarm = params.has('farmId')
  const linkedContract = params.has('contractId') || params.has('electronicRentalId')
  const [draft, setDraft] = useState(() => loadIncidentDraft(draftKey) ?? {
    page: 1, byFarm: linkedFarm, farmId: params.get('farmId') ?? '', deviceId: params.get('assignmentId') ?? '',
    contractId: '', reportedZoneId: params.get('zoneId') ?? '', description: '', detectedAt: '', symptomCode: '', impact: '', images: [], missingImages: 0,
  })
  const latest = useRef(draft)
  const previousImages = useRef(null)
  const mounted = useRef(false)
  useEffect(() => {
    mounted.current = true
    return () => { mounted.current = false }
  }, [])
  function update(fields) {
    const next = { ...latest.current, ...fields, dirty: true }
    latest.current = next
    saveIncidentDraft(draftKey, next)
    setDraft(next)
    setError('')
  }
  const { page, byFarm, farmId, deviceId, reportedZoneId, detectedAt, description, symptomCode, impact, images, missingImages } = draft
  const [reading, setReading] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const missionId = Number(params.get('missionId'))
  const validMissionId = Number.isSafeInteger(missionId) && missionId > 0
  const linkedMission = params.has('missionId')
  const mission = useApiQuery(`incident-mission:${missionId}`, signal => api.request(`/api/missions/${missionId}`, { signal }), linkedMission && validMissionId)
  const contracts = useApiQuery(`incident-rentals:${linkedContract}:${page}`, async signal => {
    if (!linkedContract) return api.request(reportableContractsPath, { query: { page }, signal })
    const items = await listAll(reportableContractsPath, {}, signal)
    return { items, pagination: { totalPages: 1 } }
  }, !byFarm)
  const pinnedContract = linkedContract && contracts.data?.items.find(row => params.has('electronicRentalId')
    ? row.electronicRentalId === Number(params.get('electronicRentalId'))
    : !row.electronicRentalId && row.id === Number(params.get('contractId')))
  const contractId = linkedContract ? String(pinnedContract?.id ?? '') : draft.contractId
  const contract = useApiQuery(`incident-rental:${contractId}`, signal => api.request(`${reportableContractsPath}/${contractId}/devices`, { signal }), !byFarm && Boolean(contractId))
  const farms = useApiQuery('incident-farms', signal => listAll('/api/farms', {}, signal), byFarm)
  const availableFarms = (farms.data ?? []).filter(farm => farm.isActive && (!linkedMission || farm.id === mission.data?.farm?.id))
  const selectedFarm = availableFarms.find(farm => farm.id === (linkedMission ? mission.data?.farm?.id : Number(farmId)))
  const devices = contract.data?.devices ?? []
  const matchingMissionDevices = mission.data ? devices.filter(device => belongsToMission(device, mission.data)) : devices
  const selectedDevice = matchingMissionDevices.find(device => device.id === Number(deviceId)) ||
    (mission.data && matchingMissionDevices.length === 1 ? matchingMissionDevices[0] : null)
  const observationFarmId = byFarm ? selectedFarm?.id : contract.data?.farmId
  const zones = useApiQuery(`incident-zones:${observationFarmId}`, signal => listAll(`/api/farms/${observationFarmId}/zones`, {}, signal), Boolean(observationFarmId))
  const availableZones = zones.data ?? []
  const zoneAvailable = availableZones.some(zone => zone.id === Number(reportedZoneId))
  const zoneReady = zones.error?.status !== 403 && (!reportedZoneId || (zoneAvailable && !zones.loading && !zones.error))
  const sourceReady = byFarm ? selectedFarm && !farms.error : selectedDevice && !contract.error &&
    !contracts.error && contracts.data?.items.some(row => row.id === Number(contractId))
  const canSubmit = sourceReady && zoneReady && !missingImages && (!linkedMission || (validMissionId && mission.data && !mission.error))
  function changeSource(value) {
    update({ byFarm: value === 'farm', farmId: '', contractId: '', deviceId: '', reportedZoneId: '' })
    if (value === 'farm') farms.reload()
  }
  function changeContract(value, nextPage = page) {
    update({ page: nextPage, contractId: value, deviceId: '', reportedZoneId: '' })
  }
  function changeFarm(value) {
    if (farmId) saveIncidentDraft(draftKey + ':farm:' + farmId, latest.current)
    const restored = value && loadIncidentDraft(draftKey + ':farm:' + value)
    const blank = { description: '', detectedAt: '', symptomCode: '', impact: '', images: [], missingImages: 0, submission: null }
    previousImages.current = null
    update({ ...(farmId ? blank : {}), reportedZoneId: '', ...restored, farmId: value })
  }
  async function submit(event) {
    event.preventDefault()
    if (pending || reading) return
    setError('')
    if (!canSubmit) return
    if (!description.trim()) { setError('Hãy nhập mô tả sự cố.'); return }
    const body = { description: description.trim() }
    if (reportedZoneId) body.reportedZoneId = Number(reportedZoneId)
    if (detectedAt) {
      body.detectedAt = observationTimestamp(detectedAt)
      if (!body.detectedAt) {
        setError('Hãy nhập thời điểm phát hiện hợp lệ, không ở tương lai.')
        return
      }
    }
    if (symptomCode) body.symptomCode = symptomCode
    if (impact.trim()) body.reportedImpact = impact.trim()
    if (byFarm) {
      body.farmId = selectedFarm.id
    } else if (contract.data.electronicRentalId) {
      body.rentalContractId = Number(contractId)
      body.stockSerialId = selectedDevice.id
    } else {
      body.rentalDeviceAssignmentId = selectedDevice.id
    }
    if (linkedMission) {
      body.missionId = missionId
    }
    setPending(true)
    try {
      const submission = await incidentSubmission(body, images, draft.submission, previousImages.current)
      if (!mounted.current) return
      previousImages.current = images
      update({ submission })
      const incident = await api.request('/api/device-incidents', { method: 'POST', toast: false, body: { ...body, images, clientRequestId: submission.key } })
      if (!mounted.current) return
      latest.current = { dirty: false }
      clearIncidentDraft(draftKey)
      if (byFarm && farmId) clearIncidentDraft(draftKey + ':farm:' + farmId)
      onSaved(incident)
    } catch (cause) {
      const invalidSource = byFarm ? 'Vui lòng kiểm tra nông trại, nhiệm vụ liên kết và nội dung báo cáo.'
        : 'Không thể gửi báo cáo với thiết bị đã chọn. Vui lòng kiểm tra hợp đồng, thiết bị và nội dung báo cáo.'
      const message = cause.status === 409 ? 'Khóa gửi đã được dùng cho nội dung khác. Hãy đối chiếu danh sách sự cố trước khi sửa và gửi báo cáo mới.'
        : cause.status === 400 ? cause.errors?.map(field => field.message).filter(Boolean).join(' ') || invalidSource
        : [404, 422].includes(cause.status) ? invalidSource : 'Chưa xác nhận được kết quả gửi. Hãy thử lại với cùng nội dung.'
      setError(detailError(cause, message,
        byFarm ? 'Bạn không có quyền báo sự cố tại nông trại này.' : undefined).message)
      if ([403, 404, 422].includes(cause.status)) {
        if (byFarm) farms.reload()
        else { contracts.reload(); contract.reload() }
        if (linkedMission) mission.reload()
        if (observationFarmId) zones.reload()
      }
    } finally { setPending(false) }
  }
  return <SectionCard title="Báo sự cố thiết bị">
    <ConsultationDraftGuard isDirty={() => latest.current.dirty || reading} guardSearch busy={pending || reading}
      title="Báo cáo sự cố chưa gửi" message={pending || reading ? 'Vui lòng chờ thao tác đang thực hiện.' : 'Bạn có thể quay lại tiếp tục bản nháp trong thẻ này. Ảnh cần được chọn lại nếu tải lại trang.'} />
    <form className="management-form" onSubmit={submit} aria-label="Báo sự cố thiết bị">
      <fieldset disabled={pending || reading} className="management-form"><legend>Chi tiết sự cố</legend>
        <label>Cách báo sự cố<select value={byFarm ? 'farm' : 'device'} disabled={linkedFarm || linkedContract} onChange={event => changeSource(event.target.value)}>
          <option value="device">Chọn thiết bị theo hợp đồng</option>
          <option value="farm">{unidentifiedDevice}</option>
        </select></label>
        {linkedMission && <><ApiState vietnamese loading={mission.loading} error={mission.error && { message: 'Không tải được nhiệm vụ liên kết.' }} reload={mission.reload} />
          {!validMissionId && <p role="alert">Nhiệm vụ liên kết không hợp lệ.</p>}
          {mission.data && <p>Nhiệm vụ liên kết #{mission.data.id}: {mission.data.name}</p>}</>}
        {byFarm ? <>
          <ApiState vietnamese loading={farms.loading} error={farms.error && { message: 'Không tải được danh sách nông trại.' }} reload={farms.reload} />
          <label>Nông trại<select required value={selectedFarm?.id ?? ''} disabled={linkedFarm || linkedMission || !availableFarms.length || !!farms.error}
            onChange={event => changeFarm(event.target.value)}>
            <option value="">Chọn nông trại</option>
            {availableFarms.map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
          </select></label>
          {linkedFarm && farms.data && !selectedFarm && <p role="alert">Nông trại đã chọn không còn đủ điều kiện báo sự cố.</p>}
          {farms.data && !farms.error && (!linkedMission || mission.data) && !availableFarms.length &&
            <p>{linkedMission ? 'Nông trại của nhiệm vụ không đủ điều kiện báo sự cố.' : 'Bạn chưa có nông trại đang hoạt động để báo sự cố.'}</p>}
        </> : <>
          <ApiState vietnamese loading={contracts.loading} error={detailError(contracts.error, 'Không tải được danh sách hợp đồng.')} reload={contracts.reload} />
          <label>Hợp đồng thuê<select required value={contractId} disabled={linkedContract || contracts.loading || !!contracts.error} onChange={event => changeContract(event.target.value)}>
            <option value="">Chọn hợp đồng thuê</option>
            {(contracts.data?.items ?? []).map(row => <option key={row.id} value={row.id}>{row.electronicRentalId ? 'Hợp đồng điện tử' : 'Hợp đồng'} #{row.id} · {row.farmName}</option>)}
          </select></label>
          {!linkedContract && <div className="management-row-actions"><button type="button" disabled={page === 1 || contracts.loading} onClick={() => changeContract('', page - 1)}>Hợp đồng trước</button>
            <span>Trang hợp đồng {page}</span><button type="button" disabled={contracts.loading || page >= (contracts.data?.pagination.totalPages ?? 0)} onClick={() => changeContract('', page + 1)}>Hợp đồng tiếp theo</button></div>}
          {linkedContract && contracts.data && !pinnedContract && <p role="alert">Hợp đồng đã chọn không còn đủ điều kiện báo sự cố.</p>}
          {contracts.data && !contracts.data.items.length && <p>Không có hợp đồng đủ điều kiện báo sự cố.</p>}
          <ApiState vietnamese loading={contract.loading} error={detailError(contract.error, 'Không tải được danh sách thiết bị của hợp đồng.')} reload={contract.reload} />
          {params.has('assignmentId') && contract.data && !selectedDevice && <p role="alert">Thiết bị đã chọn không còn đủ điều kiện báo sự cố.</p>}
          <label>Thiết bị được giao<select required value={selectedDevice?.id ?? ''} disabled={params.has('assignmentId') || !contract.data || contract.loading || !!contract.error} onChange={event => update({ deviceId: event.target.value, reportedZoneId: '' })}>
            <option value="">Chọn thiết bị đã được cấp</option>
            {matchingMissionDevices.map(device => <option key={device.id} value={device.id}>{deviceLabel(device)}</option>)}
          </select></label>
          {contract.data && !matchingMissionDevices.length && <p>{mission.data ? 'Không có thiết bị liên kết với nhiệm vụ trong hợp đồng này.' : 'Hợp đồng này không có thiết bị đủ điều kiện báo sự cố.'}</p>}
          {contract.data?.electronicRentalId && selectedDevice && <dl style={{ overflowWrap: 'anywhere' }}>
            <dt>Thiết bị đã chọn</dt><dd>{selectedDevice.name}</dd>
            <dt>Số sê-ri</dt><dd>{selectedDevice.serial}</dd>
            {selectedDevice.sku && <><dt>SKU</dt><dd>{selectedDevice.sku}</dd></>}
            <dt>Vị trí</dt><dd>{selectedDevice.farmName} · {selectedDevice.zoneName || 'Cấp nông trại'}</dd>
            {selectedDevice.status && <><dt>Trạng thái</dt><dd>{equipmentStatus[selectedDevice.status] ?? selectedDevice.status}</dd></>}
          </dl>}
        </>}
        <label>Mô tả sự cố<textarea required maxLength={4000} rows={4} value={description} onChange={event => update({ description: event.target.value })} /></label>
        <fieldset><legend>Triệu chứng quan sát được (tùy chọn)</legend>
          <div className="incident-observations">
            <label>Khu vực quan sát<select value={reportedZoneId} disabled={!observationFarmId || zones.loading || Boolean(zones.error) || (!availableZones.length && !reportedZoneId)}
              onChange={event => update({ reportedZoneId: event.target.value })}>
              <option value="">{observationFarmId && zones.data && !availableZones.length ? 'Nông trại chưa có khu vực' : 'Chưa xác định khu vực'}</option>
              {reportedZoneId && !zoneAvailable && <option value={reportedZoneId} disabled>Khu vực đã chọn cần xác minh lại</option>}
              {availableZones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
            </select></label>
            <label>Loại triệu chứng<select value={symptomCode} onChange={event => update({ symptomCode: event.target.value })}>
              <option value="">Chưa phân loại</option>
              {Object.entries(symptoms).map(([code, label]) => <option key={code} value={code}>{label}</option>)}
            </select></label>
            <label>Thời điểm phát hiện (giờ Việt Nam)<input type="datetime-local" value={detectedAt}
              onChange={event => update({ detectedAt: event.target.value })} /></label>
            <label>Tác động ghi nhận<textarea maxLength={1000} rows={2} value={impact} onChange={event => update({ impact: event.target.value })} /></label>
          </div>
          {observationFarmId && <ApiState vietnamese loading={zones.loading} error={detailError(zones.error, 'Không tải được danh sách khu vực.', 'Bạn không còn quyền xem khu vực của nông trại này.')} reload={zones.reload} />}
        </fieldset>
        {missingImages > 0 && <div role="status"><p>Chọn lại {missingImages} ảnh sau khi tải lại trang hoặc tiếp tục với các ảnh hiện có.</p>
          <button type="button" onClick={() => update({ missingImages: 0 })}>Dùng các ảnh hiện có</button></div>}
        <EvidenceImages images={images} onChange={next => update({ images: next, missingImages: Math.max(0, missingImages - Math.max(0, next.length - images.length)) })} onBusyChange={setReading} />
        {error && <p role="alert" className="management-error">{error}</p>}
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || reading || !canSubmit}>Gửi báo cáo sự cố</button>
      </fieldset>
    </form>
  </SectionCard>
}

function IncidentDetail({ id, parents }) {
  const { can, user, activeRole } = useAuth()
  const { state, search } = useLocation()
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`incident:${user?.id}:${activeRole}:${id}`, signal => api.request('/api/device-incidents/' + id, { signal }), positiveId(id))
  const selected = query.data
  const error = !positiveId(id) ? { message: 'Mã hồ sơ sự cố không hợp lệ.' }
    : query.error?.status === 403 ? { message: 'Bạn không có quyền xem hồ sơ sự cố này.' }
    : query.error?.status === 404 ? { message: 'Không tìm thấy hồ sơ sự cố.' } : query.error
  return <><PageHeader title={'Sự cố #' + id} breadcrumbs={parents} />
    <ApiState vietnamese loading={query.loading} error={error} reload={positiveId(id) ? query.reload : undefined} />
    {selected && state?.savedId === selected.id && <p role="status" className="management-success">Đã gửi báo cáo sự cố #{selected.id}.</p>}
    {notice && <p role="status">{notice}</p>}
    {selected && <SectionCard title={`Sự cố thiết bị #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Thiết bị khi báo sự cố</dt><dd>{selected.deviceCode || selected.installedDevice?.serial || unidentifiedDevice}</dd><dt>Nông trại</dt><dd>#{selected.farmId}</dd>
        <dt>Người báo cáo</dt><dd>Người dùng #{selected.reporterId}</dd><dt>Thời điểm báo cáo</dt><dd>{displayTime(selected.reportedAt)}</dd></dl>
      {selected.installedDevice && <p>{selected.installedDevice.name} · {selected.installedDevice.sku} · {selected.installedDevice.serial} · {selected.installedDevice.farmName}
        {' · '}{selected.installedDevice.zoneName || 'Cấp nông trại'} · Hợp đồng #{selected.installedDevice.rentalContractId}</p>}
      <p style={{ whiteSpace: 'pre-wrap' }}>{selected.description}</p>
      {(selected.reportedZoneId || selected.detectedAt || selected.symptomCode || selected.reportedImpact) && <dl className="management-detail-grid">
        {selected.reportedZoneId && <div><dt>Khu vực quan sát</dt><dd>#{selected.reportedZoneId}</dd></div>}
        {selected.symptomCode && <div><dt>Loại triệu chứng</dt><dd>{symptoms[selected.symptomCode] ?? selected.symptomCode}</dd></div>}
        {selected.detectedAt && <div><dt>Thời điểm phát hiện (giờ Việt Nam)</dt><dd>{displayVietnameseTime(selected.detectedAt)}</dd></div>}
        {selected.reportedImpact && <div><dt>Tác động ghi nhận</dt><dd style={{ whiteSpace: 'pre-wrap' }}>{selected.reportedImpact}</dd></div>}
      </dl>}
      {selected.missionId != null && <p><Link to={`/app/missions/${selected.missionId}`}>Nhiệm vụ liên kết #{selected.missionId}</Link></p>}
      <EvidenceImages images={selected.images} />
      {selected.serviceJobId && <Link to={`/app/service-jobs/${selected.serviceJobId}`}
        state={{ serviceJobParent: { to: listPath + '/' + selected.id + search, label: 'Sự cố #' + selected.id } }}>Xem công việc dịch vụ #{selected.serviceJobId}</Link>}
      {can(P.SERVICE_JOBS_MANAGE) && selected.status === 'OPEN' && !selected.serviceJobId && <ServiceJobAssignmentForm key={selected.id} incidentId={selected.id}
        needsDevice={selected.rentalDeviceAssignmentId == null && !selected.installedDevice}
        onSaved={job => {
          query.replaceData({ ...selected, serviceJobId: job.id })
          setNotice(`Công việc dịch vụ #${job.id} đã tạo.`)
        }} />}
    </SectionCard>}
  </>
}

const contextFields = ['missionId', 'farmId', 'zoneId', 'contractId', 'assignmentId', 'electronicRentalId']

function incidentParents(params, listUrl) {
  const parents = [{ to: listUrl, label: 'Sự cố thiết bị' }]
  if (positiveId(params.get('missionId'))) parents.push({ to: '/app/missions/' + params.get('missionId'), label: 'Nhiệm vụ #' + params.get('missionId') })
  else if (positiveId(params.get('farmId'))) {
    const query = new URLSearchParams({ farmId: params.get('farmId') })
    const zone = params.get('zoneId')
    if (positiveId(zone)) query.set('zoneId', zone)
    parents.push({ to: '/app/farms?' + query, label: positiveId(zone) ? 'Khu vực #' + zone : 'Nông trại #' + params.get('farmId') })
  } else if (positiveId(params.get('electronicRentalId'))) parents.push({
    to: '/app/rental-contracts/electronic/' + params.get('electronicRentalId'), label: 'Hợp đồng HĐ-' + params.get('electronicRentalId'),
  })
  else if (positiveId(params.get('contractId'))) parents.push({ to: '/app/rental-contracts?contractId=' + params.get('contractId'), label: 'Hợp đồng #' + params.get('contractId') })
  return parents
}

export default function DeviceIncidentsPage({ create = false }) {
  const { user, activeRole, can } = useAuth()
  const { id } = useParams()
  const [params, setParams] = useSearchParams()
  const navigate = useNavigate()
  const page = positiveId(params.get('page')) ? Number(params.get('page')) : 1
  const listUrl = listPath + (page > 1 ? '?page=' + page : '')
  const parents = incidentParents(params, listUrl)
  const identity = JSON.stringify([user?.id, activeRole])
  if (id) return <IncidentDetail key={identity + id} id={id} parents={parents} />
  const search = params.size ? '?' + params : ''
  if (!create && params.has('missionId')) return <Navigate replace to={listPath + '/new' + search} />
  if (create) {
    const invalid = contextFields.some(field => params.has(field) && !positiveId(params.get(field))) ||
      (params.has('zoneId') && !params.has('farmId')) || (params.has('assignmentId') && !params.has('contractId')) ||
      ['missionId', 'farmId', 'contractId', 'electronicRentalId'].filter(field => params.has(field)).length > 1
    const draftKey = JSON.stringify([identity, ...contextFields.map(field => params.get(field))])
    return <><PageHeader title="Báo sự cố" breadcrumbs={parents} />
      {invalid ? <p role="alert">{params.has('missionId') ? 'Nhiệm vụ liên kết không hợp lệ.' : 'Ngữ cảnh báo sự cố không hợp lệ.'}</p>
        : can(P.INCIDENTS_CREATE) && <IncidentForm key={draftKey} draftKey={draftKey}
          onSaved={incident => navigate(listPath + '/' + incident.id + search, { replace: true, state: { savedId: incident.id } })} />}
    </>
  }
  return <IncidentList page={page} listUrl={listUrl} onPageChange={next => setParams(next > 1 ? { page: next } : {})} />
}

function IncidentList({ page, listUrl, onPageChange }) {
  const { can, user, activeRole } = useAuth()
  const query = useApiQuery(`device-incidents:${user?.id}:${activeRole}:${page}`, signal => api.request('/api/device-incidents', { query: { page }, signal }))
  const suffix = listUrl.slice(listPath.length)
  return <><PageHeader title="Sự cố thiết bị" description="Báo và theo dõi sự cố thiết bị tại nông trại."
    actions={can(P.INCIDENTS_CREATE) && <Link className="app-ui-button app-ui-button--primary" to={listPath + '/new' + suffix}>Báo sự cố</Link>} />
    <ApiState loading={query.loading} error={query.error} reload={query.reload} />
    <DataTable caption="Sự cố thiết bị" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Sự cố' }, { key: 'farmId', header: 'Nông trại' }, { key: 'deviceCode', header: 'Thiết bị', render: value => value || unidentifiedDevice },
      { key: 'description', header: 'Mô tả' }, { key: 'reportedAt', header: 'Thời điểm báo cáo', render: displayTime },
      { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <Link to={listPath + '/' + row.id + suffix}>Mở sự cố #{row.id}</Link> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={onPageChange} disabled={query.loading} label="Phân trang sự cố" />} />
  </>
}
