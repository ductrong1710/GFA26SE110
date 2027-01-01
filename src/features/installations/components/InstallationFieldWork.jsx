import SupplementSchedule from './SupplementSchedule'
import { jobSearch } from '../utils/jobNavigation'
import TripChecklist from './TripChecklist'
import JobChecklist from './JobChecklist'
import { OpenGoogleMaps } from '../../../shared/components/GoogleMapLinkInput'
import { useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { clearPlacementDraft } from '../utils/installationPlacementDraft'
import ApiState from '../../../shared/components/ApiState'
import { VerificationEditor, VerificationTable } from '../../consultations/components/SurveyVerification'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import Icon from '../../../shared/components/Icon'
import InstallationBoundaryEditor from './InstallationBoundaries'
import { InstallationBoundarySummary } from './InstallationBoundarySummary.jsx'
import InstallationPlacementMap from './InstallationPlacementMap'
import ZonePlacement from './ZonePlacement'
import InstallationConnections from './InstallationConnections'
import AutomaticSetupStatus from './AutomaticSetupStatus'
import FarmDeviceLink from './FarmDeviceLink'
import InstallationTests from './InstallationTests'
import InstallationGroundTests from './InstallationGroundTests'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { displaySerial } from '../../../shared/utils/deviceIdentifier.js'
import InstallationRemediation from './InstallationRemediation'
import { DataTable, SectionCard } from '../../../shared/ui'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import { hasPosition } from '../utils/installationPlacement'
import '../../consultations/styles/consultation-detail.css'
import '../styles/installation-field-workspace.css'
import { actions, button, primary, setupWriteTimeout } from '../constants/fieldWork.js'
import { ReportVersionList, ArchivedFieldReport, ReportTestEvidence } from './FieldReportContent.jsx'
import { StockReturnDialog, WarehouseReturns } from './StockReturnDialog.jsx'
import { InstallationActualTimes, TripProgress } from './TripProgress.jsx'
import { DeviceGroups } from './InstallationDeviceGroups.jsx'
import { FaultDeviceCards, ShortageList, FaultList } from './FieldFaults.jsx'
import { ReturnVisitSchedule } from './ReturnVisitSchedule.jsx'
import { FieldDialog } from './FieldDialog.jsx'

export { ReportVersionList, FieldReportContent } from './FieldReportContent.jsx'

function farmMapUrl(job, survey, plan) {
  const address = job.survey?.address?.trim() || survey?.address?.trim() || job.farmLocation?.trim()
  if (/^https:\/\/(?:maps\.app\.goo\.gl\/|maps\.google\.com(?:\.vn)?\/|(?:www\.)?google\.com(?:\.vn)?\/maps(?:[/?]|$))/i.test(address)) return address
  const end = plan.outboundGeometry?.at(-1)
  const point = [[survey?.latitude, survey?.longitude], [end?.[1], end?.[0]]].find(([lat, lng]) =>
    Number.isFinite(lat) && Math.abs(lat) <= 90 && Number.isFinite(lng) && Math.abs(lng) <= 180)
  const query = point?.join(',') || address
  return query && 'https://www.google.com/maps/search/?api=1&query=' + encodeURIComponent(query)
}

export default function InstallationFieldWork({ job, onChanged, defaultWork = 'progress', progressOnly = false, showTravel = false, showChecklist = false, workspace = false, zonePlacement = false, placementSerialId, placementDraftKey }) {
  const path = '/api/installation-jobs/' + job.id + '/field-work'
  const jobLink = '/app/installation-jobs/' + job.id
  const [params, setParams] = useSearchParams()
  const devicesLink = jobLink + jobSearch(params, { work: 'devices' })
  const navigate = useNavigate()
  const openPlacement = device => navigate(jobLink + '/devices/' + device.serialId + '/placement' + jobSearch(params))
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000, { keepDataOnReload: true })
  const [dialog, setDialog] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [reportId, setReportId] = useState(null)
  const [faultZone, setFaultZone] = useState('')
  const [remediation, setRemediation] = useState(null)
  const [remediationSaved, setRemediationSaved] = useState(false)
  const [replacement, setReplacement] = useState(null)
  const [openingReplacement, setOpeningReplacement] = useState(false)
  const [connectionMessage, setConnectionMessage] = useState('')
  const [returnResult, setReturnResult] = useState(null)
  const [overviewZone, setSelectedZone] = useState(() => params.get('zone') ?? '')
  const [workspaceScope, setWorkspaceScope] = useState('')
  const [checklistTarget, setChecklistTarget] = useState(null)
  const verificationPanel = useRef(null)
  const workNav = useRef(null)
  const requested = params.get('work')
  const handledJump = useRef(null)
  useEffect(() => {
    if (!checklistTarget || requested !== checklistTarget.area || handledJump.current === checklistTarget) return
    // AppShell resets the main scroll container when the route changes.
    const frame = requestAnimationFrame(() => {
      handledJump.current = checklistTarget
      const firstAction = requested === 'verification' && verificationPanel.current?.querySelector('tbody button')
      if (firstAction) {
        firstAction.focus({ preventScroll: true })
        firstAction.scrollIntoView?.({ block: 'center', inline: 'nearest' })
      } else {
        workNav.current?.scrollIntoView?.({ block: 'start' })
      }
    })
    return () => cancelAnimationFrame(frame)
  }, [checklistTarget, requested])
  const [opened, setOpened] = useState(() => new Set(requested ? [requested] : []))
  useEffect(() => {
    if (requested) setOpened(previous => previous.has(requested) ? previous : new Set([...previous, requested]))
  }, [requested])
  const boundaryWorkspace = useRef({})
  const report = useApiQuery(path + '/reports/' + reportId, signal => api.request(path + '/reports/' + reportId, { signal }), reportId != null)
  const view = query.data
  const trip = view?.trips.at(-1)
  const basisReportId = view?.canReview && requested === 'tests' ? view.reports[0]?.id : null
  const basisPath = path + '/reports/' + basisReportId
  const basisReport = useApiQuery(basisPath, signal => api.request(basisPath, { signal }), basisReportId != null)

  function open(type, data) {
    setError('')
    setDialog({ type, data, revision: view.revision })
  }

  function goToWork(area) {
    setParams(previous => {
      const updated = new URLSearchParams(previous)
      updated.set('work', area === 'connections' ? 'devices' : area)
      return updated
    })
  }

  async function change(pathname, data = {}, method = 'POST', expectedRevision = dialog?.revision ?? view.revision) {
    if (pending) return
    setPending(true)
    setError('')
    try {
      const confirmingReplacement = dialog?.type === 'setup' && replacement?.replacementSerialId === dialog.data?.serialId
      const preparesDevices = (pathname === '/reports/draft' && (data.wiring != null || data.retryAutomaticSetup)) ||
        (pathname === '/connections/assign-uav' && data.confirmFarm)
      await api.request(path + pathname, {
        ...(preparesDevices && { timeout: setupWriteTimeout }),
        method, retry: false, toast: !confirmingReplacement, body: { ...data, expectedRevision },
      })
      if (placementSerialId != null) {
        clearPlacementDraft(placementDraftKey)
        navigate(devicesLink, { replace: true })
        return
      }
      if (pathname === '/trip/finish-return') setReturnResult({ tripId: trip.id, rows: data.stockReturns })
      setDialog(null)
      query.reload()
      onChanged?.()
    } catch (err) { setError(err.message) }
    finally { setPending(false) }
  }

  if (!view) return <ApiState vietnamese {...query} />
  const reportable = trip.installationStartedAt && (!trip.installationCompletedAt || view.status === 'REWORK')
  const checks = view.verification?.checks ?? []
  const completedIds = new Set(view.verification?.results.map(result => result.id))
  const missing = checks.filter(row => row.required && !completedIds.has(row.id))
  const missingVerification = missing.length > 0 && !(view.sampleBasis && view.inventorySample)
  const manual = missing.filter(row => row.kind !== 'boundary')
  const missingBoundary = missing.find(row => row.kind === 'boundary')
  const prioritized = [
    ...manual,
    ...checks.filter(row => row.kind !== 'boundary' && (!row.required || completedIds.has(row.id))),
    ...checks.filter(row => row.kind === 'boundary'),
  ]
  const installing = reportable && !trip.installationCompletedAt
  const edit = view.canWork && installing
  const openVerification = view.canWork && reportable ? (row, result) => open('verification', { row, result }) : undefined
  const verificationDialog = dialog?.type === 'verification' && openVerification && <ManagementDialog
    title={dialog.data.row.title} closeDisabled={pending} onClose={() => { if (!pending) setDialog(null) }}>
    <div className="management-drawer-body">
      <VerificationEditor key={dialog.data.row.id} {...dialog.data} {...{ pending, error }}
        save={result => change('/reports/draft', { ...view.draft, complete: false, verification: [result] }, 'PUT')} />
    </div>
  </ManagementDialog>
  const outsideDevices = view.devices.filter(device => {
    const boundary = device.zoneId == null ? view.farmBoundary : view.zones.find(zone => zone.id === device.zoneId)?.boundary
    return boundary && hasPosition(device) && !isPointInsidePolygon(device, boundary)
  })
  const next = view.canReturnFromException ? (trip.returnStartedAt ? 'finish-return' : 'start-return')
    : !trip.departedAt ? (view.status === 'READY_TO_TRAVEL' ? 'depart' : null)
    : !trip.arrivedAt ? 'arrive' : !trip.installationStartedAt ? 'start-installation'
      : !trip.installationCompletedAt ? null : !trip.returnStartedAt ? 'start-return'
        : !trip.returnedAt ? 'finish-return' : null
  const waiting = view.faults.filter(fault => !fault.replacementSerial && fault.requested && !fault.reserved)
  const latest = view.reports[0]
  const tripReport = view.reports.find(row => row.tripId === trip.id)
  const spares = view.devices.filter(device => device.lineId == null)
  const spareSerials = spares.map(device => device.serial).filter(Boolean)
  const canReceive = view.canReview && view.trips.some(trip => trip.returnedAt)
  const separateVerification = !view.canReview && Boolean(view.verification?.checks.length)
  const devicePages = [
    ...(separateVerification ? [['verification', 'Xác minh khảo sát']] : []),
    ['devices', 'Lắp đặt thiết bị'],
  ]
  const groups = view.canReview ? [['progress', 'Tiến độ'], ['devices', 'Thiết bị'], ['tests', 'Kết quả kiểm thử'], ['reports', 'Báo cáo']] :
    [['progress', 'Tiến độ'],
      ...(trip.departedAt || trip.arrivedAt || view.status === 'READY_TO_TRAVEL' ? devicePages : []),
      ...(trip.installationStartedAt ? [['tests', 'Kiểm thử']] : []),
      ['issues', 'Sự cố và dự phòng'], ['reports', 'Báo cáo']]
  const visibleGroups = progressOnly ? groups.filter(([id]) => id === 'progress') : groups
  const desired = requested === 'verification' && !separateVerification ? 'devices' : requested ?? defaultWork
  const group = visibleGroups.some(([id]) => id === desired) ? desired : 'progress'
  const show = key => group === (view.canReview && key === 'issues' ? 'devices' : key)
  const showVerification = show(separateVerification ? 'verification' : 'devices')
  const mapsUrl = farmMapUrl(job, view.surveyGeometry, trip.plan)
  const workspaceLink = jobLink + '/field-workspace' + jobSearch(params)

  const linkFarm = edit && view.canLinkFarm
  const zoneSetup = edit && view.requiresActualBoundary && view.zones.length > 0
  const zoneFilter = zonePlacement ? params.get('zone') : overviewZone
  const selectedZone = view.zones.some(zone => String(zone.id) === zoneFilter) ? zoneFilter : ''
  const zoneQuery = jobSearch(params, { zone: selectedZone })
  if (zonePlacement) return <div className="installation-field-workspace">
    {zoneSetup ? <ZonePlacement {...{ view, path, pending, setPending, workspaceLink, openPlacement }}
      scope={selectedZone} setScope={id => setParams(jobSearch(params, { zone: id }), { replace: true })}
      onFault={device => open('fault', device)} reload={query.reload} />
      : <p role="alert">Công việc chưa sẵn sàng để xác nhận vị trí thiết bị.</p>}
    {dialog?.type === 'fault' && <FieldDialog {...{ dialog, view, pending, error, change }} close={() => setDialog(null)} />}
  </div>
  if (placementSerialId != null) {
    const device = view.devices.find(row => String(row.serialId) === placementSerialId && row.lineId != null)
    const isFarm = device?.zoneId == null
    const farmFaultReplacement = isFarm && view.faults.some(fault => fault.replacementSerial === device?.serial)
    const remote = view.remoteSetupSerialIds?.includes(device?.serialId)
    const allowed = device && view.canWork && (installing || remote) && (!isFarm || view.canConfigureFarm || farmFaultReplacement)
    const actual = view.actualGeometry
    const confirmedBoundary = shape => shape?.confirmedOnSite ? shape.boundary : null
    const farmBoundary = confirmedBoundary(actual?.farm) ??
      (view.surveyGeometry?.farmReadOnly && actual?.farm?.method === 'OFFICIAL' ? actual.farm.boundary : null)
    const actualView = { ...view, farmBoundary, zones: view.zones.map(zone => ({
      ...zone, boundary: confirmedBoundary(actual?.zones?.find(item => item.zoneId === zone.id)?.shape),
    })) }
    const boundary = isFarm ? farmBoundary : actualView.zones.find(zone => zone.id === device.zoneId)?.boundary
    const needsBoundary = device?.deploymentRole !== 'UAV_GATEWAY'
    return <div className="installation-field-workspace">
      <header><h1>Xác nhận vị trí lắp đặt</h1></header>
      {!allowed ? <p role="alert">Thiết bị không khả dụng để xác nhận vị trí trong nhiệm vụ này.</p>
        : needsBoundary && !boundary ? <section className="installation-workspace-panel">
          <p role="status">Cần hoàn tất và lưu ranh giới thực đo của {isFarm ? 'Farm' : 'Zone này'} trước khi xác nhận vị trí thiết bị.</p>
          <Link className={button} to={workspaceLink}>Mở trang đo ranh giới</Link>
        </section> : <FieldDialog key={placementDraftKey} inline draftKey={placementDraftKey} dialog={{ type: 'setup', data: device }} view={actualView}
          {...{ pending, error, change }} close={() => { clearPlacementDraft(placementDraftKey); navigate(devicesLink) }} />}
    </div>
  }

  if (workspace) {
    if (!view.canWork || !reportable || !view.surveyGeometry)
      return <p role="status">Không gian thực địa mở cho KTV được phân công khi nhiệm vụ đang lắp đặt và có hồ sơ khảo sát.</p>
    const boundaryZones = view.surveyGeometry.zones
    const target = params.get('zone')
    const initialScope = boundaryZones.some(row => String(row.id) === target) ? target : null
    const scope = workspaceScope || initialScope || (view.surveyGeometry.farmReadOnly ? String(boundaryZones[0]?.id ?? 'farm') : 'farm')
    const farmScope = scope === 'farm'
    const checks = view.verification?.checks.filter(row => farmScope ? row.zoneId == null : String(row.zoneId) === scope) ?? []
    const mapZone = farmScope ? 'farm' : scope
    const scopeControl = <label className="installation-workspace-scope">Phạm vi làm việc
        <select value={scope} disabled={pending} onChange={event => {
          setWorkspaceScope(event.target.value); setDialog(null); setError('')
        }}>
          <option value="farm">Toàn Farm</option>
          {boundaryZones.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
        </select>
      </label>
    return <div className="installation-field-workspace">
      <header>
        <h1>Đo và xác minh ranh giới</h1>
      </header>
      {(view.requiresActualBoundary && !(farmScope && view.surveyGeometry.farmReadOnly)
        ? <InstallationBoundaryEditor key={scope} workspaceLayout scope={scope} scopeControl={scopeControl} workspace={boundaryWorkspace}
            draftKey={`installation-boundary:${job.technicianId}:${job.id}:${trip.id}`}
            {...{ view, pending, error }} onSave={geometry => change('/reports/draft', { ...view.draft, complete: false, geometry }, 'PUT')} />
        : <section className="installation-workspace-map">
          <h2>Ranh giới tham chiếu</h2>
          {scopeControl}
          <p>Phạm vi này sử dụng ranh giới hiện có theo hồ sơ nhiệm vụ.</p>
          <InstallationPlacementMap view={view} selectedZone={mapZone} />
        </section>)}
      {checks.length > 0 && <section className="installation-workspace-panel">
        <h2>Đối chiếu kết quả khảo sát</h2>
        <VerificationTable verification={{ ...view.verification, checks }} technicianStatus edit={openVerification} />
      </section>}
      {verificationDialog}
    </div>
  }

  return <>
    <ApiState vietnamese {...query} />
    {showTravel && <TripChecklist key={job.id + ':' + trip.id} job={job} trip={trip} />}
    {showChecklist && <InstallationChecklist view={view} trip={trip} progress={job.revision === view.revision ? job.progress : null}
      latest={latest} selected={group} manualCount={manual.length} goToWork={goToWork}
      onSelect={view.canWork && reportable ? area => {
        if (area === 'boundary' && view.surveyGeometry) {
          navigate(jobLink + '/field-workspace' + jobSearch(params, { zone: missingBoundary?.zoneId }))
          return
        }
        const target = area === 'boundary' ? 'devices' : area
        if (requested !== target) goToWork(target)
        setChecklistTarget(previous => ({
          area: target,
          pageReset: (previous?.pageReset ?? 0) + (target === 'verification' ? 1 : 0),
        }))
      } : undefined}
      returnAction={view.canWork && !show('progress') && ['start-return', 'finish-return'].includes(next) &&
        <button type="button" className={primary} onClick={() => open(next)}>{actions[next]}</button>} />}
    {visibleGroups.length > 1 && <nav ref={workNav} className="app-ui installation-work-nav" aria-label="Khu vực công việc lắp đặt">
      {visibleGroups.map(([id, label]) => <button key={id} type="button" className={button} aria-current={show(id) ? 'page' : undefined}
        onClick={() => goToWork(id)}>{label}</button>)}
    </nav>}
    {show('progress') &&
    <SectionCard className="site-work-progress installation-trip-card" title={<span className="site-work-progress__title">
      <Icon name="route" size={17} />Tiến độ công tác lắp đặt
    </span>} actions={<>
      {mapsUrl && <OpenGoogleMaps href={mapsUrl} />}
      {view.canWork && next && <button type="button" className={primary}
        disabled={next === 'depart' && job.schedule != null && (!job.schedule.canDepart ||
          !job.schedule.allowedActions.includes('DEPART') || job.schedule.scheduleRevision !== view.revision)}
        onClick={() => open(next)}>{actions[next]}</button>}
    </>}>
      <TripProgress trip={trip} serverTime={view.serverTime} />
      {returnResult?.tripId === trip.id && <p role="status">Đã xác nhận về trụ sở.
        {' '}{returnResult.rows.filter(row => row.condition === 'good').length} thiết bị còn tốt mang về,
        {' '}{returnResult.rows.filter(row => row.condition === 'damaged').length} thiết bị chờ kiểm tra,
        {' '}{returnResult.rows.filter(row => row.condition === 'missing').length} chưa thu hồi.</p>}
      {view.trips.length > 1 && <details><summary>Lịch sử chuyến công tác</summary>
        {view.trips.slice(0, -1).map(previous => <TripProgress key={previous.id} trip={previous} serverTime={view.serverTime} archived />)}
      </details>}
    </SectionCard>}

    {!show('progress') && trip.arrivedAt && <InstallationActualTimes trip={trip} serverTime={view.serverTime} />}

    {view.verification && (showVerification || (separateVerification && opened.has('verification'))) &&
      <div ref={verificationPanel} hidden={!showVerification}>
        <SectionCard title="Xác minh thông tin khảo sát" actions={separateVerification && view.requiresActualBoundary && openVerification &&
          <Link className={button} to={workspaceLink}>Đo và xác minh ranh giới</Link>}>
          <VerificationTable key={job.id + ':' + (checklistTarget?.pageReset ?? 0)} installationTable clientPageSize={5}
            verification={separateVerification ? { ...view.verification, checks: prioritized } : view.verification} edit={openVerification} />
        </SectionCard>
      </div>}

    {show('devices') && <>
    {!view.requiresActualBoundary && reportable && view.canWork && view.surveyGeometry &&
      <Link className={primary} to={workspaceLink}>Đo và xác minh ranh giới</Link>}
    {replacement && !(view.canLinkFarm && replacement.zoneId == null) && <SectionCard title="Xác nhận thiết bị thay thế">
      <DeviceIdentifier label="Số sê-ri mới" value={replacement.replacementSerial} />
      <p>Xác nhận vị trí và đấu nối trước khi kiểm thử lại.</p>
      {zoneSetup ? <Link className={button} to={jobLink + '/devices/placement' + jobSearch(params, { zone: replacement.zoneId })}>Xác nhận vị trí và đấu nối</Link> :
      <button type="button" className={button} disabled={!edit || !view.devices.some(device => device.serialId === replacement.replacementSerialId)}
        onClick={() => open('setup', view.devices.find(device => device.serialId === replacement.replacementSerialId))}>Xác nhận vị trí</button>}
      {!zoneSetup && view.devices.some(device => device.serialId === replacement.replacementSerialId && device.positionConfirmed) && <>
        <p>Đã xác nhận vị trí số sê-ri mới.</p>
        <button type="button" className={button} onClick={() => setOpeningReplacement(true)}>Xác nhận kết nối</button>
      </>}
      <button type="button" className={button} onClick={() => goToWork('tests')}>Quay lại kiểm thử</button>
    </SectionCard>}
    {view.requiresActualBoundary && view.canWork && reportable && <SectionCard title="Thiết lập ranh giới thực tế"
      actions={<Link className={button} to={workspaceLink}>Đo và xác minh ranh giới</Link>}>
      <InstallationBoundarySummary survey={view.surveyGeometry} geometry={view.actualGeometry} showMap={false} />
      {outsideDevices.length > 0 && <p role="alert">Cần kiểm tra lại các số sê-ri nằm ngoài ranh giới: {outsideDevices.map(device => device.serial).join(', ')}.</p>}
    </SectionCard>}

    {(view.status === 'READY_TO_TRAVEL' || trip.departedAt || zoneSetup) && <SectionCard className="installation-overview"
      title="Tổng quan vị trí lắp đặt"
      description={view.canReview || !job.farmName || view.surveyGeometry?.farmName !== job.farmName
        ? view.surveyGeometry?.farmName ?? job.farmName : undefined}
      actions={<><label className="installation-workspace-scope">Phạm vi hiển thị
        <select value={selectedZone} onChange={event => setSelectedZone(event.target.value)}>
          <option value="">Toàn nông trại</option>
          {view.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
        </select>
      </label>
      {zoneSetup && <Link className={primary} to={jobLink + '/devices/placement' + zoneQuery}>
        Xác nhận vị trí lắp đặt thiết bị
      </Link>}</>}>
      {view.sampleBasis && !view.samplePreviewId && view.canCreateSample &&
        <p className="test-config-changed" role="status">Cấu hình đã thay đổi. Vui lòng tạo lại dữ liệu mẫu.{' '}
          <button type="button" className={primary} onClick={() => goToWork('tests')}>Mở kiểm thử</button></p>}
      <FieldOverview view={view} path={path} selectedZone={selectedZone} onZoneSelect={setSelectedZone} />
      {edit && view.canCreateSample && <div className="app-ui-actions">
        <strong>Development</strong>
        {view.sampleBasis && view.canComplete
          ? <button type="button" className={primary} onClick={() => goToWork('reports')}>Lập báo cáo với dữ liệu mẫu</button>
          : <button type="button" className={button} onClick={() => goToWork('tests')}>Đến phần tạo dữ liệu mẫu</button>}
      </div>}
      {zoneSetup && trip.installationStartedAt && <AutomaticSetupStatus view={view} jobId={job.id}
        selectedZone={selectedZone} pending={pending} onTests={() => goToWork('tests')}
        retry={() => change('/reports/draft', { retryAutomaticSetup: true, complete: false }, 'PUT')} />}
    </SectionCard>}

    {linkFarm && <SectionCard title="Thiết bị cấp nông trại">
      <FarmDeviceLink key={job.id + ':' + view.revision} {...{ view, pending, change }}
        onFault={device => open('fault', device)} />
    </SectionCard>}
    {trip.arrivedAt && (!zoneSetup || (!linkFarm && view.requirements.some(line => line.equipmentScope === 'FARM'))) &&
    <SectionCard title={zoneSetup ? 'Thiết bị cấp nông trại' : 'Thiết bị lắp đặt'}>
      <DeviceGroups {...view} hideFarm={linkFarm} selectedZone={zoneSetup ? 'farm' : selectedZone} onSetup={edit || view.remoteSetupSerialIds != null ? openPlacement : undefined}
        farmSetupSerials={view.canConfigureFarm && edit
          ? view.devices.filter(device => device.equipmentScope === 'FARM' && device.lineId != null).map(device => device.serial)
          : view.faults.map(fault => fault.replacementSerial).filter(Boolean)}
        showFarmAcrossZones onFault={edit ? device => open('fault', device) : undefined} />
    </SectionCard>}

    </>}
    {!view.requiresActualBoundary && trip.installationStartedAt && (show('devices') || opened.has('devices')) && <div hidden={!show('devices')}>
      <InstallationConnections activeTab={show('devices')} jobId={job.id} revision={view.revision}
      farmName={view.surveyGeometry?.farmName ?? job.farmName} zones={view.zones} selectedZone={selectedZone}
      devices={view.devices} onCheckGateway={edit && !zoneSetup ? openPlacement : undefined}
      wiring={view.draft?.wiring ?? view.wiring ?? []} onSaveWiring={edit && !zoneSetup ? wiring =>
        change('/reports/draft', { ...view.draft, complete: false, wiring }, 'PUT') : undefined} wiringPending={pending} wiringError={error}
      replacementGateway={replacement?.gateway}
      replacementSerialId={replacement?.replacementSerialId}
      openReplacement={openingReplacement && show('devices')} onCloseReplacement={() => setOpeningReplacement(false)}
      savedMessage={connectionMessage}
      onSaved={message => { setConnectionMessage(message); query.reload(); onChanged?.() }} />
    </div>}
    {view.canReview && show('tests') && <SectionCard title="Kết quả kiểm thử của báo cáo">
      <ApiState vietnamese {...basisReport} />
      {basisReport.data ? <ReportTestEvidence tests={basisReport.data.tests} basisId={basisReport.data.basisTestId} /> :
        basisReportId == null && <p>Chưa có phiên bản báo cáo để đối chiếu kết quả.</p>}
    </SectionCard>}
    {!view.canReview && trip.installationStartedAt && (show('tests') || opened.has('tests')) && <div hidden={!show('tests')}>
      {show('tests') && view.canWork && view.canLinkFarm && <InstallationGroundTests
        key={job.id + ':' + trip.id} path={path + '/ground-tests'} view={view}
        canPrepare={edit && view.status === 'IN_PROGRESS' && !view.farmLinked}
        onDevices={() => goToWork('devices')} />}
      <InstallationTests activeTab={show('tests')} jobId={job.id} revision={view.revision} requiresMount={view.canLinkFarm && !view.farmLinked}
        canCreateSample={view.canCreateSample} onSampleSaved={query.reload} field={view}
        canWork={edit} farmName={view.surveyGeometry?.farmName ?? job.farmName} farmBoundary={view.farmBoundary}
        activeSensors={new Set(view.devices.filter(device => device.positionConfirmed).map(device => device.serialId))}
        onReport={() => goToWork('reports')}
        onRemediate={target => {
          setRemediationSaved(false)
          setRemediation(target)
          setParams(previous => {
            const updated = new URLSearchParams(previous)
            updated.set('work', 'issues')
            return updated
          })
        }} />
    </div>}

    {trip.installationStartedAt && (show('issues') || remediation) && <div hidden={!show('issues')}>
      {remediationSaved && <p role="status">Đã lưu xử lý sự cố.</p>}
      {replacement && <div className="app-ui">
        <DeviceIdentifier label="Số sê-ri mới" value={replacement.replacementSerial} />
        <p>Cần xác nhận lại cấu hình.</p>
        <button type="button" className={button} onClick={() => {
          setSelectedZone(String(replacement.zoneId ?? ''))
          goToWork('devices')
        }}>Xác nhận vị trí và kết nối</button>
      </div>}
      <InstallationRemediation jobId={job.id} revision={view.revision} canWork={edit} visible={show('issues')}
        target={remediation} onSelect={setRemediation} devices={view.devices} spares={spares} farmBoundary={view.farmBoundary}
        onSaved={(entry, zoneId, gateway) => {
          if (entry?.replacementSerialId) setReplacement({ ...entry, zoneId, gateway })
          setRemediationSaved(true)
          query.reload()
          onChanged()
        }} />
    </div>}
    {show('issues') &&
    <SectionCard title="Thiết bị dự phòng, thiết bị lỗi và cấp bổ sung">
      {!view.canReview && edit && <details><summary>Chọn thiết bị cần báo lỗi</summary>
        <label>Khu vực có thiết bị lỗi<select value={faultZone} onChange={event => setFaultZone(event.target.value)}>
          <option value="">Chọn khu vực</option>
          {view.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
          {(view.canLinkFarm || view.canConfigureFarm) && <option value="FARM">Dùng chung cấp nông trại</option>}
        </select></label>
        {faultZone && <FaultDeviceCards devices={view.devices.filter(row => row.lineId != null &&
          (faultZone === 'FARM' ? row.zoneId == null : String(row.zoneId) === faultZone))}
          path={path} onFault={device => open('fault', device)} />}
      </details>}
      <WarehouseReturns key={view.revision} {...{ view, pending, change, error }} />
      <h3 className="installation-stock-heading">Thiết bị dự phòng còn lại</h3>
      {spares.length ? <DataTable vietnamese className="installation-spares" rows={spares.map(x => ({ ...x, id: x.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị', render: (name, row) => <>
          <span>{name}</span>{' '}
          {row.sku && <small className="spare-sku">SKU · {row.sku}</small>}
        </> },
        { key: 'serial', header: 'Số sê-ri', render: serial => <DeviceIdentifier key={serial} inline label="Số sê-ri" value={serial}
          ambiguous={serial && displaySerial(serial, spareSerials) === serial} /> },
        ...(view.canReview ? [{ key: 'receipt', header: 'Hoàn kho', render: (_, row) => canReceive
          ? <button className={button} type="button" onClick={() => open('receive', row)}>Xác nhận đã nhận lại</button>
          : <span className="spare-return-waiting">Chờ KTV về trụ sở</span> }] : []),
      ]} /> : <p>Không còn thiết bị dự phòng đã xuất.</p>}
      <FaultList faults={view.faults.map(fault => view.warehousePending?.some(row => row.serialId === fault.serialId)
          ? { ...fault, needsReceipt: false } : fault)} onReceive={canReceive ? row => open('receive', row) : null} />
      {view.cropWarehouseReturns?.length > 0 && <>
        <h3>Thiết bị chuyển cây chờ nhập lại kho</h3>
        <ul>{view.cropWarehouseReturns.map(row => <li key={row.serialId}>{row.name} · Số sê-ri {row.serial}{' '}
          <button className={button} type="button" onClick={() => open('crop-return', row)}>Xác nhận thực nhận</button>
        </li>)}</ul>
      </>}
      {view.status === 'WAITING_SUPPLEMENT' && view.supplementScope && <ShortageList rows={view.supplementScope} zones={view.zones} />}
      {view.status === 'WAITING_SUPPLEMENT' && !view.supplementScope && <p role="status">{waiting.length
        ? 'Còn ' + waiting.length + ' thiết bị chưa giữ được. Kho sẽ ưu tiên cấp theo thời điểm xác nhận.'
        : 'Đã giữ đủ thiết bị bổ sung hoặc chuyến sau chỉ cần hoàn tất kiểm tra.'}</p>}
      {view.canReview && !view.supplementSchedule && view.status === 'WAITING_SUPPLEMENT' && view.supplementScope && tripReport?.status === 'APPROVED' && <button className={button}
        type="button" onClick={() => open('revise-schedule', tripReport)}>Yêu cầu xác nhận lại giờ hẹn</button>}
    </SectionCard>}

    {view.supplementSchedule && ['WAITING_SUPPLEMENT', 'REPORT_SUBMITTED'].includes(view.status) && (show('issues') || show('reports')) &&
      <SupplementSchedule job={job} view={view} onSaved={() => { query.reload(); onChanged() }} />}
    {!view.supplementSchedule && (view.canReview || view.canWork) && view.status === 'WAITING_SUPPLEMENT' && trip.returnedAt &&
      <ReturnVisitSchedule key={[job.id, trip.id, tripReport?.id, tripReport?.revision].join(':')}
        path={path} visible={show('issues') || show('reports')} job={job} view={view} report={tripReport}
        canSchedule={view.canReview && (Boolean(view.supplementScope) || !waiting.length)}
        onSaved={() => { query.reload(); onChanged() }} />}

    {show('reports') && <SectionCard title="Báo cáo theo chuyến" actions={view.canWork && reportable &&
      <button className={primary} type="button" disabled={view.reportReadiness?.canSubmit === false || view.canComplete && missingVerification}
        onClick={() => open('report')}>{view.status === 'REWORK' ? 'Chỉnh sửa và gửi lại báo cáo' :
          view.canComplete ? 'Lập báo cáo hoàn thành' : 'Lập báo cáo chưa hoàn thành'}</button>}>
      {view.canWork && reportable && trip.number > 1 && view.reports.some(row => row.tripId !== trip.id) &&
        <div className="report-continuation">
          <strong>Chuyến {trip.number} · Tiếp tục lắp đặt</strong>
          <p>Dữ liệu ranh giới, thiết bị và cấu hình đã lưu được sử dụng lại. Cập nhật các mục còn thiếu hoặc sai trong khu vực công việc, rồi gửi báo cáo mới. Báo cáo cũ vẫn giữ trong lịch sử.</p>
        </div>}
      {view.status === 'REWORK' && latest?.reviewNote && <p role="status"><strong>Quản trị viên yêu cầu chỉnh sửa</strong> · {latest.reviewNote}</p>}
      {view.sampleBasis && <p role="status"><strong>Dữ liệu mẫu.</strong> Báo cáo dùng kết quả mô phỏng {view.inventorySample ? 'từ thiết bị đã cấp phát' : 'theo cấu hình đã lắp'}. Thanh toán qua PayOS vẫn dùng tiền thật.</p>}
      {view.sampleBasis && view.canWork && <DeviceGroups {...view} hideFarm showDeviceMaps={false} />}
      {view.reportReadiness && <ReportReadiness view={view} goToWork={goToWork} />}
      {view.canWork && reportable && view.canComplete && missingVerification && <p role="status">Hoàn tất các mục xác minh bắt buộc trước khi gửi báo cáo hoàn chỉnh.</p>}
      {view.reports.length ? <ReportVersionList rows={view.reports} trips={view.trips} action={row =>
        view.canReview ? <Link className={primary} to={'/app/installation-reports/' + job.id + '/' + row.id}>Xem báo cáo <Icon name="arrowRight" size={18} /></Link>
          : <button className={primary} type="button" onClick={() => setReportId(row.id)}>Xem báo cáo <Icon name="arrowRight" size={18} /></button>} />
        : <p className="installation-report-empty">Chưa có báo cáo đã gửi.</p>}
    </SectionCard>}

    {reportId != null && !dialog && <ManagementDialog title="Báo cáo lắp đặt" className="archived-field-report-dialog" onClose={() => setReportId(null)} closeLabel="Đóng">
      <ApiState vietnamese {...report} />
      {report.data && <ArchivedFieldReport key={report.data.report.id} data={report.data} serverTime={view.serverTime} />}
    </ManagementDialog>}

    {dialog?.type === 'finish-return' && <StockReturnDialog rows={view.stockReturns ?? []} retained={view.stockRetainedAtFarm ?? 0} {...{ job, pending, error }}
      save={stockReturns => change('/trip/finish-return', { stockReturns })} close={() => setDialog(null)} />}
    {verificationDialog}
    {dialog && !['boundary', 'verification', 'finish-return'].includes(dialog.type) && <FieldDialog key={dialog.type + ':' + (dialog.data?.serialId ?? '')} {...{ dialog, view, pending, error, change }} jobId={job.id}
      close={() => setDialog(null)} />}
  </>
}

function FieldOverview({ view, path, ...scope }) {
  const needsPins = view.requiresActualBoundary && view.draft?.wiring == null && !view.wiring?.length &&
    view.devices.some(device => device.sensorGatewayId != null && device.setupId != null)
  const connections = useApiQuery(path + '/connections:' + view.revision,
    signal => api.request(path + '/connections', { signal, toast: false }), needsPins)
  return <InstallationPlacementMap view={view} connections={connections.data} installedOnly {...scope} />
}

function ReportReadiness({ view, goToWork }) {
  const { reportReadiness: ready, sampleBasis, canComplete } = view
  const required = view.requirements.reduce((sum, line) => sum + line.quantity, 0)
  const message = canComplete ? 'Đủ điều kiện báo cáo hoàn thành' : reportReason(view)
  return <div className="installation-readiness">
    <div className={canComplete ? 'report-notice complete' : 'report-notice'}>
      {message && <strong>{message}</strong>}
      {view.canWork && ready.workArea && <button className={button} type="button"
        onClick={() => goToWork(ready.workArea)}>{ready.workArea === 'tests' ? 'Mở kiểm thử' : 'Mở thiết bị'}</button>}
    </div>
    <dl className="report-counts">
      <div><dt>Đã xác nhận lắp đặt</dt><dd><strong>{ready.installed}/{required}</strong> thiết bị</dd></div>
      <div><dt>{sampleBasis ? 'Dữ liệu giả lập' : 'Kiểm thử toàn nông trại'}</dt>
        <dd>{ready.total != null ? <><strong>{ready.passed}/{ready.total}</strong> {sampleBasis ? 'cảm biến nhận dữ liệu mẫu' : 'cảm biến đạt'}</> : 'Chưa có kết quả'}</dd>
      </div>
    </dl>
    {ready.unresolved > 0 && <p className="report-unresolved">{ready.unresolved} cảm biến chưa đạt trong lần kiểm thử mới nhất</p>}
    <h3>Lịch sử xử lý sự cố</h3>
    <dl className="report-incident-counts">
      <div><dt>Sửa chữa</dt><dd>{ready.repairs ?? 0}</dd></div>
      <div><dt>Thay thế</dt><dd>{ready.replacements ?? 0}</dd></div>
      <div><dt>Từng ghi nhận chưa khắc phục</dt><dd>{ready.historicalUnresolved ?? 0}</dd></div>
    </dl>
  </div>
}

function reportReason(view) {
  const ready = view.reportReadiness
  if (view.canReview && view.boundaryProgress?.complete && !view.actualGeometry && ready?.workArea === 'devices') {
    return ready.installed < view.requirements.reduce((sum, line) => sum + line.quantity, 0)
      ? 'KTV cần xác nhận các thiết bị còn lại.'
      : 'Chờ KTV gửi báo cáo để đối chiếu ranh giới thực tế.'
  }
  return ready?.reason
}

function InstallationChecklist({ view, trip, progress, latest, manualCount, goToWork, returnAction, selected, onSelect }) {
  const ready = view.reportReadiness
  const handover = progress?.stage === 'HANDOVER' || Boolean(trip.installationCompletedAt && view.status !== 'REWORK')
  const outcome = { Accepted: 'Đã đồng ý', Disputed: 'Có phản ánh', Open: 'Chờ phản hồi' }
  const result = value => value == null ? 'Chưa có dữ liệu' : value ? 'Đã xác nhận' : 'Chưa xác nhận'
  const checks = view.verification?.checks.filter(item => item.required && item.kind !== 'boundary') ?? []
  const required = view.requirements.reduce((sum, line) => sum + line.quantity, 0)
  const boundary = view.boundaryProgress?.complete ?? (view.actualGeometry?.farm?.boundary &&
    (view.actualGeometry.farm.confirmedOnSite || view.actualGeometry.farm.method === 'OFFICIAL') &&
    view.zones.every(zone => view.actualGeometry.zones?.some(entry => entry.zoneId === zone.id &&
      entry.shape?.confirmedOnSite && entry.shape.boundary)))
  const readings = view.devices.filter(device => device.readings?.some(reading =>
    reading.measuredAt && reading.value != null)).length
  const rows = handover ? [
    { name: 'Báo cáo', done: latest?.complete, active: !latest?.complete, text: latest ? (latest.complete ? 'Đã gửi bản hoàn thành' : 'Đã gửi bản chưa hoàn thành') : 'Chưa gửi' },
    { name: 'Admin duyệt', done: latest?.status === 'APPROVED', active: Boolean(latest),
      text: { APPROVED: 'Đã duyệt', RETURNED: 'Cần sửa' }[latest?.status] ?? (latest ? 'Chờ duyệt' : 'Chưa gửi') },
    { name: 'Nghiệm thu', done: progress?.acceptance === 'Accepted', active: Boolean(progress?.acceptance), text: outcome[progress?.acceptance] ?? 'Chưa có kết quả' },
    { name: 'Chuyến công tác', done: trip.returnedAt, active: true, text: trip.returnedAt ? 'Đã về trụ sở' : trip.returnStartedAt ? 'Đang trở về' : 'Chưa về trụ sở' },
    { name: 'Đối soát kho', done: trip.returnedAt && progress?.outstandingReturns === 0, active: Boolean(trip.returnedAt),
      text: progress?.outstandingReturns > 0 ? progress.outstandingReturns + ' serial cần kiểm tra'
        : !trip.returnedAt ? 'Chờ bàn giao khi về' : progress ? 'Không còn serial chờ trả' : 'Đang đối chiếu' },
    { name: 'Hợp đồng / phụ lục', done: progress?.contractConfirmed, active: progress?.contractConfirmed === false, text: result(progress?.contractConfirmed) },
    { name: 'Thanh toán', done: progress?.paymentVerified, active: progress?.paymentVerified === false, text: result(progress?.paymentVerified) },
    { name: 'Kích hoạt', done: progress?.activated, text: progress?.activated ? 'Đã ghi nhận kích hoạt' : result(progress?.activated) },
  ] : [
    ...(checks.length ? [{ id: 'verification', name: 'Xác minh thực địa', done: !manualCount, active: true,
      text: manualCount ? 'Còn ' + manualCount + ' mục' : 'Đã ghi nhận đủ mục' }] : []),
    ...(view.requiresActualBoundary ? [{ id: 'boundary', name: 'Ranh giới thực địa', done: boundary, active: true,
      text: boundary ? 'Đã có ranh giới xác nhận' : 'Cần kiểm tra nông trại và khu vực' }] : []),
    { id: 'devices', name: 'Vị trí thiết bị', done: required > 0 && ready?.installed >= required, active: Boolean(ready),
      text: ready ? ready.installed + '/' + required + ' đã xác nhận' : 'Chưa có dữ liệu' },
    ...(ready?.total === 0 ? [] : [{ id: 'tests', name: 'Kết quả kiểm thử', done: ready?.total > 0 && ready.passed === ready.total,
      active: ready?.total > 0, text: ready?.total != null ? ready.passed + '/' + ready.total + ' cảm biến đạt' : 'Chưa có kết quả tổng hợp' }]),
    { id: 'issues', name: 'Sự cố', done: ready?.unresolved === 0, active: Boolean(ready?.unresolved),
      text: ready ? ready.unresolved + ' cảm biến chưa đạt' : 'Xem chi tiết sự cố' },
  ]
  return <>
    <JobChecklist title={handover ? 'Đối chiếu bàn giao' : 'Việc cần kiểm tra tại vườn'} rows={rows} actions={returnAction}
      selected={selected} onSelect={handover ? undefined : onSelect} />
    {!handover && <p>Kết nối và cấu hình · Xem đăng ký, chân nối và phản hồi từng thiết bị. Số liệu cảm biến · {readings} thiết bị có dữ liệu đo{view.sampleBasis && ' giả lập'}.</p>}
    {!handover && ready?.reason && <p>{reportReason(view)}</p>}
    {!handover && view.canWork && trip.installationStartedAt &&
      <button className={button} type="button" onClick={() => goToWork(ready?.workArea || 'reports')}>
        {ready?.workArea === 'tests' ? 'Đến phần kiểm thử' : ready?.workArea ? 'Kiểm tra thiết bị' : 'Xem điều kiện báo cáo'}
      </button>}
  </>
}
