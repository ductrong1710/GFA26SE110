import DetailAction from '../../../shared/ui/DetailAction'
import ApiState from '../../../shared/components/ApiState'
import { useState } from 'react'
import { Link, useNavigate, useOutletContext } from 'react-router-dom'
import { useOperations } from '../../../app/providers/OperationsContext'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS } from '../../../app/config/permissions'
import { MISSION_STATUSES, MISSION_MODES, isGroundMission, missionPlanProgress } from '../api/planning'
import { displayTime } from '../../../shared/utils/display'
import { PageHeader, FilterBar, DataTable, StatusBadge, ProgressBar } from '../../../shared/ui'
import { getStatusLabel } from '../../../shared/ui/uiState'
import '../styles/missions.css'

export default function MissionsPage() {
  const { operations, startMissionPlan, loading, error, reload } = useOperations()
  const { farmWorkspace } = useOutletContext()
  const { can } = useAuth()
  const navigate = useNavigate()
  const create = can(PERMISSIONS.MISSIONS_CREATE)
  const blank = { executionMode: '', status: '', farm: '', uav: '', date: '', search: '' }
  const [filters, setFilters] = useState(blank)
  const [actionError, setActionError] = useState('')
  const [pending, setPending] = useState(false)
  const edit = async (mission) => { setPending(true); setActionError(''); try { await startMissionPlan(mission); navigate('/app/missions/create') } catch (e) { setActionError(e.message) } finally { setPending(false) } }
  const rows = operations.missions.filter((mission) => (!filters.status || mission.status === filters.status)
    && (!filters.executionMode || (mission.executionMode ?? 'UAV_FLIGHT') === filters.executionMode)
    && (!filters.farm || mission.farmId === Number(filters.farm)) && (!filters.uav || mission.uavId === Number(filters.uav))
    && (!filters.date || (mission.scheduledStartAt && new Date(Date.parse(mission.scheduledStartAt) + 7 * 3600000).toISOString().slice(0, 10) === filters.date))
    && `${mission.code} ${mission.name}`.toLowerCase().includes(filters.search.trim().toLowerCase()))
  const select = (key, label, items) => <label>{label}<select aria-label={label} value={filters[key]} onChange={(event) => setFilters({ ...filters, [key]: event.target.value })}><option value="">Tất cả</option>{items.map(([id, name]) => <option key={id} value={id}>{name}</option>)}</select></label>
  return <div className="app-ui missions-page"><ApiState loading={loading} error={error} reload={reload} />{actionError && <p role="alert">{actionError}</p>}<PageHeader eyebrow="VẬN HÀNH THU THẬP" title="Nhiệm vụ thu thập" description="Lập kế hoạch thu thập dữ liệu và theo dõi kết quả nhiệm vụ thu thập." actions={create && <button className="app-ui-button app-ui-button--primary" disabled={pending} onClick={() => edit()}>+ Tạo nhiệm vụ thu thập</button>} />
    <FilterBar label="Bộ lọc nhiệm vụ thu thập" actions={<button className="app-ui-button" onClick={() => setFilters(blank)}>Đặt lại bộ lọc</button>}>
      {select('executionMode', 'Loại nhiệm vụ', Object.entries(MISSION_MODES))}
      {select('status', 'Trạng thái', MISSION_STATUSES.map((status) => [status, getStatusLabel(status)]))}
      {select('farm', 'Nông trại', farmWorkspace.farms.map(({ id, name }) => [id, name]))}
      {select('uav', 'UAV', operations.uavs.map(({ id, code }) => [id, code]))}
      <label>Ngày (giờ Việt Nam)<input type="date" value={filters.date} onChange={(event) => setFilters({ ...filters, date: event.target.value })} /></label>
      <label>Tìm kiếm<input type="search" placeholder="Mã hoặc tên nhiệm vụ thu thập" value={filters.search} onChange={(event) => setFilters({ ...filters, search: event.target.value })} /></label>
    </FilterBar>
    <DataTable caption="Nhiệm vụ thu thập" rows={rows} onRowClick={(row) => navigate(`/app/missions/${row.id}`)} columns={[
      { key: 'code', header: 'Mã nhiệm vụ thu thập', render: (value, row) => <Link to={`/app/missions/${row.id}`}>{value}</Link> },
      { key: 'executionMode', header: 'Loại nhiệm vụ', render: mode => MISSION_MODES[mode ?? 'UAV_FLIGHT'] ?? 'Không xác định' },
      { key: 'name', header: 'Tên nhiệm vụ thu thập' }, { key: 'farmId', header: 'Nông trại', render: (id) => farmWorkspace.farms.find((farm) => farm.id === id)?.name ?? 'Chưa chọn' },
      { key: 'uavId', header: 'UAV', render: (id, row) => isGroundMission(row) ? 'Không sử dụng' : operations.uavs.find((uav) => uav.id === id)?.code ?? 'Chưa phân công' },
      { key: 'gatewayId', header: 'Bộ thu dữ liệu', render: (id) => operations.gateways.find((gateway) => gateway.id === id)?.code ?? 'Chưa phân công' },
      { key: 'targets', header: 'Mục tiêu thu thập', render: (_, row) => { const p = missionPlanProgress(row, operations); return row.progress ? `${p.collectedTargets}/${p.totalTargets}` : 'Xem chi tiết nhiệm vụ thu thập' } },
      { key: 'progress', header: 'Tiến độ', render: (_, row) => row.progress ? <ProgressBar value={missionPlanProgress(row, operations).percent} label="Thu thập dữ liệu" /> : 'Chưa có trong bản tóm tắt' },
      { key: 'status', header: 'Trạng thái', render: (status) => <StatusBadge status={status} /> },
      { key: 'scheduledStartAt', header: 'Giờ theo lịch', render: displayTime },
      { key: 'actions', header: 'Thao tác', render: (_, row) => create && row.status === 'PENDING' ? <button className="app-ui-button" onClick={() => edit(row)}>Tiếp tục bản nháp</button> : <DetailAction to={`/app/missions/${row.id}`} /> },
    ]} clientPageSize={10} footer={`${rows.length} nhiệm vụ thu thập trong phạm vi truy cập · Giờ Việt Nam (UTC+7)`} />
  </div>
}

