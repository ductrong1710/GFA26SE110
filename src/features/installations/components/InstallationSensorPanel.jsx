import ChannelHistory from '../../sensors/components/ChannelHistory'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { lazy, Suspense, useLayoutEffect, useRef, useState } from 'react'
import Icon from '../../../shared/components/Icon'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { hasPosition } from '../utils/installationPlacement'
import { channelKey } from '../utils/installationReadings'
import { measurementLabels } from '../api/installationHardware'
import '../styles/installation-sensors.css'

const History = lazy(() => import('./InstallationSensorHistory'))
const located = row => row.positionConfirmed && hasPosition(row)
const title = row => row.name || row.driverCode || row.serial
const identify = row => title(row)?.includes(row.serial) ? null : row.serial

function Measure({ row, mixed }) {
  const temperature = row.measurementCode?.includes('temperature')
  const moisture = /humidity|moisture/.test(row.measurementCode)
  return <div>
    <dt>{temperature ? <svg width="15" height="15" viewBox="0 0 24 24" stroke="#c46117" fill="none" strokeWidth="2" aria-hidden="true">
      <path d="M9 14V5a3 3 0 0 1 6 0v9a5 5 0 1 1-6 0M12 9v10" /></svg>
      : <span style={{ color: moisture ? '#237bc4' : '#176347' }}><Icon name={moisture ? 'droplet' : 'sensor'} size={15} /></span>}
      {measurementLabels[row.measurementCode] || row.name || row.measurementCode}</dt>
    <dd>{row.value == null ? 'Chưa có số đo' : row.value.toLocaleString('vi-VN') + (row.unit ? ' ' + row.unit : '')}</dd>
    {mixed && row.value != null && <small>{[row.simulated && 'Dữ liệu giả lập', row.measuredAt && time(row.measuredAt)].filter(Boolean).join(' · ')}</small>}
  </div>
}

function SensorCard({ device, gateway, zone, pin, active, select, basis }) {
  const [history, setHistory] = useState(false)
  const readings = device.overviewReadings
  const valid = readings.filter(r => r.value != null)
  const mixed = new Set(valid.map(r => [r.measuredAt, Boolean(r.simulated)].join())).size > 1
  const first = valid[0]
  return <article className="sensor-tile" data-active={active} data-serial={device.serialId}
    onClick={e => { if (located(device) && !e.target.closest('button,dialog')) select(device.serialId) }}>
    <header>
      <button type="button" className="sensor-focus" onClick={() => select(device.serialId)} disabled={!located(device)}>
        <Icon name="sensor" size={16} />{title(device)}
      </button>
      {(!device.operational || !!readings.length) && <button type="button" className="sensor-history" aria-haspopup="dialog" onClick={() => setHistory(true)}>
        <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
          <path d="M3 4v16h18M6 15l5-6 4 3 6-8" /></svg>Lịch sử đo
      </button>}
    </header>
    <small>{identify(device) && <span>{device.serial}</span>}
      {pin && <span>{identify(device) && ' · '}Chân {pin}</span>}
      {!located(device) && <span>{(identify(device) || pin) && ' · '}Chưa xác nhận vị trí</span>}</small>
    {valid.length || (device.operational && readings.length) ? <dl>{readings.map(row => <Measure key={channelKey(row)} row={row} mixed={mixed} />)}</dl> : <p>Chưa có số đo</p>}
    {!mixed && first && <footer>{first.measuredAt && <small>{time(first.measuredAt)}</small>}
      {first.simulated && <small className="sample-label">Dữ liệu giả lập</small>}</footer>}
    {history && device.operational && <ManagementDialog title="Lịch sử đo" description={[device.name, device.serial, zone.name].filter(Boolean).join(' · ')} onClose={() => setHistory(false)}>
      <ChannelHistory vietnamese channels={readings.map(row => ({ id: row.id, channelCode: measurementLabels[row.measurementCode] || row.name || row.channelCode }))} />
    </ManagementDialog>}
    {history && !device.operational && <Suspense fallback={<small>Đang mở lịch sử…</small>}>
      <History {...{ device, gateway, zone, pin, basis, readings }} onClose={() => setHistory(false)} />
    </Suspense>}
  </article>
}

export default function InstallationSensorPanel({ view, selectedZone, wiring, selection, select }) {
  const list = useRef(null)
  const zones = view.zones.filter(zone => !selectedZone || String(zone.id) === selectedZone)
  const links = new Map(wiring.map(link => [link.sensorSerialId, link]))
  const active = selection?.id
  useLayoutEffect(() => {
    if (active == null) return
    const panel = list.current
    const card = panel.querySelector('[data-active="true"]')
    if (!card) return
    const group = card.closest('details')
    if (group) group.open = true
    const bounds = panel.getBoundingClientRect()
    const item = card.getBoundingClientRect()
    if (item.top < bounds.top || item.bottom > bounds.bottom)
      panel.scrollTop += item.top - bounds.top - 5
  }, [active, selection, selectedZone])

  return <section ref={list} className="sensor-panel" aria-label="Dữ liệu thiết bị đã lắp">
    {zones.map(zone => {
      const rows = view.devices.filter(d => d.zoneId === zone.id)
      const gateways = rows.filter(d => d.deploymentRole === 'SENSOR_GATEWAY' || wiring.some(w => w.gatewaySerialId === d.serialId))
      const groups = new Map(gateways.map(d => [d.serialId, []]))
      const free = []
      const others = []
      for (const row of rows) {
        if (groups.has(row.serialId)) continue
        if (row.deploymentRole === 'SENSOR' || row.measurements?.length || row.overviewReadings.length || links.has(row.serialId))
          (groups.get(links.get(row.serialId)?.gatewaySerialId) ?? free).push(row)
        else others.push(row)
      }
      const card = (device, gateway) => <SensorCard key={device.serialId} {...{ device, gateway, zone, select }}
        active={active === device.serialId} basis={view.basis} pin={gateway && links.get(device.serialId)?.pin} />
      return <section key={zone.id} aria-label={'Thiết bị tại ' + zone.name}>
        {!selectedZone && <h3>{zone.name}</h3>}
        {!rows.length && <p>Khu vực này chưa có thiết bị.</p>}
        {gateways.map(gateway => {
          const sensors = groups.get(gateway.serialId)
          return <section key={gateway.serialId} aria-label={'Gateway ' + gateway.serial}>
            <details open>
              <summary data-serial={gateway.serialId} data-active={active === gateway.serialId}>
                <Icon name="sensor" size={17} /><span>{title(gateway)}
                  <small>{[identify(gateway), sensors.filter(s => !s.unlocatedChannels).length + ' cảm biến', gateway.connection].filter(Boolean).join(' · ')}</small></span>
                <Icon name="down" size={17} />
              </summary>
              {sensors.map(device => card(device, gateway))}
            </details>
          </section>
        })}
        {!!free.length && <section><h4>{view.archived ? 'Chưa có thông tin kết nối Gateway' : 'Chưa nối Gateway trong khu vực'}</h4>{free.map(device => card(device))}</section>}
        {others.map(device => <button key={device.serialId} type="button" disabled={!located(device)}
          data-active={active === device.serialId} onClick={() => select(device.serialId)}>{title(device)} · {device.serial}</button>)}
      </section>
    })}
    {!zones.length && <p>Chưa có khu vực trong dữ liệu lắp đặt.</p>}
  </section>
}
