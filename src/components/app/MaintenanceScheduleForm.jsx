import { parseVietnamDateTime, vietnamDateTimeInput } from '../../utils/display'
import { useState } from 'react'
import { api } from '../../services/api'
import { listAll } from '../../services/api/resources'
import { useApiQuery } from '../../services/api/useApiQuery'
import ApiState from './ApiState'

export default function MaintenanceScheduleForm({ schedule, onSaved, onReload, onBusyChange, busy = false }) {
  const [values, setValues] = useState({ policy: schedule?.policy ?? '', deviceType: schedule?.deviceType ?? 'UAV',
    technicianId: schedule?.technicianId ?? '', intervalDays: schedule?.intervalDays ?? 30,
    nextDueAt: vietnamDateTimeInput(schedule?.nextDueAt), enabled: schedule?.enabled ?? true })
  const [mode, setMode] = useState(schedule?.rentalDeviceAssignmentId ? 'CURRENT' : 'TYPE')
  const [page, setPage] = useState(1)
  const [contractId, setContractId] = useState('')
  const [assignmentId, setAssignmentId] = useState('')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const technicians = useApiQuery('maintenance-technicians', signal => listAll('/api/installation-jobs/technicians', {}, signal))
  const contracts = useApiQuery(`maintenance-rentals:${page}`, signal => api.request('/api/rental-contracts', { query: { page }, signal }), mode === 'DEVICE')
  const contract = useApiQuery(`maintenance-rental:${contractId}`, signal => api.request(`/api/rental-contracts/${contractId}`, { signal }), mode === 'DEVICE' && Boolean(contractId))
  const devices = contract.data?.status !== 'ENDED' ? (contract.data?.devices ?? []).filter(row => !row.returnedAt) : []
  const field = name => ({ value: values[name], onChange: event => setValues({ ...values, [name]: event.target.value }) })
  async function save(event) {
    event.preventDefault(); if (pending || busy) return
    setError('')
    if (mode === 'DEVICE' && !devices.some(row => row.id === Number(assignmentId))) { setError("Chọn thiết bị thuê hiện đang được giao."); return }
    setPending(true); onBusyChange?.(true)
    try {
      onSaved(await api.request(schedule ? `/api/maintenance-schedules/${schedule.id}` : '/api/maintenance-schedules', {
        method: schedule ? 'PUT' : 'POST', body: { policy: values.policy.trim(), intervalDays: Number(values.intervalDays),
          nextDueAt: parseVietnamDateTime(values.nextDueAt).toISOString(), technicianId: values.technicianId ? Number(values.technicianId) : null, enabled: values.enabled,
          expectedRevision: schedule?.revision ?? 0, deviceType: mode === 'TYPE' ? values.deviceType : null,
          rentalDeviceAssignmentId: mode === 'CURRENT' ? schedule.rentalDeviceAssignmentId : mode === 'DEVICE' ? Number(assignmentId) : null },
      }))
    } catch (cause) { setError(cause.message) } finally { setPending(false); onBusyChange?.(false) }
  }
  return <form className="management-form" aria-label="Lịch bảo trì" onSubmit={save}>
    <ApiState loading={technicians.loading} error={technicians.error} reload={technicians.reload} />
    <fieldset disabled={pending || busy} className="management-form"><legend>{schedule ? "Chỉnh sửa lịch" : "Tạo lịch bảo trì"}</legend>
      <label>Phạm vi lịch<select value={mode} onChange={event => { setMode(event.target.value); setContractId(''); setAssignmentId('') }}>
        <option value="TYPE">Loại thiết bị</option><option value="DEVICE">Chọn thiết bị thuê</option>
        {schedule?.rentalDeviceAssignmentId && <option value="CURRENT">Giữ thiết bị thuê hiện tại #{schedule.rentalDeviceAssignmentId}</option>}
      </select></label>
      {mode === 'TYPE' && <label>Loại thiết bị<select {...field('deviceType')}><option value="UAV">UAV</option><option value="GATEWAY">Bộ thu dữ liệu</option><option value="SENSOR">Cảm biến</option></select></label>}
      {mode === 'DEVICE' && <>
        <ApiState loading={contracts.loading} error={contracts.error} reload={contracts.reload} />
        <label>Hợp đồng thuê<select required value={contractId} onChange={event => { setContractId(event.target.value); setAssignmentId('') }}>
          <option value="">Chọn hợp đồng</option>{(contracts.data?.items ?? []).filter(row => row.status !== 'ENDED').map(row => <option key={row.id} value={row.id}>Hợp đồng #{row.id} · Nông trại #{row.farmId}</option>)}
        </select></label>
        <div className="management-row-actions"><button type="button" disabled={page === 1 || contracts.loading} onClick={() => { setPage(page - 1); setContractId(''); setAssignmentId('') }}>Hợp đồng trước</button><span>Trang {page}</span>
          <button type="button" disabled={contracts.loading || page * 20 >= (contracts.data?.pagination?.totalItems ?? 0)} onClick={() => { setPage(page + 1); setContractId(''); setAssignmentId('') }}>Hợp đồng tiếp theo</button></div>
        <ApiState loading={contract.loading} error={contract.error} reload={contract.reload} />
        <label>Thiết bị thuê<select required value={assignmentId} onChange={event => setAssignmentId(event.target.value)} disabled={!contract.data || contract.loading}>
          <option value="">Chọn thiết bị</option>{devices.map(row => <option key={row.id} value={row.id}>{row.code} · {row.name}</option>)}
        </select></label>
      </>}
      <label>Chính sách dịch vụ<textarea required maxLength={2000} {...field('policy')} /></label>
      <label>Chu kỳ (ngày)<input type="number" required min="1" max="3650" step="1" {...field('intervalDays')} /></label>
      <label>Lần bảo trì tiếp theo<input type="datetime-local" required {...field('nextDueAt')} /></label>
      <p>Đây là lịch kiểm tra bổ sung, độc lập với lịch 3 tháng tự sinh theo hợp đồng. Đến hạn lịch bổ sung, hệ thống tạo công việc chờ quản trị viên phân công.</p>
      <label>Kỹ thuật viên gợi ý (không bắt buộc)<select {...field('technicianId')}><option value="">Quản trị viên phân công khi đến hạn</option>{(technicians.data ?? []).map(row => <option key={row.id} value={row.id}>{row.fullName}</option>)}</select></label>
      <label><input type="checkbox" checked={values.enabled} onChange={event => setValues({ ...values, enabled: event.target.checked })} />Đang bật</label>
      <button className="app-ui-button" disabled={technicians.loading || !!technicians.error || (mode === 'DEVICE' && (contract.loading || !!contract.error))}>{schedule ? "Lưu lịch" : "Tạo lịch"}</button>
    </fieldset>
    {error && <p role="alert">{error}</p>}
    {error && schedule && <button type="button" disabled={pending} onClick={onReload}>Tải lại lịch và bỏ bản nháp</button>}
  </form>
}
