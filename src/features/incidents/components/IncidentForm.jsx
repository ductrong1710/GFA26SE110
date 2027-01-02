import { useEffect, useRef, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import ConsultationDraftGuard from '../../consultations/components/ConsultationDraftGuard'
import { clearIncidentDraft, incidentSubmission, loadIncidentDraft, saveIncidentDraft } from '../utils/incidentDraft'
import { api } from '../../../shared/api'
import { listAll } from '../../../shared/api/resources'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import AppIcon from '../../../shared/components/AppIcon'
import './incident-form.css'
import { reportableContractsPath, symptoms, equipmentStatus, belongsToMission, detailError, deviceLabel, observationTimestamp } from '../utils/incidentIntake.js'

function contractLabel(row) {
  const type = row.electronicRentalId ? 'Hợp đồng điện tử' : 'Hợp đồng'
  return [type + ' #' + row.id, row.farmName].filter(Boolean).join(' · ')
}

export function IncidentForm({ onSaved, draftKey }) {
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
  const extraFields = useRef(null)
  const [initiallyExpanded] = useState(() => Boolean(symptomCode || detectedAt || impact.trim()))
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
  const singleContract = page === 1 && contracts.data?.pagination?.totalPages === 1 && contracts.data.items.length === 1 &&
    (!draft.contractId || Number(draft.contractId) === contracts.data.items[0].id)
  const fixedContract = linkedContract ? pinnedContract : singleContract && contracts.data.items[0]
  const contractId = linkedContract ? String(pinnedContract?.id ?? '') :
    draft.contractId || (singleContract ? String(contracts.data.items[0].id) : '')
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
        extraFields.current.open = true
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
  const extraCount = [symptomCode, detectedAt, impact.trim()].filter(Boolean).length
  return <>
    <ConsultationDraftGuard isDirty={() => latest.current.dirty || reading} guardSearch busy={pending || reading}
      title="Báo cáo sự cố chưa gửi" message={pending || reading ? 'Vui lòng chờ thao tác đang thực hiện.' : 'Bạn có thể quay lại tiếp tục bản nháp trong thẻ này. Ảnh cần được chọn lại nếu tải lại trang.'} />
    <form className="management-form incident-form" onSubmit={submit} aria-label="Báo sự cố thiết bị">
      <fieldset disabled={pending || reading}>
        <legend className="app-ui-sr-only">Báo sự cố thiết bị</legend>
        <div className="incident-fields">
          <h2><AppIcon name="devices" /> Nơi xảy ra sự cố</h2>
          {!linkedFarm && !linkedContract && <div className="incident-source" role="group" aria-label="Cách báo sự cố">
            <button type="button" aria-pressed={!byFarm} onClick={() => byFarm && changeSource('device')}>Theo thiết bị</button>
            <button type="button" aria-pressed={byFarm} onClick={() => !byFarm && changeSource('farm')}>Theo nông trại</button>
          </div>}
          {linkedMission && <><ApiState vietnamese loading={mission.loading} error={mission.error && { message: 'Không tải được nhiệm vụ liên kết.' }} reload={mission.reload} />
            {!validMissionId && <p role="alert">Nhiệm vụ liên kết không hợp lệ.</p>}
            {mission.data && <p>Nhiệm vụ liên kết #{mission.data.id}: {mission.data.name}</p>}</>}
          {byFarm ? <>
            <ApiState vietnamese loading={farms.loading} error={farms.error && { message: 'Không tải được danh sách nông trại.' }} reload={farms.reload} />
            {(availableFarms.length > 0 || linkedMission || linkedFarm) && <label>Nông trại<select required value={selectedFarm?.id ?? ''} disabled={linkedFarm || linkedMission || !availableFarms.length || !!farms.error}
              onChange={event => changeFarm(event.target.value)}>
              <option value="">Chọn nông trại</option>
              {availableFarms.map(farm => <option key={farm.id} value={farm.id}>{farm.name}</option>)}
            </select></label>}
            {linkedFarm && farms.data && !selectedFarm && <p role="alert">Nông trại đã chọn không còn đủ điều kiện báo sự cố.</p>}
            {farms.data && !farms.error && (!linkedMission || mission.data) && !availableFarms.length &&
              <p>{linkedMission ? 'Nông trại của nhiệm vụ không đủ điều kiện báo sự cố.' : 'Bạn chưa có nông trại đang hoạt động để báo sự cố.'}</p>}
          </> : <>
            <ApiState vietnamese loading={contracts.loading} error={detailError(contracts.error, 'Không tải được danh sách hợp đồng.')} reload={contracts.reload} />
            {fixedContract ? <p className="incident-contract">{contractLabel(fixedContract)}</p>
              : !linkedContract && contracts.data?.items.length > 0 && <label>Hợp đồng thuê<select required value={contractId} disabled={contracts.loading || !!contracts.error} onChange={event => changeContract(event.target.value)}>
                <option value="">Chọn hợp đồng thuê</option>
                {contracts.data.items.map(row => <option key={row.id} value={row.id}>{contractLabel(row)}</option>)}
              </select></label>}
            {!linkedContract && (page > 1 || contracts.data?.pagination?.totalPages > 1) && <div className="management-row-actions"><button type="button" disabled={page === 1 || contracts.loading} onClick={() => changeContract('', page - 1)}>Hợp đồng trước</button>
              <span>Trang hợp đồng {page}</span><button type="button" disabled={contracts.loading || page >= (contracts.data?.pagination.totalPages ?? 0)} onClick={() => changeContract('', page + 1)}>Hợp đồng tiếp theo</button></div>}
            {linkedContract && contracts.data && !pinnedContract && <p role="alert">Hợp đồng đã chọn không còn đủ điều kiện báo sự cố.</p>}
            {!linkedContract && contracts.data && !contracts.data.items.length && <p>Không có hợp đồng đủ điều kiện báo sự cố.</p>}
            <ApiState vietnamese loading={contract.loading} error={detailError(contract.error, 'Không tải được danh sách thiết bị của hợp đồng.')} reload={contract.reload} />
            {params.has('assignmentId') && contract.data && !selectedDevice && <p role="alert">Thiết bị đã chọn không còn đủ điều kiện báo sự cố.</p>}
            {(matchingMissionDevices.length > 0 || params.has('assignmentId')) && <label>Thiết bị được giao<select required value={selectedDevice?.id ?? ''} disabled={params.has('assignmentId') || !contract.data || contract.loading || !!contract.error} onChange={event => update({ contractId, deviceId: event.target.value, reportedZoneId: '' })}>
              <option value="">Chọn thiết bị đã được cấp</option>
              {matchingMissionDevices.map(device => <option key={device.id} value={device.id}>{deviceLabel(device)}</option>)}
            </select></label>}
            {contract.data && !matchingMissionDevices.length && <p>{mission.data ? 'Không có thiết bị liên kết với nhiệm vụ trong hợp đồng này.' : 'Hợp đồng này không có thiết bị đủ điều kiện báo sự cố.'}</p>}
            {contract.data?.electronicRentalId && selectedDevice && <div className="incident-device">
              <strong>{selectedDevice.serial}{selectedDevice.sku && ' · ' + selectedDevice.sku}</strong>
              <span>{[selectedDevice.farmName, selectedDevice.zoneName || 'Cấp nông trại',
                selectedDevice.status && equipmentStatus[selectedDevice.status]].filter(Boolean).join(' · ')}</span>
            </div>}
          </>}
          {(observationFarmId || reportedZoneId) && <label>Khu vực quan sát<select value={reportedZoneId} disabled={!observationFarmId || zones.loading || Boolean(zones.error) || (!availableZones.length && !reportedZoneId)}
            onChange={event => update({ reportedZoneId: event.target.value })}>
            <option value="">{observationFarmId && zones.data && !availableZones.length ? 'Nông trại chưa có khu vực' : 'Chưa xác định khu vực'}</option>
            {reportedZoneId && !zoneAvailable && <option value={reportedZoneId} disabled>Khu vực đã chọn cần xác minh lại</option>}
            {availableZones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
          </select></label>}
          {observationFarmId && <ApiState vietnamese loading={zones.loading} error={detailError(zones.error, 'Không tải được danh sách khu vực.', 'Bạn không còn quyền xem khu vực của nông trại này.')} reload={zones.reload} />}
        </div>
        <div className="incident-fields">
          <h2><AppIcon name="clipboardList" /> Nội dung sự cố</h2>
          <label>Mô tả sự cố<textarea required maxLength={4000} rows={4} value={description}
            placeholder="Ví dụ: Cảm biến không gửi dữ liệu từ sáng nay."
            onChange={event => update({ description: event.target.value })} /></label>
          {missingImages > 0 && <div role="status"><p>Chọn lại {missingImages} ảnh sau khi tải lại trang hoặc tiếp tục với các ảnh hiện có.</p>
            <button type="button" onClick={() => update({ missingImages: 0 })}>Dùng các ảnh hiện có</button></div>}
          <EvidenceImages vietnamese images={images} onChange={next => update({ images: next, missingImages: Math.max(0, missingImages - Math.max(0, next.length - images.length)) })} onBusyChange={setReading} />
          <details className="incident-extra" ref={extraFields} open={initiallyExpanded}>
            <summary>Triệu chứng và tác động {extraCount ? `(${extraCount}/3)` : '(tùy chọn)'}<AppIcon name="down" size={18} /></summary>
            <div className="incident-observations">
              <label>Loại triệu chứng<select value={symptomCode} onChange={event => update({ symptomCode: event.target.value })}>
                <option value="">Chưa phân loại</option>
                {Object.entries(symptoms).map(([code, label]) => <option key={code} value={code}>{label}</option>)}
              </select></label>
              <label>Thời điểm phát hiện (giờ Việt Nam)<input type="datetime-local" value={detectedAt}
                onChange={event => update({ detectedAt: event.target.value })} /></label>
              <label>Tác động ghi nhận<textarea maxLength={1000} rows={2} value={impact} onChange={event => update({ impact: event.target.value })} /></label>
            </div>
          </details>
        </div>
      </fieldset>
      {error && <p role="alert" className="management-error">{error}</p>}
      <footer className="app-ui">
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending || reading || !canSubmit}>
          <AppIcon name="send" size={17} />{pending ? 'Đang gửi…' : 'Gửi báo cáo sự cố'}
        </button>
      </footer>
    </form>
  </>
}
