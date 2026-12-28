import { useState } from 'react'
import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { measurementLabels } from '../api/installationHardware'
import './SampleReadings.css'
import './InstallationDeviceSummary.css'

function SensorReading({ sensor, entry, channels, sample }) {
  const measurements = entry?.target.measurements ?? sensor.channels ?? []
  const metadata = channels.find(channel => sensor.serialId != null && channel.serialId === sensor.serialId ||
    measurements.some(item => item.channelId != null && item.channelId === channel.id))
  const passed = entry?.status === 'Passed'
  return <li>
    <div className="sample-sensor-info">
      <h4>{metadata?.deviceName || sensor.sku || 'Cảm biến'}</h4>
      <DeviceIdentifier inline ambiguous label="số sê-ri cảm biến" value={sensor.serial} />
      <div className="sample-sensor-meta">
        <span className={passed ? 'sample-received' : 'sample-pending'}>
          {passed ? sample ? 'Đã nhận dữ liệu mẫu' : 'Đạt' : entry ? 'Chưa đạt' : 'Chưa có kết quả'}
        </span>
      </div>
    </div>
    <dl className="sample-measures">{measurements.map(item => {
      const code = item.measurementCode
      const channel = channels.find(c => item.channelId != null && c.id === item.channelId)
      const reading = entry?.observations?.filter(r => r.channelId === item.channelId && r.isValid !== false && r.value != null).at(-1)
      return <div key={item.channelId ?? item.channelCode ?? code} data-measure={code}>
        <dt>{measurementLabels[code] ?? code}</dt>
        <dd>{reading ? [reading.value.toLocaleString('vi-VN'), channel?.unit].filter(Boolean).join(' ') : '—'}</dd>
        {reading?.measuredAt && <small>{time(reading.measuredAt)}</small>}
      </div>
    })}</dl>
  </li>
}

export function ReportTestEvidence({ tests, basisId }) {
  const [selected, setSelected] = useState(null)
  if (!tests?.length) return <p>Phiên bản báo cáo này chưa có dữ liệu từ lần kiểm thử toàn nông trại.</p>
  const test = tests.find(t => t.id === selected) ?? tests.find(t => t.id === basisId) ?? tests[0]
  const { snapshot, results } = test
  const sample = test.state === 'Simulated'
  const count = rows => rows?.length ? rows.filter(row => row.status === 'Passed').length + '/' + rows.length +
    (sample ? ' cảm biến có dữ liệu mẫu' : ' cảm biến đạt') : 'Chưa có kết quả'
  const reading = (sensor, entry) => <SensorReading key={sensor.setupId} sensor={sensor} entry={entry}
    channels={snapshot.channels ?? []} sample={sample} />
  return <div className="report-tests">
    <div className="report-tests__tabs" role="group" aria-label="Chọn lần kiểm thử">
      {tests.map(item => <button type="button" key={item.id} aria-pressed={item.id === test.id}
        className="app-ui-button" onClick={() => setSelected(item.id)}>
        Lần {item.number}{item.id === basisId && ' · Căn cứ báo cáo'}
      </button>)}
    </div>
    <div className="report-tests__summary" aria-live="polite">
      <strong>{count(results)}</strong>
      {sample && <span>Dữ liệu mẫu</span>}
      {snapshot.isPartial && <span>Kiểm thử một phần</span>}
      <time>{time(test.flightStartedAt ?? test.preparedAt)}</time>
    </div>
    {snapshot.zones.map(zone => {
      const entries = (results ?? []).filter(row => row.target.zoneId === zone.id)
      return <section className="sample-zone" key={zone.id}>
        <header><h3>{zone.name}</h3><span>{count(entries)}</span></header>
        {snapshot.sampleDevices
          ? <ul className="sample-sensors">{entries.map(entry => reading(entry.target, entry))}</ul>
          : snapshot.configurations.filter(v => v.configuration.zoneId === zone.id).map(version => <div key={version.id}>
            <div className="sample-gateway-title">
              <strong>Gateway <DeviceIdentifier inline ambiguous label="số sê-ri Gateway" value={version.configuration.sensorGatewaySerial} /></strong>
              <span>Cấu hình v{version.version}</span>
              <span>Bộ thu UAV · {version.uavGatewayAcknowledgedAt ? 'Đã xác nhận' : 'Chưa xác nhận'}</span>
              <span>Gateway cảm biến · {version.sensorGatewayAcknowledgedAt ? 'Đã xác nhận' : 'Chưa xác nhận'}</span>
            </div>
            <ul className="sample-sensors">{version.configuration.sensors.map(sensor =>
              reading(sensor, entries.find(row => row.target.setupId === sensor.setupId)))}</ul>
          </div>)}
      </section>
    })}
  </div>
}
