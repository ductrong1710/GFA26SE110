import { useEffect, useState } from 'react'
import { parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import { loadPlacementDraft, savePlacementDraft } from '../utils/installationPlacementDraft'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { InstallationBoundarySummary } from './InstallationBoundaries'
import InstallationPlacementMap from './InstallationPlacementMap'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { displaySerial } from '../../../shared/utils/deviceIdentifier.js'
import SensorLocationMap from '../../sensors/components/SensorLocationMap'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { hasPosition } from '../utils/installationPlacement'
import { actions, button, primary } from '../constants/fieldWork.js'
import { DeviceGroups, SpareSummary } from './InstallationDeviceGroups.jsx'
import { FaultList } from './FieldFaults.jsx'

function ArrivalUploadIcon() {
  return <span className="site-work-progress__upload-icon" aria-hidden="true">
    <svg width="34" height="34" viewBox="0 0 36 36" fill="none">
      <rect x="2" y="5" width="27" height="22" rx="3" fill="#fff" stroke="#176346" strokeWidth="2.5" />
      <circle cx="22" cy="11.5" r="3" fill="#efa931" />
      <path d="M3 23l9-10 6 7 3-3 7 7v2H3Z" fill="#218455" />
      <circle cx="26" cy="25" r="9" fill="#176346" stroke="#e3efe8" strokeWidth="2" />
      <path d="M26 21v8m-4-4h8" stroke="#fff" strokeWidth="2.5" strokeLinecap="round" />
    </svg>
  </span>
}

export function FieldDialog({ dialog, view, change, close, pending, error, inline = false, draftKey }) {
  const { type, data } = dialog
  const [placementDraft] = useState(() => draftKey ? loadPlacementDraft(draftKey) : null)
  const [placementRevision] = useState(placementDraft?.revision ?? view.revision)
  const draft = type === 'report' ? view.draft : null
  const [images, setImages] = useState(draft?.images ?? [])
  const [readingImages, setReadingImages] = useState(false)
  const [reason, setReason] = useState(draft?.reason ?? '')
  const [notes, setNotes] = useState(placementDraft?.notes ?? draft?.notes ?? data?.notes ?? '')
  const [date, setDate] = useState(vietnamDateTimeInput(draft?.proposedReturnVisitAt))
  const [cropActions, setCropActions] = useState(() => Object.fromEntries(
    (draft?.cropActions ?? []).map(item => [item.setupId, item])))
  const [preview, setPreview] = useState(false)
  const [replacement, setReplacement] = useState('')
  const [point, setPoint] = useState(placementDraft?.point ?? { latitude: data?.latitude ?? '', longitude: data?.longitude ?? '' })
  const [proposedPointKey, setProposedPointKey] = useState(placementDraft?.proposedPointKey ?? data?.proposedPointKey ?? '')
  const isFarm = data?.equipmentScope === 'FARM'
  const mountedGateway = isFarm && data?.deploymentRole === 'UAV_GATEWAY'
  const allPoints = view.surveyGeometry?.proposedDevicePoints ?? []
  const linePoints = isFarm ? [] : allPoints.filter(item => item.proposalLineId === data?.lineId && item.zoneId === data?.zoneId)
  const plannedPoints = linePoints.filter(item => !view.devices.some(device => device.serialId !== data?.serialId &&
    device.lineId === item.proposalLineId && device.proposedPointKey === item.key))
  const planned = plannedPoints.find(item => item.key === proposedPointKey)
  const [rawGps, setRawGps] = useState(placementDraft ? placementDraft.rawGps : data?.rawGpsLatitude == null ? null :
    { latitude: data.rawGpsLatitude, longitude: data.rawGpsLongitude })
  const [positionReason, setPositionReason] = useState(placementDraft?.positionReason ?? (data?.positionAdjustmentReason ?? ''))
  const [hardware, setHardware] = useState(placementDraft?.hardware ?? (data?.hardwareCode ?? ''))
  const selectSensorGateway = inline && type === 'setup' && data?.deploymentRole === 'SENSOR_GATEWAY'
  const [physicalSerialId, setPhysicalSerialId] = useState(() => placementDraft?.physicalSerialId ?? (data?.positionConfirmed ? String(data.serialId) : ''))
  const physicalOptions = selectSensorGateway ? [data, ...(!data.positionConfirmed ? view.devices.filter(device =>
    device.lineId == null && device.typeId === data.typeId && !view.faults.some(fault =>
      fault.serialId === device.serialId || fault.replacementSerialId === device.serialId)) : [])] : []
  const [functional, setFunctional] = useState(placementDraft?.functional ?? false)
  const [returnCondition, setReturnCondition] = useState('')
  const declaredKind = data?.deploymentRole === 'UAV' ? 'uav'
    : ['UAV_GATEWAY', 'SENSOR_GATEWAY'].includes(data?.deploymentRole) ? 'gateway'
      : data?.measurements?.length ? 'sensor' : ''
  const [kind, setKind] = useState(placementDraft?.kind ?? (declaredKind || (data?.gatewayType ? 'gateway' : '')))
  const spares = type === 'fault' ? view.devices.filter(row => row.serialId !== data.serialId && row.typeId === data.typeId &&
    (row.lineId == null || row.isSupplementReplacement && row.lineId === data.lineId)) : []
  const positionOnly = kind === 'sensor' && !view.remoteSetupSerialIds?.includes(data?.serialId)
  const [channels, setChannels] = useState(() => placementDraft?.channels ?? Object.fromEntries((data?.readings ?? []).map(x => [x.measurementCode, x.channelCode])))
  useEffect(() => {
    if (draftKey) savePlacementDraft(draftKey, { revision: placementRevision, point, proposedPointKey, rawGps,
      positionReason, notes, hardware, physicalSerialId, functional, kind, channels })
  }, [draftKey, placementRevision, point, proposedPointKey, rawGps, positionReason, notes, hardware, physicalSerialId, functional, kind, channels])
  const zone = view.zones.find(item => item.id === data?.zoneId)
  const boundary = isFarm ? view.farmBoundary : zone?.boundary
  const hasPoint = point.latitude !== '' && point.longitude !== '' && Number.isFinite(Number(point.latitude)) && Number.isFinite(Number(point.longitude))
  const outside = hasPoint && boundary && !isPointInsidePolygon({ latitude: Number(point.latitude), longitude: Number(point.longitude) }, boundary)
  const rawOutside = rawGps && boundary && !isPointInsidePolygon(rawGps, boundary)
  const differs = reference => hasPosition(reference) && (
    Number(reference.latitude).toFixed(7) !== Number(point.latitude).toFixed(7) ||
    Number(reference.longitude).toFixed(7) !== Number(point.longitude).toFixed(7))
  const positionAdjusted = hasPoint && (differs(rawGps) || differs(planned))
  function captureGps({ latitude, longitude }) {
    const raw = { latitude, longitude }
    setRawGps(raw)
    if (boundary && isPointInsidePolygon(raw, boundary)) setPoint(raw)
  }
  const readySetup = kind && (selectSensorGateway ? physicalOptions.some(device => String(device.serialId) === physicalSerialId)
    : positionOnly || hardware.trim()) && (mountedGateway || hasPoint && boundary && !outside && (!positionAdjusted || positionReason.trim())) &&
    (!linePoints.length || proposedPointKey) && (positionOnly || (data?.measurements ?? []).every(code => channels[code]?.trim()))
  const title = actions[type] ?? ({
    setup: 'Xác nhận thiết bị lắp đặt', report: 'Báo cáo lắp đặt', fault: 'Báo lỗi và thay thế thiết bị',
    receive: 'Xác nhận nhận lại thiết bị',
    'revise-schedule': 'Yêu cầu xác nhận lại giờ hẹn',
    'crop-return': 'Xác nhận nhập lại số sê-ri thu hồi',
  })[type]
  const requirements = view.cropRequirements ?? []
  const setAction = (setupId, field, value) => setCropActions(current => ({
    ...current, [setupId]: { ...current[setupId], [field]: value },
  }))
  const reportBody = () => ({ complete: view.canComplete, notes, reason, images,
    proposedReturnVisitAt: date && Number.isFinite(+parseVietnamDateTime(date)) ? parseVietnamDateTime(date).toISOString() : null,
    cropActions: requirements.filter(item => cropActions[item.setupId]?.note?.trim()).map(item => {
      const entry = cropActions[item.setupId]
      return { setupId: item.setupId, note: entry.note.trim(),
        latitude: entry.latitude == null || entry.latitude === '' ? null : Number(entry.latitude),
        longitude: entry.longitude == null || entry.longitude === '' ? null : Number(entry.longitude) }
    }) })
  const submit = event => {
    event.preventDefault()
    if (type === 'setup' && !readySetup) return
    if (type === 'setup') return change('/devices/' + data.serialId, {
      kind, hardwareCode: positionOnly || selectSensorGateway ? null : hardware,
      physicalSerialId: selectSensorGateway ? Number(physicalSerialId) : undefined,
      latitude: mountedGateway ? null : Number(point.latitude),
      longitude: mountedGateway ? null : Number(point.longitude), notes, functionalCheck: !positionOnly && functional,
      channels: positionOnly ? [] : data.measurements.map(code => ({ measurementCode: code, channelCode: channels[code] })),
      rawGpsLatitude: rawGps?.latitude, rawGpsLongitude: rawGps?.longitude, positionAdjustmentReason: positionReason,
      proposedPointKey: isFarm ? undefined : proposedPointKey || undefined,
    }, 'PUT', draftKey ? placementRevision : undefined)
    if (type === 'fault') return change('/devices/' + data.serialId + '/faults', { reason, images, replacementSerialId: replacement ? Number(replacement) : null })
    if (type === 'receive') return change('/devices/' + data.serialId + '/receive')
    if (type === 'revise-schedule') return change('/trip/revise-schedule', { reportId: data.id, accept: false, reason })
    if (type === 'crop-return') return change('/devices/' + data.serialId + '/receive',
      { stockReturns: [{ serialId: data.serialId, condition: returnCondition, reason }] })
    if (type === 'report') return change('/reports', reportBody())
    return change('/trip/' + type, { images: type === 'arrive'
      ? images.map(({ contentType, dataBase64 }) => ({ contentType, dataBase64 })) : undefined })
  }
  if (type === 'depart' || type === 'start-installation') return <ManagementDialog title={title}
    className="site-work-progress__depart-dialog" closeLabel="Đóng" closeDisabled={pending}
    onClose={() => { if (!pending) close() }}>
    <p>{type === 'depart'
      ? 'Xác nhận bắt đầu chuyến đi theo lịch đã chốt? Thời gian sẽ được ghi nhận từ máy chủ.'
      : 'Bạn có muốn bắt đầu lắp đặt thiết bị tại trang trại? Hệ thống sẽ ghi nhận thời điểm bắt đầu khi bạn xác nhận.'}</p>
    {error && <div className="management-error" role="alert">{error}</div>}
    <div className="site-work-progress__dialog-actions">
      <button type="button" className={button} disabled={pending} onClick={close}>Hủy</button>
      <button type="button" className={primary} disabled={pending}
        onClick={() => change('/trip/' + type)}>{pending ? 'Đang lưu…' : 'Xác nhận'}</button>
    </div>
  </ManagementDialog>
  const positionMap = type === 'setup' && !mountedGateway && <SensorLocationMap vietnamese {...point}
    zone={zone} farm={{ boundary: view.farmBoundary }} onChange={setPoint} onLocation={captureGps} disabled={pending} />
  const form = <form className={type === 'arrive' ? 'management-form installation-arrival' : 'management-form'} onSubmit={submit}>
      {data?.serial && <p>{data.name} · {data.sku} · Số sê-ri {data.serial}{isFarm ? ' · Dùng chung cấp nông trại' : zone && ' · ' + zone.name}</p>}
      {type === 'setup' && <>
        {!declaredKind && <label>Loại phần cứng<select required value={kind} onChange={e => setKind(e.target.value)}>
          <option value="">Chọn loại phần cứng đã đăng ký</option><option value="gateway">Bộ thu dữ liệu</option><option value="uav">UAV</option>
        </select></label>}
        {positionOnly ? <p>Lưu vị trí trước, sau đó chọn bộ thu dữ liệu cảm biến và kênh trong phần Kết nối thiết bị.</p> :
          selectSensorGateway ?
            <label>Sensor Gateway đã xuất kho<select required value={physicalSerialId} disabled={pending}
              onChange={event => setPhysicalSerialId(event.target.value)}>
              <option value="">Chọn thiết bị vật lý theo số sê-ri</option>
              {physicalOptions.map(device => <option key={device.serialId} value={device.serialId}>
                {device.name} · {device.sku} · Số sê-ri {device.serial}
              </option>)}
            </select></label> : <label>Mã nhận diện IoT<input required maxLength={100} value={hardware} onChange={e => setHardware(e.target.value)} /></label>}
        {!positionOnly && data.measurements.map(code => <label key={code}>Mã kênh · {code}<input required maxLength={100} value={channels[code] ?? ''}
          onChange={e => setChannels(old => ({ ...old, [code]: e.target.value }))} /></label>)}
        {linePoints.length > 0 && <label>Điểm AE đề xuất<select value={proposedPointKey} required
          onChange={event => setProposedPointKey(event.target.value)} disabled={Boolean(data?.proposedPointKey)}>
          <option value="">Chọn điểm đối chiếu</option>
          {plannedPoints.map(item => <option key={item.key} value={item.key}>
            {item.sku} · Điểm {linePoints.indexOf(item) + 1}
            {hasPosition(item) && ' · ' + item.latitude.toFixed(6) + ', ' + item.longitude.toFixed(6)}
          </option>)}
        </select></label>}
        {linePoints.length > 0 && plannedPoints.length === 0 && <p role="alert">Các điểm của dòng thiết bị này đã được đối chiếu.</p>}
        {mountedGateway && <p>Bộ thu trên thiết bị bay gắn trên UAV và dùng điểm cất/hạ cánh của UAV.</p>}
        {!mountedGateway && <>{hasPosition(planned) && <button type="button" className={button} onClick={() =>
          setPoint({ latitude: planned.latitude, longitude: planned.longitude })}>Dùng tọa độ đề xuất</button>}
        <div className="app-ui-grid">
          <label>Vĩ độ<input required type="number" step="any" min="-90" max="90" value={point.latitude}
            onChange={e => setPoint(old => ({ ...old, latitude: e.target.value }))} /></label>
          <label>Kinh độ<input required type="number" step="any" min="-180" max="180" value={point.longitude}
            onChange={e => setPoint(old => ({ ...old, longitude: e.target.value }))} /></label>
        </div>
        {!inline && positionMap}
        {rawGps && <p>GPS gốc: {rawGps.latitude.toFixed(6)}, {rawGps.longitude.toFixed(6)}</p>}
        {rawOutside && <p role="status">GPS gốc nằm ngoài ranh giới. Chọn vị trí xác nhận trong {isFarm ? 'Nông trại' : 'Khu vực'} và ghi lý do.</p>}
        {positionAdjusted && <label>Lý do điều chỉnh vị trí<textarea required maxLength={1000} value={positionReason}
          onChange={event => setPositionReason(event.target.value)} /></label>}
        {outside && <p role="alert">Vị trí xác nhận nằm ngoài {isFarm ? 'Nông trại' : 'Khu vực'}.</p>}</>}
        {!isFarm && !positionOnly && <label><input type="checkbox" checked={functional} onChange={e => setFunctional(e.target.checked)} /> Đã kiểm tra hoạt động tại chỗ</label>}
      </>}
      {type === 'fault' && <><label>Dự phòng cùng SKU<select value={replacement} onChange={e => setReplacement(e.target.value)}>
        <option value="">Cần cấp bổ sung</option>
        {spares.map(row => <option key={row.serialId} value={row.serialId}>
          {row.name} · {displaySerial(row.serial, spares.map(spare => spare.serial))}
        </option>)}
      </select></label><DeviceIdentifier label="Số sê-ri dự phòng đã chọn" value={spares.find(row => String(row.serialId) === replacement)?.serial} /></>}
      {type === 'crop-return' && <>
        <label>Kết quả kiểm tra khi nhập lại<select required value={returnCondition} onChange={e => setReturnCondition(e.target.value)}>
          <option value="">Chọn tình trạng thực nhận</option>
          <option value="good">Đã nhận và kiểm tra hoạt động đạt</option>
          <option value="damaged">Đã nhận, cần kiểm tra hoặc sửa chữa</option>
        </select></label>
        <label>Biên bản kiểm tra<textarea required maxLength={850} value={reason} onChange={e => setReason(e.target.value)} /></label>
      </>}
      {type === 'report' && <>
        {requirements.map(item => <fieldset key={item.setupId}>
          <legend>{({ Relocate: 'Di chuyển', Remove: 'Thu hồi', Replace: 'Thay thế' })[item.action]} {item.name} · {item.serial}</legend>
          <label>Kết quả trên thiết bị {item.serial}<textarea maxLength={2000}
            value={cropActions[item.setupId]?.note ?? ''}
            onChange={e => setAction(item.setupId, 'note', e.target.value)} /></label>
          {item.action === 'Relocate' && <div className="management-grid">
            <label>Vĩ độ mới<input type="number" min={-90} max={90} step="any" value={cropActions[item.setupId]?.latitude ?? ''}
              onChange={e => setAction(item.setupId, 'latitude', e.target.value)} /></label>
            <label>Kinh độ mới<input type="number" min={-180} max={180} step="any" value={cropActions[item.setupId]?.longitude ?? ''}
              onChange={e => setAction(item.setupId, 'longitude', e.target.value)} /></label>
          </div>}
        </fieldset>)}
        {requirements.length > 0 && !view.canComplete && <p>Lưu nháp để kiểm tra kết quả trên từng thiết bị.</p>}
        <p>{view.canComplete ? 'Kết quả: Lắp đặt hoàn thành' : 'Kết quả: Lắp đặt chưa hoàn thành'}</p>
        {!view.canComplete && <label>Lịch quay lại dự kiến<input type="datetime-local" required value={date} onChange={e => setDate(e.target.value)} /></label>}
        <button className={button} type="button" onClick={() => setPreview(value => !value)}>{preview ? 'Ẩn bản xem trước' : 'Xem trước báo cáo'}</button>
        {preview && <>{view.surveyGeometry && <InstallationBoundarySummary survey={view.surveyGeometry}
          geometry={view.actualGeometry} devices={view.devices} />}<DeviceGroups {...view} /><FaultList faults={view.faults} /><SpareSummary devices={view.devices} /></>}
      </>}
      {(type === 'setup' || type === 'report') && <label>Ghi chú<textarea maxLength={type === 'setup' ? 2000 : 4000} value={notes} onChange={e => setNotes(e.target.value)} /></label>}
      {(type === 'fault' || type === 'revise-schedule' || type === 'report' && !view.canComplete) && <label>
        {type === 'fault' ? 'Mô tả lỗi và kết quả kiểm tra' : 'Lý do'}
        <textarea maxLength={type === 'report' ? 4000 : 2000} required
          value={reason} onChange={e => setReason(e.target.value)} />
      </label>}
      {['arrive', 'fault', 'report'].includes(type) && <EvidenceImages vietnamese dropzone={type === 'arrive'}
        uploadIcon={type === 'arrive' ? <ArrivalUploadIcon /> : undefined} images={images} onChange={setImages} onBusyChange={setReadingImages} />}
      {error && <p role="alert">{error}</p>}
      <div className={type === 'arrive' ? 'site-work-progress__dialog-actions' : 'app-ui-actions'}>
        {(inline || type === 'arrive') && <button className={button} type="button" disabled={pending} onClick={close}>Hủy</button>}
        {type === 'report' && <button className={button} type="button" disabled={pending || readingImages}
          onClick={() => change('/reports/draft', reportBody(), 'PUT')}>Lưu nháp</button>}
        <button className={primary} disabled={pending || readingImages || type === 'setup' && !readySetup ||
          ['arrive', 'report'].includes(type) && !images.length}>{type === 'report' ? 'Gửi báo cáo' : 'Xác nhận'}</button>
      </div>
    </form>
  if (inline) return <div className="installation-workspace-columns">
    <section className="installation-workspace-map"><h2>Bản đồ đặt thiết bị</h2>
      {positionMap || <InstallationPlacementMap view={view} selectedZone="farm" />}
    </section>
    <section className="installation-workspace-panel"><h2>{title}</h2>{form}</section>
  </div>
  return <ManagementDialog title={title} onClose={close} closeLabel="Đóng" closeDisabled={pending}>
    {form}
  </ManagementDialog>
}
