import { useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { clearIncidentDraft, incidentSubmission, loadIncidentDraft, saveIncidentDraft } from '../utils/incidentDraft'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import IncidentEvidence from './IncidentEvidence'
import { SectionCard } from '../../../shared/ui'
import { reportableContractsPath, unidentifiedDevice, symptoms, equipmentStatus, belongsToMission, detailError, deviceLabel, observationTimestamp } from '../utils/incidentIntake.js'

export function IncidentForm({ onSaved, draftKey }) {
  const [params] = useSearchParams()
  const linkedFarm = params.has('farmId')
  const linkedContract = params.has('contractId') || params.has('electronicRentalId')
  const [draft, setDraft] = useState(() => loadIncidentDraft(draftKey) ?? {
    page: 1, byFarm: !linkedContract && !params.has('missionId'), farmId: params.get('farmId') ?? '', deviceId: params.get('assignmentId') ?? '',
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
  const { page, farmId, deviceId, reportedZoneId, detectedAt, description, symptomCode, impact, images, missingImages } = draft
  const [reading, setReading] = useState(false)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const missionId = Number(params.get('missionId'))
  const validMissionId = Number.isSafeInteger(missionId) && missionId > 0
  const linkedMission = params.has('missionId')
  const mission = useApiQuery(`incident-mission:${missionId}`, signal => api.request(`/api/missions/${missionId}`, { signal }), linkedMission && validMissionId)
  const simple = !linkedContract && !linkedMission
  const byFarm = simple || draft.byFarm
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
  const availableFarms = (farms.data ?? []).filter(farm => (farm.isActive || farm.awaitingActivation) && (!linkedMission || farm.id === mission.data?.farm?.id))
  const selectedFarm = !linkedMission && !linkedFarm && !farmId && availableFarms.length === 1
    ? availableFarms[0] : availableFarms.find(farm => farm.id === (linkedMission ? mission.data?.farm?.id : Number(farmId)))
  const catalog = useApiQuery('incident-equipment:' + selectedFarm?.id + ':' + selectedFarm?.awaitingActivation, async signal => {
    if (selectedFarm.awaitingActivation) return (selectedFarm.supportDevices ?? []).map(item => ({
      ...item, key: 'preview:' + item.setupId, farmName: selectedFarm.name,
    }))
    const rows = await listAll(reportableContractsPath, {}, signal)
    const results = await Promise.all(rows.filter(row => row.farmId === selectedFarm.id).map(async row => {
      const detail = await api.request(reportableContractsPath + '/' + row.id + '/devices', { signal })
      return detail.devices.filter(device => device.farmId === selectedFarm.id).map(device => ({
        ...device, contractId: row.id, electronic: Boolean(detail.electronicRentalId), key: row.id + ':' + device.id,
      }))
    }))
    return results.flat()
  }, simple && Boolean(selectedFarm))
  const devices = simple ? (catalog.data ?? []).filter(item => !reportedZoneId || !item.zoneId || item.zoneId === Number(reportedZoneId)) : contract.data?.devices ?? []
  const matchingMissionDevices = mission.data ? devices.filter(device => belongsToMission(device, mission.data)) : devices
  const selectedDevice = matchingMissionDevices.find(device => simple ? device.key === deviceId : device.id === Number(deviceId)) ||
    (mission.data && matchingMissionDevices.length === 1 ? matchingMissionDevices[0] : null)
  const observationFarmId = byFarm ? selectedFarm?.id : contract.data?.farmId
  const zones = useApiQuery(`incident-zones:${observationFarmId}`, signal => listAll(`/api/farms/${observationFarmId}/zones`, {}, signal), Boolean(observationFarmId))
  const availableZones = zones.data ?? []
  const zoneAvailable = availableZones.some(zone => zone.id === Number(reportedZoneId))
  const zoneReady = zones.error?.status !== 403 && (!reportedZoneId || (zoneAvailable && !zones.loading && !zones.error))
  const sourceReady = simple ? selectedFarm && !farms.error && !zones.loading && !zones.error &&
    (deviceId === 'unknown' || selectedDevice && !catalog.error) : byFarm ? selectedFarm && !farms.error : selectedDevice && !contract.error &&
    !contracts.error && contracts.data?.items.some(row => row.id === Number(contractId))
  const canSubmit = !selectedFarm?.awaitingActivation && sourceReady && zoneReady && !missingImages && (!linkedMission || (validMissionId && mission.data && !mission.error))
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
    update({ ...(farmId ? blank : {}), reportedZoneId: '', deviceId: '', ...restored, farmId: value })
  }
  async function submit(event) {
    event.preventDefault()
    if (pending || reading) return
    setError('')
    if (!canSubmit) return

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
    if (simple && selectedDevice) {
      if (selectedDevice.electronic) {
        body.rentalContractId = selectedDevice.contractId
        body.stockSerialId = selectedDevice.id
        if (selectedDevice.zoneId) body.zoneId = selectedDevice.zoneId
      } else body.rentalDeviceAssignmentId = selectedDevice.id
    } else if (byFarm) {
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
      const invalidSource = simple ? 'Vui lòng kiểm tra nông trại, khu vực và thiết bị đã chọn.' : byFarm ? 'Vui lòng kiểm tra nông trại, nhiệm vụ liên kết và nội dung báo cáo.'
        : 'Không thể gửi báo cáo với thiết bị đã chọn. Vui lòng kiểm tra hợp đồng, thiết bị và nội dung báo cáo.'
      const message = cause.status === 409 ? 'Khóa gửi đã được dùng cho nội dung khác. Hãy đối chiếu danh sách sự cố trước khi sửa và gửi báo cáo mới.'
        : cause.status === 400 ? cause.errors?.map(field => field.message).filter(Boolean).join(' ') || invalidSource
        : [404, 422].includes(cause.status) ? invalidSource : 'Chưa xác nhận được kết quả gửi. Hãy thử lại với cùng nội dung.'
      setError(detailError(cause, message,
        byFarm ? 'Bạn không có quyền báo sự cố tại nông trại này.' : undefined).message)
      if ([403, 404, 422].includes(cause.status)) {
        if (byFarm) { farms.reload(); if (simple) catalog.reload() }
        else { contracts.reload(); contract.reload() }
        if (linkedMission) mission.reload()
        if (observationFarmId) zones.reload()
      }
    } finally { setPending(false) }
  }
  return <SectionCard title="Báo sự cố thiết bị">
    <ConsultationDraftGuard isDirty={() => latest.current.dirty || reading} guardSearch busy={pending || reading}
      title="Báo cáo sự cố chưa gửi" message={pending || reading ? 'Vui lòng chờ thao tác đang thực hiện.' : 'Bạn có thể quay lại tiếp tục bản nháp trong thẻ này. Tệp cần được chọn lại nếu tải lại trang.'} />
    <form className="management-form" onSubmit={submit} aria-label="Báo sự cố thiết bị">
      <fieldset disabled={pending || reading} className="management-form"><legend>Chi tiết sự cố</legend>
        {linkedMission && <label>Cách báo sự cố<select value={byFarm ? 'farm' : 'device'} disabled={linkedFarm || linkedContract} onChange={event => changeSource(event.target.value)}>
          <option value="device">Chọn thiết bị theo hợp đồng</option>
          <option value="farm">{unidentifiedDevice}</option>
        </select></label>}
        {linkedMission && <><ApiState vietnamese loading={mission.loading} error={mission.error && { message: 'Không tải được nhiệm vụ liên kết.' }} reload={mission.reload} />
          {!validMissionId && <p role="alert">Nhiệm vụ liên kết không hợp lệ.</p>}
          {mission.data && <p>Nhiệm vụ liên kết #{mission.data.id}: {mission.data.name}</p>}</>}
        {byFarm ? <>
          <ApiState vietnamese loading={farms.loading} error={farms.error && { message: 'Không tải được danh sách nông trại.' }} reload={farms.reload} />
          <label>Nông trại<select required value={selectedFarm?.id ?? ''} disabled={linkedFarm || linkedMission || (!availableFarms.length || (availableFarms.length === 1 && Boolean(selectedFarm))) || !!farms.error}
            onChange={event => changeFarm(event.target.value)}>
            <option value="">Chọn nông trại</option>
            {availableFarms.map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
          </select></label>
          {linkedFarm && farms.data && !selectedFarm && <p role="alert">Nông trại đã chọn không còn đủ điều kiện báo sự cố.</p>}
          {farms.data && !farms.error && (!linkedMission || mission.data) && !availableFarms.length &&
            <p>{linkedMission ? 'Nông trại của nhiệm vụ không đủ điều kiện báo sự cố.' : 'Bạn chưa có nông trại đang hoạt động để báo sự cố.'}</p>}
          {simple && <>
            <ApiState {...zones} />
            <label>Khu vực<select value={reportedZoneId} disabled={!selectedFarm || zones.loading || Boolean(zones.error)}
              onChange={event => update({ reportedZoneId: event.target.value, deviceId: '' })}>
              <option value="">Toàn nông trại</option>
              {reportedZoneId && !zoneAvailable && <option value={reportedZoneId} disabled>Khu vực đã chọn không còn khả dụng</option>}
              {availableZones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
            </select></label>
            <ApiState {...catalog} />
            <label>Thiết bị gặp sự cố<select required value={deviceId} disabled={!selectedFarm || catalog.loading || !zoneReady}
              onChange={event => update({ deviceId: event.target.value })}>
              <option value="">Chọn thiết bị</option>
              {devices.map(item => <option value={item.key} key={item.key}>{deviceLabel({ ...item, zoneName: item.zoneName ?? availableZones.find(z => z.id === item.zoneId)?.name })}</option>)}
              <option value="unknown">{unidentifiedDevice}</option>
            </select></label>
            {selectedFarm?.awaitingActivation && <p role="status">Hợp đồng chưa kích hoạt. Bạn có thể xem thiết bị và gửi báo cáo sau khi kích hoạt.</p>}
            {selectedFarm && !selectedFarm.awaitingActivation && catalog.data && !devices.length && <p>Chưa có thiết bị đủ điều kiện trong phạm vi này. Bạn có thể chọn “Chưa xác định thiết bị” để gửi sự cố cho nông trại.</p>}
          </>}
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
        <label>Mô tả sự cố<textarea placeholder="Không bắt buộc" maxLength={4000} rows={4} value={description} onChange={event => update({ description: event.target.value })} /></label>
        {!simple && <fieldset><legend>Triệu chứng quan sát được (tùy chọn)</legend>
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
        </fieldset>}
        {missingImages > 0 && <div role="status"><p>Chọn lại {missingImages} tệp sau khi tải lại trang hoặc tiếp tục với các tệp hiện có.</p>
          <button type="button" onClick={() => update({ missingImages: 0 })}>Dùng các tệp hiện có</button></div>}
        <IncidentEvidence images={images} onChange={next => update({ images: next, missingImages: Math.max(0, missingImages - Math.max(0, next.length - images.length)) })} onBusyChange={setReading} />
        {error && <p role="alert" className="management-error">{error}</p>}
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || reading || !canSubmit}>Gửi báo cáo sự cố</button>
      </fieldset>
    </form>
  </SectionCard>
}
