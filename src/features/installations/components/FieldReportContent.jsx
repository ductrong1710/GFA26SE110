import SnapshotOverview from './SnapshotOverview'
import { reportView } from '../utils/installationReadings'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { VerificationTable } from '../../consultations/components/SurveyVerification'
import { InstallationBoundarySummary } from './InstallationBoundaries'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { measurementLabels } from '../api/installationHardware'
import { pinLabel, useInstallationHardware } from '../api/installationHardware'
import { reportStatus } from '../constants/fieldWork.js'
import { InventorySampleResults } from './InventorySampleResults'
import { TripProgress } from './TripProgress.jsx'
import { DeviceGroups, SpareSummary } from './InstallationDeviceGroups.jsx'
import { ShortageList, FaultList } from './FieldFaults.jsx'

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

export function FieldReportContent({ data, serverTime, area = 'all' }) {
  const catalog = useInstallationHardware(area !== 'devices' && !!(data.wiring?.length && data.devices?.some(d => d.sensorBoardCode)))
  const showArea = value => area === 'all' || area === value
  return <>
    {data.tests?.some(t => t.id === data.basisTestId && t.state === 'Simulated') &&
      <p role="status"><strong>Báo cáo sử dụng dữ liệu mẫu.</strong> Nghiệm thu trên Development có thể tạo liên kết thanh toán thật. Nếu cần kiểm thử thật, hãy trả báo cáo cho KTV.</p>}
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
        {' → '}{pinLabel(catalog.data?.boards, gateway?.sensorBoardCode, row.pin)} · Gateway {gateway?.serial ?? row.gatewaySerialId}</li>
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
    {area === 'devices' && <SnapshotOverview view={reportView(data)} />}
    {data.surveyGeometry && <InstallationBoundarySummary showMap={area !== 'devices'} survey={data.surveyGeometry} geometry={data.actualGeometry} devices={data.devices} />}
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

export function ReportTestEvidence({ tests, basisId }) {
  if (!tests?.length) return <p>Phiên bản báo cáo này chưa có dữ liệu từ lần kiểm thử toàn nông trại.</p>
  return <>{tests.map(test => {
    const result = test.results ?? []
    return <details key={test.id} open={test.id === basisId ? true : undefined}>
      <summary>Lần {test.number}{test.state === 'Simulated' && ' · Dữ liệu mẫu'}{test.id === basisId && ' · Căn cứ báo cáo'} · {
        result.length ? result.filter(row => row.status === 'Passed').length + '/' + result.length + ' đạt' : 'Chưa có kết quả'}</summary>
      {test.snapshot.sampleDevices ? <InventorySampleResults test={test} /> : test.snapshot.zones.map(zone => {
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
