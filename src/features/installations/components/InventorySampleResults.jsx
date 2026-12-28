import { DeviceIdentifier } from '../../../shared/components/DeviceIdentifier.jsx'
import { measurementLabels } from '../api/installationHardware'

export function InventorySampleResults({ test }) {
  const channels = new Map(test.snapshot.channels.map(channel => [channel.id, channel]))
  return <>{test.snapshot.zones.map(zone => {
    const sensors = test.results.filter(row => row.target.zoneId === zone.id)
    return <details key={zone.id} className="installation-test-zone">
      <summary>{zone.name} · {sensors.length} cảm biến mô phỏng</summary>
      <ul className="installation-test-sensors">{sensors.map(({ target, observations }) =>
        <li key={target.setupId}>
          <DeviceIdentifier label="Số sê-ri" value={target.serial} />
          {observations.map(reading => {
            const channel = channels.get(reading.channelId)
            return <p key={reading.channelId}>{measurementLabels[channel.measurement] ?? channel.measurement}
              {' · '}{reading.value} {channel.unit}</p>
          })}
        </li>)}</ul>
    </details>
  })}</>
}
