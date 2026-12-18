import { hourlySeries, recentAnalyticsRange } from '../../monitoring/api/analytics.js'

export function getAdminDashboard(workspace, management, operations) {
  const directory = management?.users ?? []
  const counts = new Map()
  const byZone = new Map()
  for (const zone of workspace.zones) {
    if (!counts.has(zone.farmId)) counts.set(zone.farmId, { zoneCount: 0, sensorCount: 0, onlineCount: 0 })
    const group = counts.get(zone.farmId)
    group.zoneCount++
    byZone.set(zone.id, group)
  }
  for (const node of operations.sensorNodes) {
    const group = byZone.get(node.zoneId)
    if (!group) continue
    group.sensorCount++
    if (node.status === 'ONLINE' && node.isActive) group.onlineCount++
  }
  const currentAlerts = management?.alerts ?? []
  const currentMissions = operations.missions ?? []
  const devices = [...operations.sensorNodes, ...operations.uavs, ...operations.gateways]
  const unresolved = currentAlerts.filter(({ status }) => status !== 'CLOSED')
  return {
    totalUsers: directory.length, totalSensors: operations.sensorNodes.length,
    offlineDevices: devices.filter(({ status, isActive }) => status === 'OFFLINE' && isActive !== false).length,
    openAlerts: unresolved.length, activeMissions: currentMissions.filter(({ status }) => status === 'RUNNING').length,
    pendingSync: (operations.syncBatches ?? []).filter(({ status }) => ['PENDING', 'SYNCING'].includes(status)).length,
    criticalAlerts: unresolved.filter(({ severity }) => severity === 'CRITICAL').sort((a, b) => b.openedAt.localeCompare(a.openedAt)),
    farms: workspace.farms.map(farm => ({
      ...farm, ...(counts.get(farm.id) ?? { zoneCount: 0, sensorCount: 0, onlineCount: 0 }),
    })),
    deviceGroups: [['Nút cảm biến', operations.sensorNodes.filter(({ isActive }) => isActive)], ['Thiết bị bay', operations.uavs], ['Bộ thu dữ liệu', operations.gateways]].map(([name, records]) => ({
      name, total: records.length, offline: records.filter(({ status }) => status !== 'ONLINE').length,
      lowBattery: records.filter(({ batteryPercent }) => batteryPercent != null && batteryPercent <= (management?.settings?.lowBatteryPercent ?? 20)).length,
    })),
    missions: [...currentMissions].sort((a, b) => Number(b.status === 'RUNNING') - Number(a.status === 'RUNNING') || (b.scheduledStartAt ?? '').localeCompare(a.scheduledStartAt ?? '')),
    activity: [
      ...(management?.activity ?? []).map((event) => ({ ...event, id: `management-${event.id}` })),
      ...(workspace.activity ?? []).map((event) => ({ ...event, id: `local-${event.id}` })),
      ...currentAlerts.filter(({ acknowledgedByUserId }) => acknowledgedByUserId).map((alert) => ({ id: `alert-${alert.id}`, userId: alert.acknowledgedByUserId, at: alert.acknowledgedAt, title: 'Cảnh báo đã ghi nhận', description: alert.title })),
    ].sort((a, b) => Date.parse(b.at) - Date.parse(a.at)).slice(0, 6)
      .map((event) => ({ ...event, userName: directory.find(({ id }) => id === event.userId)?.fullName ?? 'Người dùng không xác định' })),
  }
}

import { missionPlanProgress } from '../../missions/api/planning.js'
export function formatSnapshotAge(timestamp) {
  if (!timestamp) return 'Không có dữ liệu'
  const minutes = Math.max(0, Math.floor((Date.now() - Date.parse(timestamp)) / 60000))
  if (minutes < 1) return 'Vừa xong'
  if (minutes < 60) return `${minutes} phút trước`
  const hours = Math.floor(minutes / 60)
  return `${hours} giờ trước`
}

// One farm-scoped view model. All counts and readings come from supplied API records.
export function getFarmOwnerDashboard(farmId, workspace, alertRecords, nodeRecords, operations) {
  const farm = workspace.farms.find(({ id }) => id === farmId)
  if (!farm) return null
  const zones = workspace.zones.filter((zone) => zone.farmId === farmId)
  const zoneIds = new Set(zones.map(zone => zone.id))
  const nodes = nodeRecords.filter(({ zoneId }) => zoneIds.has(zoneId))
  const nodeIds = new Set(nodes.map(({ id }) => id))
  const channels = (operations.sensorChannels ?? []).filter(({ sensorNodeId }) => nodeIds.has(sensorNodeId))
  const farmMissions = (operations?.missions ?? []).filter((mission) => mission.farmId === farmId)
  const missionIds = new Set(farmMissions.map(({ id }) => id))
  const activeMissions = farmMissions.filter(({ status }) => status === 'RUNNING')
  const openAlerts = alertRecords.filter((alert) => alert.farmId === farmId && alert.status !== 'CLOSED')
  const importantAlerts = openAlerts.filter(({ severity }) => ['CRITICAL', 'WARNING'].includes(severity))
    .sort((a, b) => Number(b.severity === 'CRITICAL') - Number(a.severity === 'CRITICAL') || Date.parse(b.openedAt) - Date.parse(a.openedAt))
  const batches = (operations?.syncBatches ?? []).filter(({ missionId }) => missionIds.has(missionId))
  const receipts = new Map()
  for (const receipt of operations.syncReceipts ?? []) {
    // Preserve the first receipt, including its original timestamp.
    if (!receipts.has(receipt.readingId)) receipts.set(receipt.readingId, receipt)
  }
  const farmChannels = new Set(channels.map(channel => channel.id))
  const received = (operations.readings ?? []).map((reading) => {
    const receipt = receipts.get(reading.id)
    return receipt ? { ...reading, receivedAt: receipt.receivedAt } : reading
  }).filter((reading) => reading.isValid && Number.isFinite(reading.value) && reading.receivedAt && farmChannels.has(reading.sensorChannelId))
  const latestSyncAt = received.reduce((latest, reading) => !latest || reading.receivedAt > latest ? reading.receivedAt : latest, null)
  const perChannel = new Map()
  for (const row of received) {
    if (!perChannel.has(row.sensorChannelId)) perChannel.set(row.sensorChannelId, [])
    perChannel.get(row.sensorChannelId).push(row)
  }
  const latestReading = (id, to = new Date().toISOString()) => {
    let latest
    for (const row of perChannel.get(id) ?? []) {
      if (row.measuredAt <= to && (!latest || row.measuredAt.localeCompare(latest.measuredAt) > 0)) latest = row
    }
    return latest
  }
  const environment = (operations.sensorTypes ?? []).map((type) => {
    const typeId = type.id
    const matching = channels.filter((channel) => channel.sensorTypeId === typeId && channel.isActive
      && nodes.some((node) => node.id === channel.sensorNodeId && node.status === 'ONLINE' && node.isActive))
    const readings = matching.map((channel) => latestReading(channel.id)).filter(Boolean)
    const average = (values) => values.length ? Number((values.reduce((sum, reading) => sum + reading.value, 0) / values.length).toFixed(type.precision ?? 1)) : null
    const channelIds = new Set(matching.map(channel => channel.id))
    const series = hourlySeries(received.filter(row => channelIds.has(row.sensorChannelId)), operations.range ?? recentAnalyticsRange())
    return { ...type, name: type.name, value: average(readings), series,
      sensorCount: readings.length, attentionCount: importantAlerts.filter((alert) => matching.some(({ id }) => id === alert.sensorChannelId)).length }
  })
  const activity = [
    ...batches.filter(({ acceptedCount }) => acceptedCount > 0).map((batch) => ({
      id: `sync-${batch.id}`, title: 'Đã đồng bộ dữ liệu cảm biến',
      description: `Đã nhận ${batch.acceptedCount} kết quả đo từ ${farmMissions.find(({ id }) => id === batch.missionId).name}.`,
      at: batch.completedAt ?? batch.records.filter(({ status }) => status === 'ACCEPTED')
        .map(({ readingId }) => received.find(({ id }) => id === readingId)?.receivedAt)
        .filter(Boolean).sort().at(-1), icon: 'database',
    })),
    ...farmMissions.filter(({ status }) => status === 'COMPLETED').map((mission) => ({ id: `mission-${mission.id}`, title: 'Đã hoàn thành nhiệm vụ bay', description: mission.name, at: mission.completedAt, icon: 'mission' })),
    ...alertRecords.filter((alert) => alert.farmId === farmId && alert.acknowledgedAt).map((alert) => ({ id: `alert-${alert.id}`, title: 'Đã ghi nhận cảnh báo', description: alert.title, at: alert.acknowledgedAt, icon: 'check' })),
  ].sort((a, b) => Date.parse(b.at) - Date.parse(a.at)).slice(0, 7)
  return { farm, zones, nodes, onlineSensors: nodes.filter(({ status, isActive }) => status === 'ONLINE' && isActive).length,
    activeMissionCount: activeMissions.length, currentMission: activeMissions.length ? operations ? {
      ...activeMissions[0], uav: operations.uavs.find(({ id }) => id === activeMissions[0].uavId), gateway: operations.gateways.find(({ id }) => id === activeMissions[0].gatewayId),
      progress: { ...missionPlanProgress(activeMissions[0], operations), batteryPercent: operations.uavs.find(({ id }) => id === activeMissions[0].uavId)?.batteryPercent },
      waypoints: operations.missionWaypoints.filter(({ missionId }) => missionId === activeMissions[0].id),
      targets: operations.missionTargets.filter(({ missionId }) => missionId === activeMissions[0].id).map((target) => ({ ...target, sensorNode: nodeRecords.find(({ id }) => id === target.sensorNodeId) })),
    } : null : null,
    openAlertCount: openAlerts.length, importantAlerts, environment, activity, latestSyncAt,
    health: importantAlerts.some(({ severity }) => severity === 'CRITICAL') ? 'Cần kiểm tra' : openAlerts.length ? 'Cần theo dõi' : nodes.length ? 'Ổn định' : 'Không có dữ liệu' }
}
