import DetailAction from '../../shared/ui/DetailAction'
import { useEffect, useEffectEvent, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { showToast } from '../../shared/utils/toast'
import { api } from '../../shared/api'
import { listAll } from '../../shared/api/resources'
import { useApiQuery } from '../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time } from '../../shared/utils/display'
import { TablePagination } from '../../shared/ui'
import ManagementDialog from '../../shared/components/ManagementDialog'
import ConsultationAssignmentDialog from '../consultations/components/ConsultationAssignmentDialog'
import './schedule.css'

import { allowed, base, pathFor, staleMessage } from './scheduleApi'

const routes = { survey: 'consultations', installation: 'installation-jobs', retrieval: 'rental-retrievals' }
const kinds = { survey: 'Khảo sát', installation: 'Lắp đặt', retrieval: 'Thu hồi' }
const labels = { AFFECTED: 'Lịch bị ảnh hưởng', AT_RISK: 'Trễ giờ xuất phát', OVERDUE: 'Quá giờ hẹn',
  WAITING_RESCHEDULE: 'Chờ hẹn lại', RESCHEDULED: 'Đã chốt lịch mới', PENDING_REVIEW: 'Chờ duyệt' }
const reasons = {
  AFFECTED: 'Chuyến trước chiếm ngày công tác này. Không thể xuất phát theo lịch hiện tại.',
  PREVIOUS_TRIP_OPEN: 'Chuyến trước chưa xác nhận về trụ sở.',
  AT_RISK: 'Đã qua giờ xuất phát dự kiến nhưng chưa tới giờ hẹn.',
  OVERDUE: 'Đã đến giờ hẹn. Cần thống nhất lịch mới với khách trước khi đi.',
  WAITING_RESCHEDULE: 'Đã yêu cầu liên hệ khách để hẹn lại.',
  CUSTOMER_DECLINED: 'Khách không đồng ý đổi lịch.', ADMIN_REASSIGN: 'Quản trị viên cần xem xét phân công.',
  AWAITING_ACCEPTANCE: 'Đang chờ nhân viên tiếp nhận.', CHECK_RETRIEVAL_WINDOW: 'Chưa đến giờ đi thu hồi.',
  CHECK_ASSIGNMENT_STOCK_AND_TRIP_WINDOW: 'Kiểm tra tiếp nhận, thiết bị và giờ đi.',
  CHECK_APPROVAL_PAYMENT_AND_ASSIGNMENT: 'Kiểm tra duyệt lịch, thanh toán và phân công.',
  CHECK_RESCHEDULE_ELIGIBILITY: 'Cần xác minh điều kiện hẹn lại và biên nhận.',
  REASSIGN_TO_RESCHEDULE: 'Có thể giao kỹ sư khác liên hệ khách để hẹn lại.',
  NEW_TIME_REQUIRED_FOR_REASSIGNMENT: 'Cần thống nhất giờ mới trước khi đổi người.',
  MISSION_BLOCKS_SCHEDULE_CHANGE: 'Có chuyến bay đang chờ hoặc đang thực hiện.',
}
const events = { ...labels, REQUESTED: 'Yêu cầu hẹn lại', AGREED: 'Khách đồng ý lịch mới', DECLINED: reasons.CUSTOMER_DECLINED,
  REASSIGNED: 'Phân công lại', ACCEPTED: 'Đã tiếp nhận', DECLINED_ASSIGNMENT: 'Từ chối tiếp nhận', EXPIRED: 'Quá hạn tiếp nhận' }
const actors = { ADMIN: 'Quản trị viên', AE: 'Kỹ sư', TECHNICIAN: 'Kỹ thuật viên' }
const button = 'app-ui-button'
const primary = button + ' app-ui-button--primary'

export function ScheduleBadge({ schedule: s }) {
  const code = s?.scheduleCondition
  if (!labels[code]) return null
  const delay = code === 'OVERDUE' ? s.overdueMinutes : code === 'AT_RISK' ? s.lateMinutes : null
  return <span className="mf-badge" data-condition={code}>
    <span aria-hidden="true">{code === 'RESCHEDULED' ? '✓' : '◷'}</span>
    {labels[code]}{delay != null && ' · ' + delay + ' phút'}
  </span>
}

export function Times({ plan }) {
  return <dl className="mf-times">{[['Chuẩn bị', plan.workStartAt], ['Xuất phát dự kiến', plan.expectedDepartureAt],
    ['Hẹn khách', plan.scheduledAt ?? plan.appointmentAt], ['Về dự kiến', plan.expectedReturnAt]].map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value ? time(value) : '—'}</dd></div>)}</dl>
}

function useScheduleRefresh(rows, reload) {
  const refresh = useEffectEvent(reload)
  const deadline = rows?.filter(Boolean).reduce((min, row) => {
    const delay = Date.parse(row.nextRefreshAt) - Date.parse(row.serverNow)
    return Number.isFinite(delay) ? Math.min(min, delay) : min
  }, Infinity)
  const stamp = rows?.find(Boolean)?.serverNow
  useEffect(() => {
    let pending
    function update() {
      if (document.visibilityState === 'hidden') return
      clearTimeout(pending)
      pending = setTimeout(refresh, 150)
    }
    const timer = Number.isFinite(deadline) ? setTimeout(update, Math.max(250, deadline)) : null
    window.addEventListener('focus', update)
    window.addEventListener('smartfarm:notification', update)
    document.addEventListener('visibilitychange', update)
    return () => {
      clearTimeout(timer)
      clearTimeout(pending)
      window.removeEventListener('focus', update)
      window.removeEventListener('smartfarm:notification', update)
      document.removeEventListener('visibilitychange', update)
    }
  }, [stamp, deadline])
}

function History({ schedule: s, before }) {
  const path = pathFor(s) + '/history'
  const [more, setMore] = useState(false)
  const query = useApiQuery(path + ':' + s.eventId + ':' + s.scheduleCondition + ':' + before,
    signal => api.request(path, { signal, query: { before } }))
  if (query.error) return <button type="button" className={button} onClick={query.reload}>Tải lại lịch sử</button>
  if (query.loading) return <p role="status">Đang tải lịch sử…</p>
  const rows = query.data ?? []
  return <>
    {!rows.length && !before && <p>Chưa ghi nhận thay đổi.</p>}
    <ol>{rows.map(item => <li key={item.id}><small>{time(item.at)}</small> · {events[item.action] ?? 'Cập nhật lịch'}
      {item.previousEmployeeId && <> · #{item.previousEmployeeId} → #{item.employeeId}</>}
      {item.previousAt !== item.appointmentAt && <> · {time(item.previousAt)} → {time(item.appointmentAt)}</>}
      {item.note && <p>{item.note}</p>}</li>)}</ol>
    {rows.length === 50 && (more ? <History schedule={s} before={rows.at(-1).id} /> :
      <button type="button" className={button} onClick={() => setMore(true)}>Xem thêm</button>)}
  </>
}

function TechnicianDialog({ schedule: s, close, saved, conflict }) {
  const [replacementMinutes, setReplacementMinutes] = useState('')
  const [person, setPerson] = useState('')
  const install = s.kind === 'installation'
  const from = replacementMinutes !== '' && s.expectedDepartureAt
    ? new Date(Date.parse(s.expectedDepartureAt) - Number(replacementMinutes) * 60000).toISOString() : s.workStartAt
  const ready = !install || Boolean(from && s.expectedReturnAt && (!s.requiresReplacementPlan || replacementMinutes !== ''))
  const people = useApiQuery(`mf01:technicians:${s.id}:${s.scheduleRevision}:${from}:${s.expectedReturnAt}`, signal =>
    install ? api.request('/api/operations/available-technicians', { signal, query: {
      from, to: s.expectedReturnAt, fieldAppointment: s.scheduledAt, installationTrip: true,
      excludeType: 'INSTALLATION', excludeId: s.id } }).then(data => data.technicians)
      : listAll('/api/installation-jobs/technicians', {}, signal), ready)
  const candidates = people.data?.filter(p => p.id !== s.employeeId) ?? []
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function submit(event) {
    event.preventDefault()
    if (busy || (install && (!ready || people.loading || people.error || !candidates.some(p => String(p.id) === person)))) return
    const data = new FormData(event.currentTarget)
    const note = data.get('note').trim()
    if (!note) return setError('Nhập lý do phân công lại.')
    const minutes = data.get('minutes')
    const install = s.kind === 'installation'
    setBusy(true)
    try {
      let trip
      if (install && s.tripId == null) {
        const job = await api.request('/api/installation-jobs/' + s.id)
        if (job.revision !== s.scheduleRevision || job.schedule?.eventId !== s.eventId) return conflict({ status: 409 })
        if (['PENDING_ACCEPTANCE', 'ACCEPTANCE_EXPIRED', 'DECLINED'].includes(job.status)) {
          const { officeCode, preparationMinutes, installationMinutes } = job.trip
          trip = { officeCode, preparationMinutes, installationMinutes, appointmentAt: s.scheduledAt }
        }
      }
      await api.request(install ? '/api/installation-jobs/' + s.id + '/assignment' : pathFor(s) + '/reassign', {
        method: 'POST', retry: false, body: { technicianId: Number(data.get('person')), note, expectedRevision: s.scheduleRevision,
          ...(install && { scheduledAt: s.scheduledAt, trip }),
          ...(minutes && { replacementPreparationMinutes: Number(minutes) }) },
      })
      saved()
    } catch (err) {
      if ([403, 404, 409].includes(err.status)) conflict(err)
      else setError(err.message)
    } finally { setBusy(false) }
  }
  return <ManagementDialog title="Phân công lại kỹ thuật viên" onClose={() => !busy && close()} closeDisabled={busy}>
    <form className="mf-form" onSubmit={submit}>
      <Times plan={s} />
      {s.scheduleCondition === 'AFFECTED' && <label>Chuẩn bị của người mới (phút)
        <input name="minutes" type="number" min="0" required={s.requiresReplacementPlan} placeholder="Theo định mức gốc"
          value={replacementMinutes} onChange={e => { setReplacementMinutes(e.target.value); setPerson('') }} /></label>}
      <label>Người thay thế<select name="person" required value={person} disabled={!ready || people.loading} onChange={e => setPerson(e.target.value)}>
        <option value="">Chọn kỹ thuật viên</option>
        {candidates.map(p => <option key={p.id} value={p.id}>{p.fullName}</option>)}
      </select></label>
      {people.error && <button type="button" className={button} onClick={people.reload}>Tải lại danh sách</button>}
      {ready && !people.loading && !people.error && !candidates.length && <p role="status">Không có kỹ thuật viên khả dụng theo lịch này.</p>}
      <label>Lý do và căn cứ phân công lại<textarea name="note" required maxLength={1000} /></label>
      <small>Hệ thống kiểm tra lịch và thời gian của người mới khi xác nhận. Giữ nguyên giờ hẹn.</small>
      {error && <p role="alert">{error}</p>}
      <div className="mf-controls"><button className={button} type="button" disabled={busy} onClick={close}>Hủy</button>
        <button className={primary} disabled={busy || !ready || people.loading || !!people.error || !candidates.some(p => String(p.id) === person)}>Xác nhận phân công</button></div>
    </form>
  </ManagementDialog>
}

function SurveyDialog({ schedule: s, close, saved, conflict }) {
  const detail = useApiQuery('mf-assignment:' + s.id, signal => api.request('/api/consultations/' + s.id, { signal }))
  const row = detail.data
  if (!row) return <ManagementDialog title="Phân công lại kỹ sư" onClose={close}>
    <p role="status">{detail.error?.message ?? 'Đang tải hồ sơ…'}</p></ManagementDialog>
  return <ConsultationAssignmentDialog id={s.id} engineerId={row.engineerId} schedule={s}
    pendingAssignmentId={row.status === 'PENDING_ACCEPTANCE' ? row.assignment?.id : null}
    canAssign={row.schedule?.canReassign && row.schedule.eventId === s.eventId && row.schedule.scheduleRevision === s.scheduleRevision}
    onClose={close} onSaved={saved} refreshDetail={() => conflict({ status: 409 })} />
}

export function Reassign({ schedule: s, reload }) {
  const [snapshot, setSnapshot] = useState(null)
  if (!s?.canReassign || !allowed(s, 'REASSIGN')) return null
  const Dialog = s.kind === 'survey' ? SurveyDialog : TechnicianDialog
  function saved() { setSnapshot(null); reload() }
  return <>
    <button type="button" className={button} onClick={() => setSnapshot(s)}>Phân công lại</button>
    {snapshot && <Dialog schedule={snapshot} close={() => setSnapshot(null)} saved={saved}
      conflict={err => { showToast('error', err.status === 409 ? staleMessage + ' ' + (err.message ?? '') : 'Không còn quyền xử lý hồ sơ.'); saved() }} />}
  </>
}

function RequestContact({ schedule, reload }) {
  const [snapshot, setSnapshot] = useState(null)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  if (!allowed(schedule, 'REQUEST_RESCHEDULE')) return null
  async function submit(event) {
    event.preventDefault()
    if (busy) return
    const note = new FormData(event.currentTarget).get('note').trim()
    if (!note) return setError('Nhập lý do yêu cầu liên hệ.')
    setBusy(true)
    try {
      await api.request(pathFor(snapshot) + '/request', { method: 'POST', retry: false, toast: false,
        body: { expectedRevision: snapshot.scheduleRevision, expectedEventId: snapshot.eventId, note } })
      setSnapshot(null)
      reload()
      showToast('success', 'Đã yêu cầu nhân viên liên hệ khách hàng.')
    } catch (err) {
      if ([403, 404, 409].includes(err.status)) {
        setSnapshot(null)
        reload()
        showToast('error', err.status === 409 ? staleMessage : 'Không còn quyền xử lý hồ sơ.')
      } else setError(err.message)
    } finally { setBusy(false) }
  }
  return <>
    <button type="button" className={button} onClick={() => { setSnapshot(schedule); setError('') }}>Yêu cầu liên hệ khách</button>
    {snapshot && <ManagementDialog title="Yêu cầu liên hệ khách để hẹn lại" closeDisabled={busy} onClose={() => !busy && setSnapshot(null)}>
      <form className="mf-form" onSubmit={submit}>
        <label>Lý do liên hệ<textarea name="note" required maxLength={1000} disabled={busy} /></label>
        {error && <p role="alert">{error}</p>}
        <button className={primary} disabled={busy}>Gửi yêu cầu</button>
      </form>
    </ManagementDialog>}
  </>
}

export function SchedulePanel({ schedule: s, reload, employee, children }) {
  const [history, setHistory] = useState(false)
  useScheduleRefresh([s], reload)
  if (!s) return null
  const messages = [...new Set([...s.scheduleWarnings, ...s.blockedReasons].map(code => reasons[code]).filter(Boolean))]
  return <section className="mf-schedule" aria-label="Điều phối lịch hẹn">
    <div className="mf-schedule-head">
      <div className="mf-controls"><strong>Lịch {kinds[s.kind].toLowerCase()}</strong><ScheduleBadge schedule={s} /></div>
      <div className="mf-actions"><RequestContact schedule={s} reload={reload} />{s.kind !== 'survey' && <Reassign schedule={s} reload={reload} />}{children}</div>
    </div>
    <Times plan={s} />
    {messages.length > 0 && <p>{messages.join(' ')}</p>}
    <small>Phụ trách · {employee || (s.employeeId ? '#' + s.employeeId : 'Chưa phân công')}
      {s.nextActor && ' · Tiếp theo: ' + actors[s.nextActor]}</small>
    <details onToggle={event => setHistory(event.currentTarget.open)}>
      <summary>Lịch sử hẹn và phân công</summary>
      {history && <History schedule={s} />}
    </details>
  </section>
}

export function ScheduleQueue({ kind, rows, reload, children, tabs }) {
  const [params, setParams] = useSearchParams()
  const options = Object.entries(labels).filter(([code]) => kind !== 'installation' || code !== 'PENDING_REVIEW')
  const condition = !tabs && options.some(([code]) => code === params.get('condition')) ? params.get('condition') : ''
  const action = params.get('needsAction') === 'true'
  const active = Boolean(action || condition)
  const page = Math.max(1, parseInt(params.get('schedulePage'), 10) || 1)
  const filter = { kind, condition, needsAction: action || undefined, page, pageSize: active ? 10 : 1 }
  const result = useApiQuery('mf-queue:' + JSON.stringify(filter), signal =>
    api.request(base, { signal, query: filter }), true, 0, { keepDataOnReload: true })
  const data = [403, 404].includes(result.error?.status) ? null : result.data
  function update(values) {
    const next = new URLSearchParams(params)
    next.delete('schedulePage')
    for (const [key, value] of Object.entries(values)) {
      if (value) next.set(key, value)
      else next.delete(key)
    }
    setParams(next, { replace: true })
  }
  function refresh() { result.reload(); reload() }
  useScheduleRefresh(active ? data?.items : rows?.map(row => row.schedule), refresh)
  return <>
    {tabs?.(action, data?.needsActionCount, () => update({ needsAction: true }))}
    {!tabs && <div className="mf-filters" role="group" aria-label="Lọc lịch công tác">
      <button type="button" className={button} aria-pressed={action}
        onClick={() => update({ needsAction: !action })}>Cần xử lý lịch ({data?.needsActionCount ?? '—'})</button>
      <select aria-label="Tình trạng lịch" value={condition} onChange={e => update({ condition: e.target.value })}>
        <option value="">Tất cả tình trạng lịch</option>
        {options.map(([code, label]) => <option key={code} value={code}>{label} ({data?.counts?.[code] ?? '—'})</option>)}
      </select>
      {active && <button type="button" className={button} onClick={() => update({ needsAction: false, condition: '' })}>Bỏ lọc lịch</button>}
      {result.error && <button type="button" className={button} onClick={result.reload}>Tải lại lịch</button>}
    </div>}
    {tabs && result.error && <button type="button" className={button} onClick={result.reload}>Tải lại lịch</button>}
    {!active ? children : <section className="mf-queue" aria-label="Kết quả lọc lịch">
      <div className="mf-queue-heading" aria-hidden="true"><span>Hồ sơ</span><span>Giờ hẹn</span><span>{tabs ? 'Trạng thái' : 'Tình trạng lịch'}</span><span>Thao tác</span></div>
      {result.loading && <p role="status">Đang tải lịch…</p>}
      {result.error && <p role="alert">{result.error.message}</p>}
      {data?.total === 0 && <p>Không có lịch phù hợp.</p>}
      {data?.items?.map(s => <article key={s.id}>
        <strong>{kinds[kind]} #{s.id}</strong><span>{time(s.scheduledAt)}</span><ScheduleBadge schedule={s} />
        <div className="mf-actions">
          <DetailAction to={'/app/' + routes[kind] + '/' + s.id} state={{ consultationListSearch: '?' + params }} />
          {kind !== 'survey' && <Reassign schedule={s} reload={refresh} />}
        </div>
      </article>)}
      {data?.total > 0 && <TablePagination page={page} totalItems={data.total} totalPages={Math.ceil(data.total / data.pageSize)}
        pageSize={data.pageSize} label="Phân trang lịch" onPageChange={schedulePage => update({ schedulePage })} />}
    </section>}
  </>
}
