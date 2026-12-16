import { useState } from 'react'
import { findInstallationDriver } from '../../installations/api/installationHardware'
import { isPointInsidePolygon } from '../../../shared/utils/geo'
import ConsultationReportMap from './ConsultationReportMap'
import { ReportWarning } from './ReportWarning.jsx'
import { farmDeviceRole } from '../utils/farmDeviceProposal.js'

export function ZoneConnectionWarnings({ zone, devicePoints, products, hardware }) {
  const lines = (zone.deviceRecommendations ?? []).map(item => {
    const product = products.get(item.publicContentId)
    return { ...item, driverCode: product ? product.driverCode : item.driverCode,
      sensorBoardCode: product ? product.sensorBoardCode : item.sensorBoardCode,
      deploymentRole: product ? product.deploymentRole : item.deploymentRole }
  })
  const hasLegacy = lines.some(line => line.deploymentRole === 'SENSOR' && !line.driverCode)
  const planned = lines.filter(line => line.driverCode)
  if (!planned.length && !hasLegacy) return null
  const drivers = hardware.data?.drivers ?? []
  const boards = hardware.data?.boards ?? []
  const productById = new Map(lines.map(line => [line.publicContentId, line]))
  const points = (devicePoints ?? []).filter(point => point.zoneKey === zone.key)
  const pointByKey = new Map(points.map(point => [point.key, point]))
  const capacity = (line, signal) => boards.find(board => board.code === line?.sensorBoardCode)?.pins
    .filter(pin => pin.signal === signal).length ?? 0
  const signalFor = line => findInstallationDriver(drivers, line?.driverCode)?.signal
  const warnings = ['ANALOG', 'DIGITAL'].flatMap(signal => {
    const required = planned.filter(line => signalFor(line) === signal).reduce((sum, line) => sum + line.quantity, 0)
    const available = lines.filter(line => line.deploymentRole === 'SENSOR_GATEWAY')
      .reduce((sum, line) => sum + line.quantity * capacity(line, signal), 0)
    const assigned = new Map()
    for (const point of points) {
      if (!point.sensorGatewayKey || signalFor(productById.get(point.publicContentId)) !== signal) continue
      assigned.set(point.sensorGatewayKey, (assigned.get(point.sensorGatewayKey) ?? 0) + 1)
    }
    const signalLabel = signal === 'ANALOG' ? 'Analog (A0)' : 'Digital'
    const result = []
    if (required > available) result.push(`Cần ${required} chân ${signalLabel}, có ${available} chân theo profile bo mạch.`)
    if ([...assigned].some(([key, count]) => {
      const line = productById.get(pointByKey.get(key)?.publicContentId)
      return line?.deploymentRole !== 'SENSOR_GATEWAY' || count > capacity(line, signal)
    })) result.push(`Có bộ thu cảm biến được gán vượt số chân ${signalLabel}.`)
    return result
  })
  if (planned.length && !drivers.length) warnings.push('Chưa tải được catalog để kiểm tra chân kết nối.')
  if (hasLegacy) warnings.push('Có SKU cảm biến chưa cài trình điều khiển. Kiểm tra với quản trị viên để xác định số chân cần dùng.')
  if (!warnings.length) return null
  return <ReportWarning><strong>{zone.name} · Kiểm tra kết nối</strong>
    <ul>{warnings.map(message => <li key={message}>{message}</li>)}</ul>
  </ReportWarning>
}

export function ProposedDeviceMap({ content, products, zoneKey, onChange, showMap = true, showEmptyMap = false }) {
  const [productId, setProductId] = useState('')
  const [message, setMessage] = useState('')
  const zones = content.zones.filter(zone => zone.key === zoneKey)
  const zone = zones[0]
  const items = (zone?.deviceRecommendations ?? []).filter(item =>
    !farmDeviceRole(products.find(product => product.id === item.publicContentId)?.deploymentRole ?? item.deploymentRole))
  const allPoints = content.devicePoints ?? []
  const points = allPoints.filter(point => point.zoneKey === zoneKey)
  const catalog = new Map(products.map(product => [product.id, product]))
  const details = id => {
    const item = items.find(row => row.publicContentId === id)
    return { sku: item?.sku ?? catalog.get(id)?.sku, role: item?.deploymentRole ?? catalog.get(id)?.deploymentRole }
  }
  const gateways = points.filter(point => details(point.publicContentId).role === 'SENSOR_GATEWAY')
  const chosen = items.find(item => item.publicContentId === Number(productId))
  const label = point => (details(point.publicContentId).sku ?? '#' + point.publicContentId) +
    ' · ' + (points.filter(item => item.publicContentId === point.publicContentId).findIndex(item => item.key === point.key) + 1)
  function place(latitude, longitude) {
    if (!chosen || !zone || !onChange) return
    const role = details(chosen.publicContentId).role
    if (role === 'UAV' || role === 'UAV_GATEWAY') {
      setMessage('SKU này thuộc phạm vi nông trại và không thể đặt trong khu vực.')
      return
    }
    if (!zone.boundary || !isPointInsidePolygon({ longitude, latitude }, zone.boundary)) {
      setMessage('Chọn một điểm trong ranh giới khu vực.')
      return
    }
    if (points.filter(point => point.publicContentId === chosen.publicContentId).length >= chosen.quantity) {
      setMessage('SKU này đã đủ số điểm. Xóa điểm cũ trước khi đặt lại.')
      return
    }
    setMessage('')
    onChange([...allPoints, { key: crypto.randomUUID(), zoneKey, publicContentId: chosen.publicContentId, latitude, longitude }])
  }
  if (!zone || (!onChange && !points.length && !showEmptyMap)) return null
  return <section className="report-review-section">
    <h3>Vị trí thiết bị · {zone.name}</h3>
    {onChange && <label>SKU cần đặt điểm<select value={chosen ? productId : ''} onChange={event => {
      setProductId(event.target.value)
      setMessage('')
    }}><option value="">Chọn SKU rồi bấm vào bản đồ</option>
      {items.map(item => <option key={item.publicContentId} value={item.publicContentId}>
        {details(item.publicContentId).sku ?? '#' + item.publicContentId} · {points.filter(p => p.publicContentId === item.publicContentId).length}/{item.quantity} điểm
      </option>)}
    </select></label>}
    {message && <p role="alert">{message}</p>}
    {showMap && <ConsultationReportMap farm={content} zones={zones} selected={zoneKey} readOnly summary
      devicePoints={points.map(point => ({ ...point, ...details(point.publicContentId), label: label(point) }))} onPlaceDevice={onChange && chosen ? place : undefined} />}
    <ul>{points.map(point => <li key={point.key}>
      <strong>{label(point)}</strong> · {point.latitude.toFixed(5)}, {point.longitude.toFixed(5)}
      {onChange && details(point.publicContentId).role === 'SENSOR' && <label>Bộ thu dữ liệu cảm biến dự kiến
        <select value={point.sensorGatewayKey ?? ''} onChange={event => onChange(allPoints.map(item =>
          item.key === point.key ? { ...item, sensorGatewayKey: event.target.value || null } : item))}>
          <option value="">Chưa phân bổ</option>
          {gateways.map(gateway => <option key={gateway.key} value={gateway.key}>{label(gateway)}</option>)}
        </select>
      </label>}
      {details(point.publicContentId).role === 'SENSOR_GATEWAY' && <p>
        {points.filter(item => item.sensorGatewayKey === point.key).length} cảm biến dự kiến
      </p>}
      {onChange && <button type="button" className="app-ui-button" onClick={() => onChange(allPoints
        .filter(item => item.key !== point.key)
        .map(item => item.sensorGatewayKey === point.key ? { ...item, sensorGatewayKey: null } : item))}>Xóa điểm</button>}
    </li>)}</ul>
  </section>
}
