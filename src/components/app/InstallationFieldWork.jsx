import { useEffect, useMemo, useRef, useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime as time, parseVietnamDateTime, vietnamDateTimeInput } from '../../utils/display'
import { actualDuration, appointmentCountdown, arrivalTiming, departureTone } from '../../utils/siteVisitTime'
import { loadPlacementDraft, savePlacementDraft, clearPlacementDraft } from './installationPlacementDraft'
import ApiState from './ApiState'
import CatalogProductImage from './CatalogProductImage'
import EvidenceImages from './EvidenceImages'
import { VerificationEditor, VerificationTable } from './SurveyVerification'
import JobAssignmentForm, { InstallationTripTimes } from './JobAssignmentForm'
import ManagementDialog from './ManagementDialog'
import Icon from '../Icon'
import InstallationBoundaryEditor, { InstallationBoundarySummary } from './InstallationBoundaries'
import InstallationPlacementMap from './InstallationPlacementMap'
import InstallationConnections from './InstallationConnections'
import InstallationTests, { DeviceIdentifier, displaySerial } from './InstallationTests'
import { measurementLabels } from '../../services/api/installationHardware'
import InstallationRemediation from './InstallationRemediation'
import SensorLocationMap from './SensorLocationMap'
import SiteVisitRouteMap, { routeDistance } from './SiteVisitRouteMap'
import { DataTable, SectionCard, StatusBadge } from './ui'
import { isPointInsidePolygon } from '../../utils/geo'
import { hasPosition, positionStatus } from '../../utils/installationPlacement'
import '../../styles/consultation-detail.css'
import '../../styles/installation-field-workspace.css'

const actions = {
  depart: 'Bắt đầu di chuyển', arrive: 'Xác nhận đến nơi', 'start-installation': 'Bắt đầu lắp đặt',
  'start-return': 'Bắt đầu quay về', 'finish-return': 'Xác nhận đã về trụ sở',
}
const reportStatus = { PENDING: 'Chờ quản trị viên xử lý', APPROVED: 'Đã xác nhận', RETURNED: 'Cần chỉnh sửa' }
const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'

export default function InstallationFieldWork({ job, onChanged, defaultWork = 'progress', progressOnly = false, workspace = false, placementSerialId, placementDraftKey }) {
  const path = '/api/installation-jobs/' + job.id + '/field-work'
  const jobLink = '/app/installation-jobs/' + job.id
  const devicesLink = jobLink + '?work=devices'
  const navigate = useNavigate()
  const openPlacement = device => navigate(jobLink + '/devices/' + device.serialId + '/placement')
  const query = useApiQuery(path, signal => api.request(path, { signal }), true, 8000, { keepDataOnReload: true })
  const [dialog, setDialog] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [reportId, setReportId] = useState(null)
  const [selectedZone, setSelectedZone] = useState('')
  const [faultZone, setFaultZone] = useState('')
  const [remediation, setRemediation] = useState(null)
  const [remediationSaved, setRemediationSaved] = useState(false)
  const [replacement, setReplacement] = useState(null)
  const [openingReplacement, setOpeningReplacement] = useState(false)
  const [connectionMessage, setConnectionMessage] = useState('')
  const [returnResult, setReturnResult] = useState(null)
  const [params, setParams] = useSearchParams()
  const [workspaceTab, setWorkspaceTab] = useState('boundary')
  const [workspaceScope, setWorkspaceScope] = useState('')
  const requested = params.get('work')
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
      await api.request(path + pathname, {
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
  const missingVerification = view.verification?.checks.some(item => item.required && !view.verification.results.some(result => result.id === item.id))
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
  const groups = view.canReview ? [['progress', 'Tiến độ'], ['devices', 'Thiết bị'], ['tests', 'Kết quả kiểm thử'], ['reports', 'Báo cáo']] :
    [['progress', 'Tiến độ'], ...(trip.departedAt || trip.arrivedAt || view.status === 'READY_TO_TRAVEL'
    ? [['devices', 'Thiết bị']] : []), ...(trip.installationStartedAt ? [['tests', 'Kiểm thử']] : []),
    ['issues', 'Sự cố và dự phòng'], ['reports', 'Báo cáo']]
  const visibleGroups = progressOnly ? groups.filter(([id]) => id === 'progress') : groups
  const desired = requested ?? defaultWork
  const group = visibleGroups.some(([id]) => id === desired) ? desired : 'progress'
  const show = key => group === (view.canReview && key === 'issues' ? 'devices' : key)
  const workspaceLink = jobLink + '/field-workspace'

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
      <header><h1>Xác nhận vị trí lắp đặt</h1><Link className={button} to={devicesLink}>Về danh sách thiết bị</Link></header>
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
    const scope = workspaceScope || (view.surveyGeometry.farmReadOnly ? String(boundaryZones[0]?.id ?? 'farm') : 'farm')
    const zone = view.zones.find(row => String(row.id) === scope)
    const farmScope = scope === 'farm'
    const checks = view.verification?.checks.filter(row => farmScope ? row.zoneId == null : String(row.zoneId) === scope) ?? []
    const geometry = view.actualGeometry
    const shape = farmScope ? geometry?.farm : geometry?.zones?.find(row => row.zoneId === zone?.id)?.shape
    const existingBoundary = farmScope ? view.farmBoundary : zone?.boundary
    const validBoundary = Boolean(!view.requiresActualBoundary || (farmScope && view.surveyGeometry.farmReadOnly)
      ? existingBoundary : shape?.boundary && (shape.confirmedOnSite || shape.method === 'OFFICIAL'))
    const mapZone = farmScope ? 'farm' : scope
    const changeTab = value => { setWorkspaceTab(value); setDialog(null); setError('') }
    return <div className="installation-field-workspace">
      <header>
        <PageHeading job={job} farm={view.surveyGeometry.farmName} />
        <Link className={button} to={'/app/installation-jobs/' + job.id + '?work=devices'}>Về công việc lắp đặt</Link>
      </header>
      <nav className="app-ui-actions" aria-label="Khu vực thực địa">
        {[['boundary', 'Đo và xác minh ranh giới'], ['position', 'Vị trí thiết bị']]
          .map(([key, label]) => <button type="button" key={key} className={workspaceTab === key ? primary : button}
            aria-current={workspaceTab === key ? 'page' : undefined} disabled={pending} onClick={() => changeTab(key)}>{label}</button>)}
      </nav>
      <label className="installation-workspace-scope">Phạm vi làm việc
        <select value={scope} disabled={pending} onChange={event => {
          setWorkspaceScope(event.target.value); setDialog(null); setError('')
        }}>
          <option value="farm">Toàn Farm</option>
          {boundaryZones.map(row => <option key={row.id} value={row.id}>{row.name}</option>)}
        </select>
      </label>
      {workspaceTab === 'boundary' && (view.requiresActualBoundary && !(farmScope && view.surveyGeometry.farmReadOnly)
        ? <InstallationBoundaryEditor key={scope} workspaceLayout scope={scope} workspace={boundaryWorkspace}
            draftKey={`installation-boundary:${job.technicianId}:${job.id}:${trip.id}`}
            {...{ view, pending, error }} onSave={geometry => change('/reports/draft', { ...view.draft, complete: false, geometry }, 'PUT')} />
        : <section className="installation-workspace-map">
          <h2>Ranh giới tham chiếu</h2>
          <p>Phạm vi này sử dụng ranh giới hiện có theo hồ sơ nhiệm vụ.</p>
          <InstallationPlacementMap view={view} selectedZone={mapZone} />
        </section>)}
      {workspaceTab === 'boundary' && checks.length > 0 && <section className="installation-workspace-panel">
        <h2>Đối chiếu kết quả khảo sát</h2>
        <VerificationTable verification={{ ...view.verification, checks }} technicianStatus edit={openVerification} />
      </section>}
      {verificationDialog}
      {workspaceTab === 'position' && <div className="installation-workspace-columns">
          <section className="installation-workspace-map"><h2>Bản đồ vị trí lắp đặt</h2>
            <InstallationPlacementMap view={view} selectedZone={mapZone} /></section>
          <section className="installation-workspace-panel">
            <h2>Thiết bị đã cấp</h2>
            {!validBoundary && <p role="status">Cần lưu và xác nhận ranh giới thực tế hợp lệ trước khi đặt thiết bị.</p>}
            <DeviceGroups {...view} selectedZone={mapZone} showDeviceMaps={false}
              canPlaceLocally={validBoundary && installing} onSetup={validBoundary && installing ? openPlacement : undefined} />
          </section>
        </div>}
    </div>
  }

  return <>
    <ApiState vietnamese {...query} />
    {visibleGroups.length > 1 && <nav className="app-ui installation-work-nav" aria-label="Khu vực công việc lắp đặt">
      {visibleGroups.map(([id, label]) => <button key={id} type="button" className={button} aria-current={show(id) ? 'page' : undefined}
        onClick={() => setParams(previous => {
          const updated = new URLSearchParams(previous)
          updated.set('work', id)
          return updated
        })}>{label}</button>)}
    </nav>}
    {show('progress') &&
    <SectionCard className="site-work-progress" title={<span className="site-work-progress__title">
      <Icon name="route" size={17} />Tiến độ công tác lắp đặt
    </span>} actions={view.canWork && next && (
      <button type="button" className={primary} onClick={() => open(next)}>{actions[next]}</button>
    )}>
      <TripProgress trip={trip} serverTime={view.serverTime} />
      {returnResult?.tripId === trip.id && <p role="status">Đã xác nhận về trụ sở.
        {' '}{returnResult.rows.filter(row => row.condition === 'good').length} thiết bị còn tốt đã trả,
        {' '}{returnResult.rows.filter(row => row.condition === 'damaged').length} thiết bị chờ kiểm tra,
        {' '}{returnResult.rows.filter(row => row.condition === 'missing').length} chưa thu hồi.</p>}
      {view.trips.length > 1 && <details><summary>Lịch sử chuyến công tác</summary>
        {view.trips.slice(0, -1).map(previous => <TripProgress key={previous.id} trip={previous} serverTime={view.serverTime} archived />)}
      </details>}
    </SectionCard>}

    {!show('progress') && trip.arrivedAt && <InstallationActualTimes trip={trip} serverTime={view.serverTime} />}

    {show('devices') && <>
    {reportable && view.canWork && view.surveyGeometry &&
      <Link className={primary} to={workspaceLink}>Mở không gian khảo sát &amp; lắp đặt</Link>}
    {replacement && <SectionCard title="Xác nhận thiết bị thay thế">
      <DeviceIdentifier label="Số sê-ri mới" value={replacement.replacementSerial} />
      <p>Xác nhận vị trí và đấu nối trước khi kiểm thử lại.</p>
      <button type="button" className={button} disabled={!edit || !view.devices.some(device => device.serialId === replacement.replacementSerialId)}
        onClick={() => open('setup', view.devices.find(device => device.serialId === replacement.replacementSerialId))}>Xác nhận vị trí</button>
      {view.devices.some(device => device.serialId === replacement.replacementSerialId && device.positionConfirmed) && <>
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

    {view.verification && <SectionCard title="Xác minh thông tin khảo sát">
      <VerificationTable verification={view.verification} edit={openVerification} />
    </SectionCard>}

    {(view.status === 'READY_TO_TRAVEL' || trip.departedAt) && <SectionCard title="Tổng quan vị trí lắp đặt">
      {(view.canReview || !job.farmName || (view.surveyGeometry?.farmName && view.surveyGeometry.farmName !== job.farmName)) &&
        <p>{view.surveyGeometry?.farmName ?? job.farmName}</p>}
      <label className="management-form">Phạm vi hiển thị<select value={selectedZone} onChange={event => setSelectedZone(event.target.value)}>
        <option value="">Toàn nông trại</option>
        {view.zones.map(zone => <option key={zone.id} value={zone.id}>{zone.name}</option>)}
      </select></label>
      <InstallationPlacementMap view={view} selectedZone={selectedZone} installedOnly />
    </SectionCard>}

    {trip.arrivedAt && <SectionCard title="Thiết bị lắp đặt">
      <DeviceGroups {...view} selectedZone={selectedZone} onSetup={edit || view.remoteSetupSerialIds != null ? openPlacement : undefined}
        farmSetupSerials={view.faults.map(fault => fault.replacementSerial).filter(Boolean)}
        showFarmAcrossZones onFault={edit ? device => open('fault', device) : undefined} />
    </SectionCard>}

    </>}
    {trip.installationStartedAt && (show('devices') || opened.has('devices')) && <div hidden={!show('devices')}>
      <InstallationConnections jobId={job.id} revision={view.revision}
      farmName={view.surveyGeometry?.farmName ?? job.farmName} zones={view.zones} selectedZone={selectedZone}
      devices={view.devices} onCheckGateway={edit ? openPlacement : undefined}
      wiring={view.draft?.wiring ?? []} onSaveWiring={edit ? wiring =>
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
      <InstallationTests jobId={job.id} revision={view.revision}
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
          {view.canConfigureFarm && <option value="FARM">Dùng chung cấp nông trại</option>}
        </select></label>
        {faultZone && <FaultDeviceCards devices={view.devices.filter(row => row.lineId != null &&
          (faultZone === 'FARM' ? row.zoneId == null : String(row.zoneId) === faultZone))}
          path={path} onFault={device => open('fault', device)} />}
      </details>}
      <h3>Thiết bị dự phòng còn lại</h3>
      {spares.length ? <DataTable vietnamese rows={spares.map(x => ({ ...x, id: x.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' },
        { key: 'serial', header: 'Số sê-ri', render: serial => <DeviceIdentifier label="Số sê-ri" value={serial}
          ambiguous={displaySerial(serial, spares.map(spare => spare.serial)) === serial} /> },
        { key: 'receipt', header: 'Hoàn kho', render: (_, row) => view.canReview && view.trips.some(x => x.returnedAt) &&
          <button className={button} type="button" onClick={() => open('receive', row)}>Xác nhận đã nhận lại</button> },
      ]} /> : <p>Không còn thiết bị dự phòng đã xuất.</p>}
      <FaultList faults={view.faults} onReceive={view.canReview && view.trips.some(x => x.returnedAt) ? row => open('receive', row) : null} />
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
      {view.canReview && view.status === 'WAITING_SUPPLEMENT' && view.supplementScope && tripReport?.status === 'APPROVED' && <button className={button}
        type="button" onClick={() => open('revise-schedule', tripReport)}>Yêu cầu xác nhận lại giờ hẹn</button>}
    </SectionCard>}

    {(view.canReview || view.canWork) && view.status === 'WAITING_SUPPLEMENT' && trip.returnedAt &&
      <ReturnVisitSchedule key={[job.id, trip.id, tripReport?.id, tripReport?.revision].join(':')}
        path={path} visible={show('issues') || show('reports')} job={job} view={view} report={tripReport}
        canSchedule={view.canReview && (Boolean(view.supplementScope) || !waiting.length)}
        onSaved={() => { query.reload(); onChanged() }} />}

    {show('reports') && <SectionCard title="Báo cáo theo chuyến" actions={view.canWork && reportable &&
      <button className={primary} type="button" disabled={view.reportReadiness?.canSubmit === false || view.canComplete && missingVerification}
        onClick={() => open('report')}>{view.status === 'REWORK' ? 'Chỉnh sửa và gửi lại báo cáo' :
          view.canComplete ? 'Lập báo cáo hoàn thành' : 'Lập báo cáo chưa hoàn thành'}</button>}>
      {view.status === 'REWORK' && latest?.reviewNote && <p role="status"><strong>Quản trị viên yêu cầu chỉnh sửa</strong> · {latest.reviewNote}</p>}
      {view.reportReadiness && <>
        <p><strong>{view.canComplete ? 'Đủ điều kiện báo cáo hoàn thành' : view.reportReadiness.reason}</strong></p>
        <dl className="farm-detail-grid">
          <div><dt>Đã xác nhận lắp đặt</dt><dd>{view.reportReadiness.installed}/{view.requirements.reduce((total, row) => total + row.quantity, 0)} thiết bị</dd></div>
          <div><dt>Kiểm thử toàn nông trại</dt><dd>{view.reportReadiness.total != null
            ? view.reportReadiness.passed + '/' + view.reportReadiness.total + ' cảm biến đạt' : 'Chưa có kết quả'}</dd></div>
        </dl>
        {view.reportReadiness.unresolved > 0 && <p><strong>{view.reportReadiness.unresolved} cảm biến chưa đạt trong lần kiểm thử mới nhất</strong></p>}
        <details><summary>Lịch sử xử lý sự cố</summary>
          <p>Sửa chữa {view.reportReadiness.repairs} · Thay thế {view.reportReadiness.replacements}
            {' · Từng ghi nhận chưa khắc phục '}{view.reportReadiness.historicalUnresolved ?? 0}</p>
        </details>
        {view.canWork && view.reportReadiness.workArea && <button className={button} type="button"
          onClick={() => goToWork(view.reportReadiness.workArea)}>{view.reportReadiness.workArea === 'tests' ? 'Mở kiểm thử' : 'Mở thiết bị'}</button>}
      </>}
      {view.canWork && reportable && view.canComplete && missingVerification && <p role="status">Hoàn tất các mục xác minh bắt buộc trước khi gửi báo cáo hoàn chỉnh.</p>}
      {view.reports.length ? <ReportVersionList rows={view.reports} trips={view.trips} action={row =>
        view.canReview ? <Link className={button} to={'/app/installation-reports/' + job.id + '/' + row.id}>Xem báo cáo</Link>
          : <button className={button} type="button" onClick={() => setReportId(row.id)}>Xem báo cáo</button>} />
        : <p>Chưa có báo cáo đã gửi.</p>}
    </SectionCard>}

    {reportId != null && !dialog && <ManagementDialog title="Báo cáo lắp đặt" onClose={() => setReportId(null)} closeLabel="Đóng">
      <ApiState vietnamese {...report} />
      {report.data && <FieldReportContent data={report.data} serverTime={view.serverTime} />}
    </ManagementDialog>}

    {dialog?.type === 'finish-return' && <StockReturnDialog rows={view.stockReturns ?? []} retained={view.stockRetainedAtFarm ?? 0} {...{ job, pending, error }}
      save={stockReturns => change('/trip/finish-return', { stockReturns })} close={() => setDialog(null)} />}
    {verificationDialog}
    {dialog && !['boundary', 'verification', 'finish-return'].includes(dialog.type) && <FieldDialog key={dialog.type + ':' + (dialog.data?.serialId ?? '')} {...{ dialog, view, pending, error, change }}
      close={() => setDialog(null)} />}
  </>
}

function PageHeading({ job, farm }) {
  return <div>
    <p>Công việc lắp đặt #{job.id} / Thực địa</p>
    <h1>Khảo sát và thiết kế lắp đặt</h1>
    <p>{farm}{job.technicianName && ' · KTV ' + job.technicianName}</p>
  </div>
}

const stockReturnLabels = { good: 'Mang về, còn tốt', damaged: 'Mang về, bị hỏng', missing: 'Chưa thu hồi' }

export function ReportVersionList({ rows, trips, action }) {
  return <ul className="app-ui-actions" style={{ listStyle: 'none', padding: 0 }}>
    {rows.map(row => <li key={row.id}>
      <strong>Phiên bản {row.revision}</strong>
      <p>{trips && 'Chuyến ' + (trips.find(item => item.id === row.tripId)?.number ?? '—') + ' · '}{time(row.createdAt)}</p>
      <p>{row.complete ? 'Hoàn thành' : 'Chưa hoàn thành'} · {reportStatus[row.status]}</p>
      {row.reviewNote && <p>{row.reviewNote}</p>}
      {action(row)}
    </li>)}
  </ul>
}

function StockReturnDialog({ rows, retained, job, pending, error, save, close }) {
  const [conditions, setConditions] = useState({})
  const [reasons, setReasons] = useState({})
  const needsReason = row => row.condition !== 'damaged' && conditions[row.serialId] === 'damaged'
  return <ManagementDialog title="Xác nhận đã về trụ sở" closeLabel="Đóng" onClose={close} closeDisabled={pending}>
    <form className="management-form" onSubmit={event => {
      event.preventDefault()
      save(rows.map(row => ({ serialId: row.serialId, condition: conditions[row.serialId], reason: reasons[row.serialId] })))
    }}>
      <p>Nhiệm vụ #{job.id}{job.farmName && ' · ' + job.farmName}</p>
      <dl className="farm-detail-grid" style={{ gridTemplateColumns: 'repeat(2, minmax(0, 1fr))', gap: '8px 16px' }}>
        <div><dt>Số sê-ri đã xuất cần đối soát</dt><dd>{rows.length + retained}</dd></div>
        <div><dt>Giữ tại nông trại</dt><dd>{retained}</dd></div>
        {Object.entries(stockReturnLabels).map(([key, label]) => <div key={key}><dt>{label}</dt>
          <dd>{rows.filter(row => conditions[row.serialId] === key).length}</dd></div>)}
      </dl>
      {rows.length ? <p>Chọn tình trạng thực tế của từng thiết bị khi về trụ sở.</p> : <p>Chuyến này không có thiết bị cần đối soát.</p>}
      {Object.keys(stockReturnLabels).map(key => {
        const candidates = rows.filter(row => row.condition === key)
        return candidates.length > 0 && <fieldset key={key}>
          <legend>{key === 'good' ? 'Spare chưa sử dụng' : key === 'damaged' ? 'Thiết bị đã báo lỗi' : 'Thiết bị chính chưa lắp'}</legend>
          {candidates.map(row => <div key={row.serialId}><DeviceIdentifier label="Số sê-ri" value={row.serial} /><label>{row.name}
            <select required value={conditions[row.serialId] ?? ''} onChange={event => setConditions(previous => ({
              ...previous, [row.serialId]: event.target.value,
            }))}>
              <option value="">Xác nhận tình trạng</option>
              {(row.canReturnGood ?? key === 'good') && <option value="good">{stockReturnLabels.good}</option>}
              <option value="damaged">{stockReturnLabels.damaged}</option>
              <option value="missing">{stockReturnLabels.missing}</option>
            </select>
          </label>
          {needsReason(row) && <label>Nguyên nhân hỏng<textarea required maxLength={900} value={reasons[row.serialId] ?? ''}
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

export function FieldReportContent({ data, serverTime, area = 'all' }) {
  const showArea = value => area === 'all' || area === value
  return <>
    {showArea('reports') && <>
    {data.farmName && <p>{data.farmName}</p>}
    <p>{data.report.complete ? 'Lắp đặt hoàn thành' : 'Lắp đặt chưa hoàn thành'} · {reportStatus[data.report.status]}</p>
    {data.report.technicianId && <p>KTV #{data.report.technicianId} · {time(data.report.createdAt)}</p>}
    <p>{data.report.notes}</p>
    {data.wiring?.length > 0 && <><h3>Chân nối thực tế</h3><ul>{data.wiring.map(row => {
      const sensor = data.devices.find(device => device.serialId === row.sensorSerialId)
      const gateway = data.devices.find(device => device.serialId === row.gatewaySerialId)
      const zone = data.zones.find(item => item.id === gateway?.zoneId)
      return <li key={row.sensorSerialId}>{zone?.name ?? 'Zone'} · {sensor?.name ?? 'Cảm biến'} ({sensor?.serial ?? row.sensorSerialId})
        {' → '}{row.pin} · Gateway {gateway?.serial ?? row.gatewaySerialId}</li>
    })}</ul></>}
    {data.cropActions?.length > 0 && <ul>{data.cropActions.map(action => <li key={action.setupId}>
      Thiết bị #{action.setupId} · {action.note}
      {action.latitude != null && ' · ' + action.latitude + ', ' + action.longitude}
    </li>)}</ul>}
    {data.report.reason && <p>Nguyên nhân: {data.report.reason}</p>}
    {data.report.reviewNote && <p>Ghi chú xử lý: {data.report.reviewNote}</p>}
    {data.report.proposedReturnVisitAt && <p>Lịch quay lại dự kiến {time(data.report.proposedReturnVisitAt)}</p>}
    <h3>Ảnh đến trang trại</h3><EvidenceImages vietnamese images={data.arrivalImages} />
    <h3>Ảnh lắp đặt</h3><EvidenceImages vietnamese images={data.images} />
    {data.tests?.some(test => test.remediations?.length) && <details>
      <summary>Lịch sử xử lý sự cố</summary>
      {data.tests.flatMap(test => (test.remediations ?? []).map(item => <div key={item.requestId}>
        <p>Lần {test.number} · {item.action === 'repair' ? 'Sửa chữa' : item.action === 'replace' ? 'Thay thế' : 'Chưa khắc phục'} · {time(item.createdAt)}</p>
        <DeviceIdentifier label="Số sê-ri" value={item.serial} />
        <DeviceIdentifier label="Số sê-ri thay thế" value={item.replacementSerial} />
        <p>{item.reason}</p>{item.repairNotes && <p>{item.repairNotes}</p>}
        {item.retestNumber && <p>Kiểm thử lại lần {item.retestNumber} · {item.retestStatus === 'Verified' ? 'Đạt' : 'Chưa đạt'}</p>}
        <EvidenceImages vietnamese images={item.images} />
      </div>))}
    </details>}</>}
    {showArea('progress') && <TripProgress trip={data.trip} serverTime={serverTime} archived />}
    {showArea('devices') && <>
    {data.surveyGeometry && <InstallationBoundarySummary survey={data.surveyGeometry} geometry={data.actualGeometry} devices={data.devices} />}
    {data.verification && <><h3>Xác minh thông tin khảo sát</h3><VerificationTable verification={data.verification} /></>}
    <DeviceGroups {...data} />
    <h3>Dự phòng chưa sử dụng khi lập báo cáo</h3>
    <SpareSummary devices={data.devices} />
    <FaultList faults={data.faults} />
    {data.shortages && <ShortageList rows={data.shortages} zones={data.zones} />}
    </>}
    {showArea('tests') && <ReportTestEvidence tests={data.tests} basisId={data.basisTestId} />}
  </>
}

function ReportTestEvidence({ tests, basisId }) {
  if (!tests?.length) return <p>Phiên bản báo cáo này chưa có dữ liệu từ lần kiểm thử toàn nông trại.</p>
  return <>{tests.map(test => {
    const result = test.results ?? []
    return <details key={test.id} open={test.id === basisId ? true : undefined}>
      <summary>Lần {test.number}{test.id === basisId && ' · Căn cứ báo cáo'} · {
        result.length ? result.filter(row => row.status === 'Passed').length + '/' + result.length + ' đạt' : 'Chưa có kết quả'}</summary>
      {test.snapshot.zones.map(zone => {
        const sensors = result.filter(row => row.target.zoneId === zone.id)
        return <details key={zone.id}><summary>{zone.name} · {sensors.filter(row => row.status === 'Passed').length}/{sensors.length} đạt</summary>
          {test.snapshot.configurations.filter(version => version.configuration.zoneId === zone.id).map(version => <div key={version.id}>
            <DeviceIdentifier label="Bộ thu dữ liệu cảm biến" value={version.configuration.sensorGatewaySerial} />
            <p>Phiên bản cấu hình {version.version} · Bộ thu trên thiết bị bay {version.uavGatewayAcknowledgedAt ? 'đã xác nhận' : 'chưa xác nhận'} · Bộ thu dữ liệu cảm biến {version.sensorGatewayAcknowledgedAt ? 'đã xác nhận' : 'chưa xác nhận'}</p>
            {version.configuration.sensors.map(sensor => {
              const entry = sensors.find(row => row.target.setupId === sensor.setupId)
              return <div key={sensor.setupId}>
                <DeviceIdentifier label={test.snapshot.channels.find(channel => channel.serialId === sensor.serialId)?.deviceName ?? 'Cảm biến'} value={sensor.serial} />
                {entry && <p>{entry.status === 'Passed' ? 'Đạt' : 'Chưa đạt'} · {
                  entry.target.measurements.map(item => measurementLabels[item.measurementCode] ?? item.measurementCode).join(', ')}</p>}
              </div>
            })}
          </div>)}
        </details>
      })}
    </details>
  })}</>
}

function useServerTime(serverTime, active) {
  const [now, setNow] = useState(() => Date.parse(serverTime))
  useEffect(() => {
    const origin = performance.now()
    const server = Date.parse(serverTime)
    const update = () => setNow(server + (active ? performance.now() - origin : 0))
    update()
    if (!active) return undefined
    const timer = window.setInterval(update, 1000)
    window.addEventListener('focus', update)
    document.addEventListener('visibilitychange', update)
    return () => {
      window.clearInterval(timer)
      window.removeEventListener('focus', update)
      document.removeEventListener('visibilitychange', update)
    }
  }, [serverTime, active])
  return now
}

function TripActualTimeCards({ trip, now, archived = false }) {
  const arrivedAt = Date.parse(trip.arrivedAt)
  const installationStartedAt = Date.parse(trip.installationStartedAt)
  const installationEnd = trip.installationCompletedAt ? Date.parse(trip.installationCompletedAt)
    : archived ? NaN : Math.max(installationStartedAt, now)

  return <>
    <div className="site-work-progress__timer">
      <span>Giờ đến nông trại</span>
      <strong>{time(trip.arrivedAt)}</strong>
      <small>{arrivalTiming(arrivedAt, Date.parse(trip.plan.appointmentAt))}</small>
    </div>
    <div className="site-work-progress__timer">
      <span>Thời gian di chuyển thực tế</span>
      <strong>{actualDuration(Date.parse(trip.departedAt), arrivedAt)}</strong>
    </div>
    {trip.installationStartedAt && <div className={`site-work-progress__timer${!trip.installationCompletedAt && !archived
      ? ' site-work-progress__timer--primary' : ''}`}>
      <span>Thời gian lắp đặt thực tế</span>
      <strong>{actualDuration(installationStartedAt, installationEnd)}</strong>
      <small>Bắt đầu lúc {time(trip.installationStartedAt)}</small>
    </div>}
  </>
}

function InstallationActualTimes({ trip, serverTime }) {
  const now = useServerTime(serverTime, Boolean(trip.installationStartedAt && !trip.installationCompletedAt))
  return <div className="site-work-progress__timers" role="group" aria-label="Thời gian công tác thực tế" aria-live="off">
    <TripActualTimeCards trip={trip} now={now} />
  </div>
}

function TripProgress({ trip, serverTime, archived = false }) {
  const plan = trip.plan
  const now = useServerTime(serverTime, !archived && !trip.returnedAt)
  const appointment = Date.parse(plan.appointmentAt)
  const countdown = appointmentCountdown(appointment, now)
  const tone = departureTone(appointment, now, plan.outboundSeconds, trip.departedAt ? 'TRAVELING' : 'WAITING_DEPARTURE')
  const departedAt = Date.parse(trip.departedAt)
  const traveling = !archived && Number.isFinite(departedAt) && !trip.arrivedAt
  const routeKey = JSON.stringify(plan.outboundGeometry ?? [])
  const outbound = useMemo(() => JSON.parse(routeKey), [routeKey])
  const timing = [
    ['Di chuyển chiều đi', trip.departedAt, trip.arrivedAt],
    ['Lắp đặt', trip.installationStartedAt, trip.installationCompletedAt],
    ['Quay về', trip.returnStartedAt, trip.returnedAt],
  ]
  return <div className={archived ? 'site-work-progress installation-trip-progress' : 'installation-trip-progress'}>
    <div className="site-work-progress__timers" aria-live="off">
      <div className="site-work-progress__timer"><span>Chuyến {trip.number} · Lịch hẹn</span>
        <strong>{time(plan.appointmentAt)}</strong></div>
      {!archived && !trip.arrivedAt && <div className={`site-work-progress__timer site-work-progress__timer--primary${tone === 'normal' ? '' : ' is-' + tone}`}>
        <span>{countdown.state === 'overdue' ? 'Quá giờ hẹn' : tone === 'warning' ? 'Đến thời điểm cần xuất phát' : 'Đến lịch hẹn'}</span>
        <strong>{countdown.text}</strong>
      </div>}
      {traveling && <div className="site-work-progress__timer">
        <span>Thời gian đã di chuyển</span>
        <strong>{actualDuration(departedAt, Math.max(departedAt, now))}</strong>
      </div>}
      {trip.arrivedAt && <TripActualTimeCards trip={trip} now={now} archived={archived} />}
      <div className="site-work-progress__timer"><span>Tuyến đi</span><strong>{routeDistance(plan.outboundMeters)}</strong></div>
      <div className="site-work-progress__timer"><span>Tuyến về</span><strong>{routeDistance(plan.returnMeters)}</strong></div>
    </div>
    {!archived && trip.departedAt && !trip.returnedAt && now > Date.parse(plan.expectedReturnAt) &&
      <p role="status" className="site-work-progress__warning is-late">Đã quá thời gian về trụ sở dự kiến.</p>}
    {!archived && outbound.length >= 2 && <TripRoute geometry={outbound}
      meters={plan.outboundMeters} seconds={plan.outboundSeconds} />}
    {!archived && outbound.length < 2 && <p>Kế hoạch đã lưu chưa có hình học tuyến đi.</p>}
    <details className="site-work-progress__milestones"><summary>
      <span><Icon name="clock3" size={17} /> Mốc thời gian công tác</span>
      <span className="site-work-progress__milestone-toggle">Xem chi tiết</span>
    </summary>
      <InstallationTripTimes trip={plan} className="site-work-progress__facts">
        <div><dt>Thời gian lắp đặt dự kiến</dt><dd>{plan.installationMinutes} phút</dd></div>
        {timing.filter(([, start]) => start).map(([label, start, end]) =>
          <div key={label}><dt>{label}</dt><dd>{time(start)}{end && ' → ' + time(end)} · {actualDuration(Date.parse(start), end ? Date.parse(end) : now)}</dd></div>)}
        {trip.arrivedAt && <div><dt>Kết quả đến nơi</dt><dd>{arrivalTiming(Date.parse(trip.arrivedAt), appointment)}</dd></div>}
        {trip.returnedAt && <div><dt>Kết quả về trụ sở</dt><dd>{arrivalTiming(Date.parse(trip.returnedAt), Date.parse(plan.expectedReturnAt)).replace(/^Đến/, 'Về trụ sở')}</dd></div>}
      </InstallationTripTimes>
    </details>
  </div>
}

function TripRoute({ geometry, meters, seconds }) {
  const start = geometry[0]
  const end = geometry.at(-1)
  return <SiteVisitRouteMap readOnly origin={{ latitude: start[1], longitude: start[0] }}
    destination={{ latitude: end[1], longitude: end[0] }} route={{ systemRoute: { geometry, distanceMeters: meters, durationSeconds: seconds } }} />
}

function DeviceGroups({ zones, requirements, devices, farmBoundary, onSetup, onFault, remoteSetupSerialIds, requiresActualBoundary,
  surveyGeometry, selectedZone, showDeviceMaps = true, canPlaceLocally = false, showFarmAcrossZones = false, farmSetupSerials = [] }) {
  const farm = requirements.some(line => line.equipmentScope === 'FARM') ||
    devices.some(device => device.lineId != null && device.zoneId == null && device.equipmentScope === 'FARM')
    ? [{ id: null, name: 'Thiết bị dùng chung cấp Farm', boundary: farmBoundary }] : []
  const groups = selectedZone === 'farm' ? farm : selectedZone
    ? [...(showFarmAcrossZones ? farm : []), ...zones.filter(zone => String(zone.id) === selectedZone)] : [...farm, ...zones]
  return groups.map(zone => {
    const isFarm = zone.id == null
    const lines = requirements.filter(line => line.zoneId === zone.id)
    const rows = devices.filter(device => device.lineId != null && device.zoneId === zone.id)
    const expected = lines.reduce((total, line) => total + line.quantity, 0)
    const confirmed = rows.filter(row => row.positionConfirmed).length
    const passed = rows.filter(row => row.passed).length
    return <SectionCard key={zone.id ?? 'farm'} title={zone.name}>
      {!isFarm && <p>Đã xác nhận vị trí {confirmed}/{expected} · Đã kiểm tra đạt {passed}/{expected}</p>}
      <ul>{lines.map(line => <li key={line.lineId}>{line.quantity} × {line.name} · {line.sku}</li>)}</ul>
      {!isFarm && !zone.boundary && <p role="status">{requiresActualBoundary
        ? 'Cần lưu và xác nhận ranh giới thực tế của khu vực.' : 'Chưa có ranh giới khu vực.'}</p>}
      <DataTable vietnamese rows={rows.map(row => ({ ...row, id: row.serialId }))} columns={[
        { key: 'name', header: 'Thiết bị' }, { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
        ...(!isFarm ? [{ key: 'positionConfirmed', header: 'Vị trí lắp đặt', render: (value, row) => <>
          <StatusBadge status={value ? 'APPROVED' : 'PENDING'} label={positionStatus(row)} />
          {zone.boundary && hasPosition(row) && !isPointInsidePolygon(row, zone.boundary) && <p>Vị trí nằm ngoài ranh giới thực tế</p>}
          {row.hardwareCode && <p>{row.passed ? 'Đã kiểm tra đạt' : 'Chờ dữ liệu hoặc chưa kiểm tra đạt'}</p>}
        </> }] : []),
        ...(isFarm ? [{ key: 'details', header: 'Chi tiết', render: (_, row) => <details><summary>Xem thông tin thiết bị</summary>
          {row.hardwareCode && <p>Mã IoT {row.hardwareCode}</p>}
          {showDeviceMaps && hasPosition(row) && <SensorLocationMap vietnamese disabled latitude={row.latitude} longitude={row.longitude}
            zone={isFarm ? undefined : zone} farm={{ boundary: farmBoundary }} />}
          <PlacementDetails device={row} points={surveyGeometry?.proposedDevicePoints ?? []} />
          {row.readings.map(reading => <p key={reading.channelCode}>{reading.name} · {reading.channelCode} · {reading.value ?? 'Chờ dữ liệu'}
            {reading.value != null && ' ' + (reading.unit ?? '') + ' · ' + time(reading.measuredAt)}</p>)}
          {row.notes && <p>{row.notes}</p>}
        </details> }] : []),
        ...(onFault || (!isFarm && onSetup) || (isFarm && onSetup && rows.some(device => farmSetupSerials.includes(device.serial))) ? [{ key: 'actions', header: 'Thao tác', render: (_, row) => <div className="app-ui-actions">
          {!isFarm && onSetup && (canPlaceLocally || onFault || remoteSetupSerialIds?.includes(row.serialId)) &&
            <button className={button} type="button" disabled={!zone.boundary}
              onClick={() => onSetup(row)}>{row.positionConfirmed ? 'Cập nhật vị trí lắp đặt' : 'Xác nhận vị trí lắp đặt'}</button>}
          {isFarm && onSetup && farmSetupSerials.includes(row.serial) && <button className={button} type="button"
            onClick={() => onSetup(row)}>Cấu hình Gateway thay thế</button>}
          {onFault && <button className={button} type="button" onClick={() => onFault(row)}>Báo lỗi</button>}
        </div> }] : []),
      ]} />
    </SectionCard>
  })
}

function PlacementDetails({ device, points }) {
  const planned = points.find(point => point.zoneId != null && point.proposalLineId === device.lineId && point.key === device.proposedPointKey)
  const coordinates = point => point.latitude.toFixed(7) + ', ' + point.longitude.toFixed(7)
  return <>
    {hasPosition(planned) && <p>Điểm AE {coordinates(planned)}</p>}
    {device.rawGpsLatitude != null && <p>GPS gốc {coordinates({ latitude: device.rawGpsLatitude, longitude: device.rawGpsLongitude })}</p>}
    {device.positionAdjustmentReason && <p>Lý do điều chỉnh {device.positionAdjustmentReason}</p>}
    {device.confirmedAt && <p>Xác nhận {time(device.confirmedAt)}{device.confirmedByUserId != null && ' · KTV #' + device.confirmedByUserId}</p>}
  </>
}

function FaultDeviceCards({ devices, path, onFault }) {
  return devices.length ? <ul className="management-form">{devices.map(device => <li key={device.serialId}>
    <CatalogProductImage product={{ ...device, id: device.serialId }} imagePath={path + '/devices/' + device.serialId + '/image'} />
    <strong>{device.name}</strong> · {device.sku ?? '—'} · Số sê-ri {device.serial}
    <p>{device.passed ? 'Đã kiểm thử đạt' : device.positionConfirmed ? 'Chưa có kết quả đạt' : 'Chưa xác nhận lắp đặt'}
      {hasPosition(device) && ' · ' + device.latitude + ', ' + device.longitude}</p>
    <button type="button" className={button} onClick={() => onFault(device)}>Báo lỗi số sê-ri {device.serial}</button>
  </li>)}</ul> : <p>Chưa có thiết bị đã cấp cho phạm vi này.</p>
}

function ShortageList({ rows, zones }) {
  return <details open><summary>Đối chiếu thiết bị theo phương án</summary>
    <ul>{rows.map(row => <li key={row.lineId}>{zones.find(zone => zone.id === row.zoneId)?.name ?? 'Dùng chung cấp nông trại'}
      {' · '}{row.name} · SKU {row.sku ?? '—'} · Đạt {row.passed}/{row.required} · Còn thiếu {row.missing}</li>)}</ul>
  </details>
}

function ReturnVisitSchedule({ path, visible, job, view, report, canSchedule, onSaved }) {
  const [panel, setPanel] = useState('unopened')
  const endpoint = path + '/return-visit-suggestion'
  const query = useApiQuery(endpoint + ':' + view.revision,
    signal => api.request(endpoint, { signal, toast: false }), visible && panel === 'open')
  const { data } = query
  const suggestedAt = data?.status === 'suggested' && Number.isFinite(Date.parse(data.proposedReturnVisitAt))
    ? data.proposedReturnVisitAt : null
  function toggle(event) {
    const expanded = event.currentTarget.open
    if (expanded) query.reload()
    setPanel(expanded ? 'open' : 'closed')
  }
  return <div hidden={!visible}><SectionCard><details onToggle={toggle}>
    <summary>{canSchedule ? 'Gợi ý và lập lịch chuyến lắp đặt bổ sung' : 'Xem gợi ý giờ quay lại'}</summary>
    <ApiState {...query} />
    {!query.loading && !query.error && <p role="status">{suggestedAt
      ? 'Giờ đã thống nhất còn khả thi: ' + time(suggestedAt) + '.'
      : data?.status === 'needsScheduling'
        ? (data.reason || 'Chưa thể gợi ý giờ quay lại.') + ' Quản trị viên phụ trách kiểm tra lại lịch chuyến.'
        : 'Chưa có dữ liệu gợi ý giờ quay lại.'}</p>}
    {panel !== 'unopened' && canSchedule && <JobAssignmentForm key={view.revision}
      job={{ ...job, revision: view.revision }} requiresAcceptance vietnamese supplement
      lockAppointment={Boolean(view.supplementScope)} requestedInstallationAt={report?.proposedReturnVisitAt ?? null}
      suggestedReturnAt={suggestedAt} onSaved={onSaved} />}
  </details></SectionCard></div>
}

function FaultList({ faults, onReceive }) {
  if (!faults.length) return <p>Chưa có thiết bị báo lỗi.</p>
  return <ul>{faults.map(fault => <li key={fault.serialId}>
    <strong>{fault.name && fault.name + ' · '}{fault.serial} · {fault.sku}</strong> · {fault.reason} · {time(fault.createdAt)}
    {fault.replacementSerial ? <p>Số sê-ri thay thế {fault.replacementSerial}</p>
      : <p>{fault.reserved ? 'Đã giữ một thiết bị bổ sung' : fault.requested ? 'Đang chờ giữ thiết bị bổ sung' : 'Cần cấp bổ sung'}</p>}
    {!!fault.images?.length && <EvidenceImages vietnamese images={fault.images} />}
    {onReceive && fault.needsReceipt && <button className={button} type="button" onClick={() => onReceive(fault)}>Xác nhận đã nhận thiết bị lỗi</button>}
  </li>)}</ul>
}

function SpareSummary({ devices }) {
  const spares = devices.filter(device => device.lineId == null)
  return spares.length ? <ul>{spares.map(device => <li key={device.serialId}>
    {device.name} · {device.sku} · {device.serial}
  </li>)}</ul> : <p>Không có thiết bị dự phòng còn dư.</p>
}

function FieldDialog({ dialog, view, change, close, pending, error, inline = false, draftKey }) {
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
    return change('/trip/' + type, { images: type === 'arrive' ? images : undefined })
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
  const form = <form className="management-form" onSubmit={submit}>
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
      {['arrive', 'fault', 'report'].includes(type) && <EvidenceImages vietnamese images={images} onChange={setImages} onBusyChange={setReadingImages} />}
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        {inline && <button className={button} type="button" disabled={pending} onClick={close}>Hủy</button>}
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
