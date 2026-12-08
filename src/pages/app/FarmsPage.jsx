import FarmAccess from '../../components/app/FarmAccess'
import FarmSurveys from '../../components/app/FarmSurveys'
import { useEffect, useState } from 'react'
import { Link, useOutletContext, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../context/AuthContext'
import { PERMISSIONS } from '../../config/permissions'
import { useOperations } from '../../context/OperationsContext'
import { PageHeader, SectionCard, EmptyState, StatusBadge } from '../../components/app/ui'
import FarmRecordDialog from '../../components/app/FarmRecordDialog'
import FarmZoneMap from '../../components/app/FarmZoneMap'
import { RentalSupplementZoneAction } from './RentalSupplements'
import { CropConversionZoneAction } from './CropConversions'
import { ZoneExpansionFarmAction, ZoneExpansionLinks } from './ZoneExpansion'
import InstallationAcceptanceTile from '../../components/app/InstallationAcceptanceTile'
import '../../styles/admin-workspace.css'

export default function FarmsPage() {
  const { currentFarm, selectFarm, farmWorkspace, changeFarmRecord } = useOutletContext()
  const { can } = useAuth()
  const { operations } = useOperations()
  const { sensorNodes } = operations
  const canManage = can(PERMISSIONS.FARMS_MANAGE)
  const [params, setParams] = useSearchParams()
  const [selectedZoneId, setSelectedZoneId] = useState(null)
  const [dialog, setDialog] = useState(null)
  const [notice, setNotice] = useState('')
  const { farms, zones } = farmWorkspace
  const farm = farms.find(({ id }) => id === (params.has('farmId') ? Number(params.get('farmId')) : currentFarm.id))
  const farmZones = zones.filter(({ farmId }) => farmId === farm?.id)
  const zone = params.has('zoneId') ? farmZones.find(({ id }) => id === Number(params.get('zoneId')))
    : farmZones.find(({ id }) => id === selectedZoneId) ?? farmZones[0]
  useEffect(() => {
    if (params.has('farmId') && farm && farm.id !== currentFarm.id) selectFarm(farm.id)
  }, [params, farm, currentFarm.id, selectFarm])
  function choose(farmId, zoneId) {
    selectFarm(farmId)
    setSelectedZoneId(zoneId)
    if (params.has('farmId') || params.has('zoneId')) setParams(zoneId ? { farmId, zoneId } : { farmId }, { replace: true })
  }
  const zoneNodes = sensorNodes.filter(({ zoneId }) => zoneId === zone?.id)
  const openDialog = (kind, record) => { if (canManage) setDialog({ kind, record }) }
  const save = async (values) => {
    if (!canManage) throw new Error('This role has read-only access.')
    const next = await changeFarmRecord({ kind: dialog.kind, id: dialog.record?.id, values })
    if (!dialog.record) {
      if (dialog.kind === 'farm') choose(next.farms.at(-1).id, null)
      else { const added = next.zones.at(-1); choose(added.farmId, added.id) }
    }
    setNotice(`${dialog.kind === 'farm' ? 'Farm' : 'Zone'} saved successfully.`)
    setDialog(null)
  }
  return <div className="app-ui farms-page">
    <PageHeader eyebrow="FARM DIRECTORY" title="Farms & Zones" description="Explore your farms, growing areas, and sensor coverage."
      actions={canManage ? <><button className="app-ui-button" onClick={() => openDialog('farm')}>+ Add Farm</button><button className="app-ui-button app-ui-button--primary" disabled={!farm} onClick={() => openDialog('zone')}>+ Add Zone</button></> : <StatusBadge status="INFO" label="Read-only access" />} />
    <p className="admin-scope-note">Farms and zones from your authorized workspace.</p>
    {notice && <p className="farm-success" role="status">{notice}</p>}
    <div className="farms-layout">
      <SectionCard title="Farm hierarchy" description={`${farms.length} farms · ${zones.length} zones`} className="farm-hierarchy">
        <nav aria-label="Farm and zone hierarchy"><ul>{farms.map((item) => <li key={item.id}>
          <button className="farm-tree-farm" aria-current={farm?.id === item.id ? 'true' : undefined} onClick={() => choose(item.id, null)}>{item.name}<small>{zones.filter(({ farmId }) => farmId === item.id).length} zones</small></button>
          <ul>{zones.filter(({ farmId }) => farmId === item.id).map((child) => <li key={child.id}><button className="farm-tree-zone" aria-current={zone?.id === child.id ? 'true' : undefined} onClick={() => choose(item.id, child.id)}>{child.name}</button></li>)}</ul>
        </li>)}</ul></nav>
        {!farms.length && <EmptyState title="No farms yet" />}
      </SectionCard>
      <div className="farm-detail-column">
        {farm ? <>
          <SectionCard title={farm.name} description={farm.description} actions={canManage ? <button className="app-ui-button" onClick={() => openDialog('farm', farm)}>Edit Farm</button>
            : can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <ZoneExpansionFarmAction key={farm.id} farmId={farm.id} />}>
            {farm.boundaryReference && <p role="status">Ranh giới khảo sát tham khảo – Chưa kích hoạt</p>}
            {farm.areaHectares != null && <p>Diện tích theo polygon {farm.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 })} ha</p>}
            {can(PERMISSIONS.INCIDENTS_CREATE) && farm.isActive && <Link to={'/app/device-incidents/new?farmId=' + farm.id}>Báo sự cố tại nông trại</Link>}
            <FarmZoneMap farm={farm} zones={farmZones} selectedZoneId={zone?.id} onSelect={id => choose(farm.id, id)} nodes={sensorNodes} />
          </SectionCard>
          {can(PERMISSIONS.INSTALLATIONS_CONFIRM) && <InstallationAcceptanceTile farmId={farm.id} />}
          {!canManage && can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <ZoneExpansionLinks farmId={farm.id} />}
          <FarmAccess farm={farm} onChanged={() => changeFarmRecord({ kind: 'reload' })} />
          <FarmSurveys key={farm.id} farmId={farm.id} />
          <SectionCard title="Selected zone details" description={zone ? 'Coverage and boundary information' : 'Choose or add a growing area'} actions={zone && (canManage
            ? <button className="app-ui-button" onClick={() => openDialog('zone', zone)}>Edit Zone</button>
            : can(PERMISSIONS.RENTAL_SUPPLEMENTS) && <span key={zone.id}>
              <RentalSupplementZoneAction zoneId={zone.id} />{' '}
              <CropConversionZoneAction zoneId={zone.id} />
            </span>)}>
            {zone && can(PERMISSIONS.INCIDENTS_CREATE) && farm.isActive && <Link to={`/app/device-incidents/new?farmId=${farm.id}&zoneId=${zone.id}`}>Báo sự cố tại khu vực</Link>}
            {zone ? <dl className="farm-detail-grid">
              <div><dt>Name</dt><dd>{zone.name}</dd></div><div><dt>Description</dt><dd>{zone.description || 'No description provided'}</dd></div>
              <div><dt>Sensor Count</dt><dd>{zoneNodes.length}</dd></div><div><dt>Online / Offline Count</dt><dd>{zoneNodes.filter(({ status }) => status === 'ONLINE').length} online / {zoneNodes.filter(({ status }) => status === 'OFFLINE').length} offline</dd></div>
              <div><dt>Coordinates</dt><dd>{zone.latitude?.toFixed(5) ?? 'Not recorded'}, {zone.longitude?.toFixed(5) ?? 'Not recorded'}</dd></div><div><dt>Diện tích theo polygon</dt><dd>{zone.areaHectares == null ? 'Chưa ghi nhận' : zone.areaHectares.toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'}</dd></div>
            </dl> : <EmptyState title="No zones yet" description="Zones and sensor coverage will appear here when configured." />}
          </SectionCard>
        </> : <EmptyState title="No farm selected" description="Add a farm to start organizing zones." />}
      </div>
    </div>
    {canManage && dialog && <FarmRecordDialog key={`${dialog.kind}-${dialog.record?.id ?? 'new'}`} {...dialog} farm={farm} farms={farms} onSave={save} onClose={() => setDialog(null)} />}
  </div>
}
