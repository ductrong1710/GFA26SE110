import { useState } from 'react'
import SnapshotOverview from './SnapshotOverview'
import Icon from '../../../shared/components/Icon'
import { reportView } from '../utils/installationReadings'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { VerificationTable } from '../../consultations/components/SurveyVerification'
import { InstallationBoundarySummary } from './InstallationBoundaries'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { ReportTestEvidence } from './ReportTestEvidence'
import './FieldReportContent.css'
import { pinLabel, useInstallationHardware } from '../api/installationHardware'
import { reportStatus } from '../constants/fieldWork.js'
export { ReportTestEvidence }
import { TripProgress } from './TripProgress.jsx'
import { DeviceGroups, SpareSummary } from './InstallationDeviceGroups.jsx'
import { ShortageList, FaultList } from './FieldFaults.jsx'

const reportSections = [['reports', 'Báo cáo'], ['progress', 'Tiến độ'], ['devices', 'Thiết bị'], ['tests', 'Kết quả kiểm thử']]

export function ReportVersionList({ rows, trips, action }) {
  const ordered = [...rows].sort((a, b) => b.revision - a.revision)
  return <ul className="report-versions" aria-label="Lịch sử báo cáo">
    {ordered.map((row, index) => {
      const tripNumber = trips?.find(item => item.id === row.tripId)?.number
      return <li key={row.id}>
        <div className="report-version-info">
          <Icon name="report" size={22} />
          <div><strong>Phiên bản {row.revision}</strong>{index === 0 && <small className="report-version-latest">Mới nhất</small>}
            <p>{tripNumber != null && <><b>Chuyến {tripNumber}</b> · </>}{time(row.createdAt)}</p>
          </div>
        </div>
        <div className="report-version-state">
          <span data-complete={row.complete}>{row.complete ? 'Hoàn thành' : 'Chưa hoàn thành'}</span>
          <strong data-status={row.status}>{reportStatus[row.status]}</strong>
        </div>
        <div className="report-version-action">{action(row)}</div>
        {row.reviewNote && <p className="report-version-note"><strong>Ghi chú xử lý:</strong> {row.reviewNote}</p>}
      </li>
    })}
  </ul>
}

export function ArchivedFieldReport({ data, serverTime }) {
  const [area, setArea] = useState('reports')
  return <div className="archived-field-report">
    <div className="archived-field-report__heading">
      <strong>Phiên bản {data.report.revision}{data.trip?.number != null && ' · Chuyến ' + data.trip.number}</strong>
      <span>Chỉ xem · Nội dung tại thời điểm gửi</span>
    </div>
    <nav className="installation-work-nav" aria-label="Nội dung báo cáo">
      {reportSections.map(([key, label]) => <button key={key} type="button" className="app-ui-button"
        aria-current={area === key ? 'page' : undefined} onClick={() => setArea(key)}>{label}</button>)}
    </nav>
    <section aria-label={reportSections.find(([key]) => key === area)?.[1]}>
      <FieldReportContent data={data} serverTime={serverTime} area={area} />
    </section>
  </div>
}

export function FieldReportContent({ data, serverTime, area = 'all', technicianName }) {
  const technicianLabel = id => technicianName && id === data.report.technicianId ? technicianName : 'KTV #' + id
  const catalog = useInstallationHardware(area !== 'devices' && !!(data.wiring?.length && data.devices?.some(d => d.sensorBoardCode)))
  const showArea = value => area === 'all' || area === value
  return <>
    {data.tests?.some(t => t.id === data.basisTestId && t.state === 'Simulated') &&
      <p className="field-report-warning" role="status"><strong>Báo cáo sử dụng dữ liệu mẫu.</strong> Nghiệm thu trên Development có thể tạo liên kết thanh toán thật. Nếu cần kiểm thử thật, hãy trả báo cáo cho KTV.</p>}
    {showArea('reports') && <div className="field-report">
    <dl className="field-report__facts">
      {data.farmName && <div><dt>Nông trại</dt><dd>{data.farmName}</dd></div>}
      <div><dt>Kết quả lắp đặt</dt><dd>{data.report.complete ? 'Lắp đặt hoàn thành' : 'Lắp đặt chưa hoàn thành'}</dd></div>
      <div><dt>Trạng thái duyệt</dt><dd>{reportStatus[data.report.status]}</dd></div>
      <div><dt>Thời điểm gửi{area === 'all' && data.report.technicianId && ' · ' + technicianLabel(data.report.technicianId)}</dt><dd>{time(data.report.createdAt)}</dd></div>
    </dl>
    {data.report.notes && <p><strong>Ghi chú của KTV</strong><br />{data.report.notes}</p>}
    {data.wiring?.length > 0 && <section><h3>Chân nối thực tế ({data.wiring.length})</h3>
    <div className="field-report__wiring">
    <div aria-hidden="true"><span>Khu vực</span><span>Cảm biến</span><span>Chân nối</span><span>Gateway</span></div>
    {data.wiring.map(row => {
      const sensor = data.devices.find(device => device.serialId === row.sensorSerialId)
      const gateway = data.devices.find(device => device.serialId === row.gatewaySerialId)
      const zone = data.zones.find(item => item.id === gateway?.zoneId)
      return <div key={row.sensorSerialId}>
        <strong>{zone?.name ?? 'Zone'}</strong>
        <div>{sensor?.name ?? 'Cảm biến'}<DeviceIdentifier inline ambiguous label="số sê-ri cảm biến" value={sensor?.serial ?? String(row.sensorSerialId)} /></div>
        <span><b>{pinLabel(catalog.data?.boards, gateway?.sensorBoardCode, row.pin)}</b></span>
        <div><small>Gateway</small><DeviceIdentifier inline ambiguous label="số sê-ri Gateway" value={gateway?.serial ?? String(row.gatewaySerialId)} /></div>
      </div>
    })}</div></section>}
    {data.cropActions?.length > 0 && <ul>{data.cropActions.map(action => <li key={action.setupId}>
      Thiết bị #{action.setupId} · {action.note}
      {action.latitude != null && ' · ' + action.latitude + ', ' + action.longitude}
    </li>)}</ul>}
    {data.report.reason && <p>Nguyên nhân: {data.report.reason}</p>}
    {data.report.reviewNote && <p>Ghi chú xử lý: {data.report.reviewNote}</p>}
    {data.report.proposedReturnVisitAt && <p>Lịch quay lại dự kiến {time(data.report.proposedReturnVisitAt)}</p>}
    <div className="field-report__photos">
      {[[ 'Ảnh đến trang trại', data.arrivalImages ], [ 'Ảnh lắp đặt', data.images ]].map(([label, images]) =>
        <section key={label}><h3>{label} ({images?.length ?? 0})</h3>
          {images?.length ? <EvidenceImages vietnamese images={images} /> : <p>Chưa có ảnh</p>}
        </section>)}
    </div>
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
    </details>}</div>}
    {showArea('progress') && <TripProgress trip={data.trip} serverTime={serverTime} archived />}
    {showArea('devices') && <>
    {area === 'devices' && <SnapshotOverview view={reportView(data)} />}
    {data.surveyGeometry && <InstallationBoundarySummary technicianLabel={technicianLabel} showMap={area !== 'devices'} survey={data.surveyGeometry} geometry={data.actualGeometry} devices={data.devices} />}
    {data.verification && <><h3>Xác minh thông tin khảo sát</h3><VerificationTable verification={data.verification} /></>}
    <DeviceGroups {...data} technicianLabel={technicianLabel} />
    <h3>Dự phòng chưa sử dụng khi lập báo cáo</h3>
    <SpareSummary devices={data.devices} />
    <FaultList faults={data.faults} />
    {data.shortages && <ShortageList rows={data.shortages} zones={data.zones} />}
    </>}
    {showArea('tests') && <ReportTestEvidence key={data.report.id} tests={data.tests} basisId={data.basisTestId} />}
  </>
}
