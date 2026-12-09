import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import ApiState from '../../../shared/components/ApiState'
import { operationHistoryLabels } from '../../../shared/constants/operationLabels'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { displayTime, parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import { ElectronicRentalList } from '../components/ElectronicRentalList.jsx'

export default function RentalContractsPage() {
  const { can } = useAuth()
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState(null)
  const [values, setValues] = useState({ action: '', note: '', endAt: '', devicesReturned: false })
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const query = useApiQuery(`rental-contracts:${page}`, signal => api.request('/api/rental-contracts', { query: { page }, signal }))
  const [params, setParams] = useSearchParams()
  const linkedId = params.get('contractId')
  useEffect(() => {
    if (!/^[1-9]\d*$/.test(linkedId)) return
    const controller = new AbortController()
    open(linkedId, controller.signal)
    return () => controller.abort()
  }, [linkedId])
  function select(row) {
    setSelected(row)
    setValues({ action: row.status === 'DRAFT' ? 'activate' : 'extend', startAt: vietnamDateTimeInput(row.startAt), note: '', endAt: '', devicesReturned: false })
  }
  async function open(id, signal) {
    setPending(true); setError(''); setNotice(''); setSelected(null)
    try {
      const row = await api.request(`/api/rental-contracts/${id}`, { signal })
      if (!signal?.aborted) select(row)
    } catch (err) { if (!signal?.aborted) setError(err.message) } finally { if (!signal?.aborted) setPending(false) }
  }
  async function decide(event) {
    event.preventDefault(); if (pending) return
    setPending(true); setError(''); setNotice('')
    try {
      const body = { expectedRevision: selected.revision, note: values.note }
      if (values.action === 'confirm-start') body.startAt = parseVietnamDateTime(values.startAt).toISOString()
      if (values.action === 'extend') {
        const end = parseVietnamDateTime(values.endAt)
        if (!Number.isFinite(end.getTime()) || end <= new Date(selected.endAt)) throw new Error('Chọn ngày kết thúc thuê mới sau ngày kết thúc hiện tại.')
        body.endAt = end.toISOString()
      }
      if (values.action === 'end') {
        if (!values.devicesReturned) throw new Error('Xác nhận đã nhận lại toàn bộ thiết bị đã gán trước khi kết thúc hợp đồng.')
        body.devicesReturned = true
      }
      select(await api.request(`/api/rental-contracts/${selected.id}/${values.action}`, { method: 'POST', body,
        ...(values.action === 'activate' && { toastMessage: 'Đã kích hoạt hợp đồng thuê.' }) }))
      query.reload(); setNotice('Đã cập nhật hợp đồng thuê.')
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const field = name => ({ value: values[name], onChange: event => setValues({ ...values, [name]: event.target.value }) })
  return <><PageHeader title="Hợp đồng thuê" />
    {(can(P.RENTALS_MANAGE) || can(P.INSTALLATIONS_CONFIRM)) && <ElectronicRentalList />}
    <ApiState loading={query.loading} error={query.error} />{error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {selected && <SectionCard title={`Hợp đồng thuê #${selected.id}`} actions={<StatusBadge status={selected.status} />}>
      <dl><dt>Nông trại</dt><dd>#{selected.farmId}</dd><dt>Chủ nông trại</dt><dd>#{selected.ownerId}</dd><dt>Công việc lắp đặt</dt><dd>#{selected.installationJobId}</dd>
        <dt>Bắt đầu thuê</dt><dd>{displayTime(selected.startAt)}</dd><dt>Kết thúc thuê</dt><dd>{displayTime(selected.endAt)}</dd></dl>
      <h3>Thiết bị được gán</h3><ul>{selected.devices.map(device => <li key={device.id}><strong>{device.code} · {device.name}</strong>
        <p>{device.installationLocation}</p><p>{device.returnedAt ? `Đã hoàn trả ${displayTime(device.returnedAt)}` : 'Đã gán vào hợp đồng này'}</p>
        {can(P.INCIDENTS_CREATE) && !device.returnedAt && selected.status !== 'ENDED' &&
          <Link to={`/app/device-incidents/new?contractId=${selected.id}&assignmentId=${device.id}`}>Báo sự cố thiết bị {device.code}</Link>}</li>)}</ul>
      {can(P.RENTALS_MANAGE) && ['DRAFT', 'ACTIVE', 'EXPIRED'].includes(selected.status) && <form className="management-form" onSubmit={decide} aria-label="Quản lý hợp đồng thuê">
        <fieldset disabled={pending} className="management-form"><legend>Quản lý hợp đồng</legend>
          <label>Thao tác với hợp đồng<select {...field('action')}>
            {selected.status === 'DRAFT' ? <><option value="activate">Kích hoạt hợp đồng đã thống nhất</option><option value="confirm-start">Xác nhận hoặc đổi ngày bắt đầu thuê</option></> : <option value="extend">Ghi nhận gia hạn đã xác nhận</option>}
            <option value="end">Kết thúc sau khi nhận lại thiết bị</option>
          </select></label>
          {values.action === 'confirm-start' && <label>Ngày bắt đầu thuê đã thống nhất<input type="datetime-local" required {...field('startAt')} /></label>}
          {values.action === 'activate' && <p>Kích hoạt ngay nếu các bên đã thống nhất thời hạn thuê và đã đến ngày bắt đầu. Để lên lịch kích hoạt, chọn “Xác nhận hoặc đổi ngày bắt đầu thuê”.</p>}
          {values.action === 'extend' && <><p>Nhập thông tin gia hạn đã được các bên xác nhận bên ngoài hệ thống.</p><label>Ngày kết thúc thuê mới<input type="datetime-local" required {...field('endAt')} /></label></>}
          {values.action === 'end' && <label><input type="checkbox" required checked={values.devicesReturned} onChange={event => setValues({ ...values, devicesReturned: event.target.checked })} />Đã nhận lại toàn bộ thiết bị đã gán</label>}
          <label>Ghi chú quyết định<textarea required maxLength={2000} {...field('note')} /></label>
          <button type="submit">Lưu thao tác với hợp đồng</button>
        </fieldset>
      </form>}
      <h3>Lịch sử hợp đồng</h3><ol>{selected.history.map(item => <li key={item.id}><strong>{operationHistoryLabels[item.action] ?? getStatusLabel(item.action)}</strong> · {displayTime(item.createdAt)} · {item.userId == null ? 'Hệ thống' : `Người dùng #${item.userId}`}<p>{item.note?.replace(/^Automatically activated at agreed rental start\.$/, 'Tự động kích hoạt vào ngày bắt đầu thuê đã thống nhất.').replace(/^Rental period expired; devices remain reserved until recorded retrieval\.$/, 'Hợp đồng đã hết hạn. Thiết bị vẫn được giữ cho hợp đồng cho đến khi ghi nhận thu hồi.')}</p></li>)}</ol>
    </SectionCard>}
    {query.data?.items?.length > 0 && <DataTable caption="Hợp đồng luồng lịch sử" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'id', header: 'Hợp đồng' }, { key: 'farmId', header: 'Nông trại' }, { key: 'startAt', header: 'Bắt đầu thuê', render: displayTime },
      { key: 'endAt', header: 'Kết thúc thuê', render: displayTime }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button disabled={pending} onClick={() => linkedId && Number(linkedId) !== row.id ? setParams({ contractId: row.id }) : open(row.id)}>Mở hợp đồng #{row.id}</button> },
    ]} footer={query.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={query.data.pagination.totalPages} pageSize={query.data.pagination.pageSize}
      totalItems={query.data.pagination.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang hợp đồng thuê" />} />}
  </>
}
