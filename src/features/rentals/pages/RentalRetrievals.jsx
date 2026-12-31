import DetailAction from '../../../shared/ui/DetailAction'
import Reschedule from '../../mf01/Reschedule'
import { ScheduleBadge, ScheduleQueue, Reassign, SchedulePanel } from '../../mf01/Schedule'
import PaymentStatus from '../../payments/components/PaymentStatus'
import { useEffect, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { Button, Image, Space, Tabs, Tag } from 'antd'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { PageHeader, SectionCard } from '../../../shared/ui'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { useAuth } from '../../../app/providers/AuthContext'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime as time, parseVietnamDateTime, vietnamDateTimeInput } from '../../../shared/utils/display'
import RentalRetrievalFlights from '../components/RentalRetrievalFlights'
import '../styles/rental-retrievals.css'

export const retrievalApi = '/api/rental-retrievals'
const route = '/app/rental-retrievals'
const statusLabels = {
  Scheduled: 'Đã phân công', OnSite: 'Đang thu hồi', Reported: 'Chờ duyệt báo cáo',
  RevisionRequested: 'Cần chỉnh báo cáo', Approved: 'Đã duyệt báo cáo', Completed: 'Đã hoàn tất',
  Incomplete: 'Còn số sê-ri cần xử lý', Cancelled: 'Đã hủy',
}
const outcomes = { Pending: 'Chưa ghi nhận', Removed: 'Đã tháo', Damaged: 'Đã tháo, thiết bị hỏng',
  Missing: 'Không tìm thấy', Unable: 'Chưa thu được' }
const renewal = { PendingPayment: 'Chờ thanh toán gia hạn', PaymentReconciliation: 'Chờ đối soát PayOS',
  PaymentException: 'Cần xử lý giao dịch gia hạn', Completed: 'Đã gia hạn', Cancelled: 'Đã đóng yêu cầu gia hạn',
  Rejected: 'Đã từ chối gia hạn', PendingAdminApproval: 'Chờ quản trị viên duyệt gia hạn', PendingOwnerConfirmation: 'Chờ chủ thuê xác nhận gia hạn' }
const actionLabels = {
  reschedule: 'Đổi lịch hoặc KTV', cancel: 'Hủy lịch', depart: 'Xuất phát', arrive: 'Đã đến nông trại',
  start: 'Bắt đầu thu hồi', abort: 'Dừng chuyến và quay về HQ', submit: 'Gửi báo cáo',
  approve: 'Duyệt báo cáo', revise: 'Yêu cầu chỉnh báo cáo', 'start-return': 'Rời nông trại về HQ',
  'finish-return': 'Xác nhận đã về HQ', complete: 'Kết thúc chuyến', record: 'Ghi nhận số sê-ri',
  'approve-redeployment': 'Xác nhận sẵn sàng tái cấp phát',
  receive: 'Xác nhận HQ tiếp nhận', inspect: 'Kiểm kê tình trạng',
  'flight-revisit': 'Xếp lịch bay kiểm tra lại',
}
const historyLabels = { scheduled: 'Đã phân công', rescheduled: 'Đã đổi lịch hoặc KTV',
  'approve-redeployment': 'Kho xác nhận tái cấp phát bộ thu',
  'serial-outcome': 'KTV ghi nhận số sê-ri', 'hq-receipt': 'HQ tiếp nhận số sê-ri', 'stock-inspection': 'Kho kiểm kê số sê-ri',
  'cancelled-by-renewal': 'Hủy lịch do khu vực đã gia hạn', 'technical-revisit': 'Đã phân công bay kiểm tra lại' }

function DeviceList({ devices, zones }) {
  if (!devices.length) return <p className="retrieval-muted">Không có thiết bị.</p>
  return <ul className="retrieval-list">{devices.map(device => <li key={device.setupId}>
    <strong>{device.name}</strong><span>{device.serial} · {device.sku || '—'}</span>
    <span>{device.zoneId ? zones.find(zone => zone.zoneId === device.zoneId)?.name : 'Dùng chung cấp nông trại'}</span>
  </li>)}</ul>
}

function Overview({ admin, rental }) {
  const query = useApiQuery(retrievalApi, signal => api.request(retrievalApi, { signal }))
  const data = query.data
  return <>
    <PageHeader title={admin && rental ? 'Phạm vi thu hồi HĐ-' + rental : 'Thu hồi thiết bị'}
      breadcrumbs={admin && rental ? [{ to: route, label: 'Thu hồi thiết bị' }] : undefined} description={admin ? 'Kiểm tra kỳ thuê, phân công KTV và theo dõi từng số sê-ri về kho.' :
      'Xem lịch công tác và ghi nhận tình trạng thiết bị tại nông trại.'} />
    <ApiState vietnamese {...query} />
    {admin && rental && <Scope rental={rental} />}
    {admin && data && <SectionCard title="Hợp đồng cần theo dõi thu hồi">
      {data.candidates.length ? <ul className="retrieval-list">{data.candidates.map(row => <li key={row.rentalId}>
        <Link to={route + '?rental=' + row.rentalId}><strong>{row.farm}</strong> · HĐ-{row.rentalId}</Link>
        <span>{row.owner}</span><span>{row.cancelled ? 'Đã hủy hợp đồng' : 'Hết hạn từ ' + time(row.endsAt)}</span>
      </li>)}</ul> : <p className="retrieval-muted">Chưa có hợp đồng cần theo dõi.</p>}
    </SectionCard>}
    {data && <SectionCard title="Chuyến công tác">
      <ScheduleQueue kind="retrieval" rows={data.trips} reload={query.reload}>
      {data.trips.length ? <ul className="retrieval-list">{data.trips.map(trip => <li key={trip.id}>
        <Link to={route + '/' + trip.id}><strong>{trip.farm}</strong> · Chuyến #{trip.id}</Link>
        <span>{time(trip.appointmentAt)} · {trip.technician}</span>
        <ScheduleBadge schedule={trip.schedule} />
        <div className="mf-actions"><DetailAction to={route + '/' + trip.id} /><Reassign schedule={trip.schedule} reload={query.reload} /></div>
        <span><Tag>{statusLabels[trip.status]}</Tag>{trip.returnedAt && ' Đã về HQ'}</span>
      </li>)}</ul> : <p className="retrieval-muted">Chưa có chuyến thu hồi.</p>}
      </ScheduleQueue>
    </SectionCard>}
  </>
}

function Scope({ rental, work, embedded = false }) {
  const query = useApiQuery('retrieval-scope:' + rental, signal => api.request(retrievalApi + '/rentals/' + rental, { signal }))
  const row = query.data
  const devices = row && (work ? work.items.map(x => x.device) : row.eligible)
  return <SectionCard title={embedded ? 'Đổi lịch công tác' : 'Phạm vi thu hồi HĐ-' + rental}>
    <ApiState vietnamese {...query} />
    {row && <>
      <p><Link to={'/app/rental-contracts/electronic/' + rental}>{row.farm} · HĐ-{rental}</Link> · {row.owner}</p>
      {row.cancelled && <Tag>Hợp đồng đã hủy</Tag>}
      <ul className="retrieval-list">{row.zones.map(zone => <li key={zone.zoneId}>
        <strong>{zone.name}</strong><span>{zone.endsAt ? time(zone.endsAt) : 'Theo hồ sơ hủy'}</span>
        <span>{zone.eligible ? 'Đủ điều kiện xét thu hồi' : 'Chưa đủ điều kiện thu hồi'}
          {zone.renewalStatus === 'PendingPayment' ? <PaymentStatus status="PENDING" label={renewal[zone.renewalStatus]} /> : renewal[zone.renewalStatus] && ' · ' + renewal[zone.renewalStatus]}</span>
      </li>)}</ul>
      <details open><summary>Số sê-ri có thể đưa vào chuyến ({devices.length})</summary>
        <DeviceList devices={devices} zones={row.zones} /></details>
      <details><summary>Thiết bị được giữ tại nông trại ({row.protected.length})</summary>
        <DeviceList devices={row.protected} zones={row.zones} /></details>
      <details><summary>Số sê-ri đã có chuyến ({row.inProgress.length})</summary>
        <DeviceList devices={row.inProgress} zones={row.zones} /></details>
      <details><summary>Số sê-ri đã tháo ({row.recovered?.length ?? 0})</summary>
        <DeviceList devices={row.recovered ?? []} zones={row.zones} /></details>
      {!!devices.length && <ScheduleForm key={rental + ':' + (work?.revision || 0)} row={row} devices={devices} work={work} />}
    </>}
  </SectionCard>
}

function ScheduleForm({ row, devices, work, technical = false }) {
  const navigate = useNavigate()
  const base = retrievalApi + '/rentals/' + row.rentalId
  const zones = row.zones.filter(zone => devices.some(device => device.zoneId === zone.zoneId))
  const offices = useApiQuery('retrieval-offices', signal => api.request('/api/site-visit-offices', { signal }))
  const [values, setValues] = useState(() => ({
    officeCode: work?.plan.officeCode || '', appointmentAt: work ? vietnamDateTimeInput(work.plan.appointmentAt) : '',
    preparation: work?.plan.preparationMinutes ?? '', duration: work?.plan.installationMinutes ?? '',
  }))
  const [preview, setPreview] = useState(null)
  const [technician, setTechnician] = useState(work?.technicianId ?? '')
  const [working, setWorking] = useState(false)
  const [error, setError] = useState('')
  const [selection, setSelection] = useState(() => work ? zones.map(x => x.zoneId) : [])
  const [shared, setShared] = useState(Boolean(work && devices.some(x => x.zoneId == null)))
  const date = parseVietnamDateTime(values.appointmentAt)
  const valid = values.officeCode && Number.isFinite(+date) && values.preparation !== '' && Number(values.duration) > 0
  const trip = valid && { officeCode: values.officeCode, appointmentAt: date.toISOString(),
    preparationMinutes: Number(values.preparation), installationMinutes: Number(values.duration) }
  const plan = preview?.plan
  const change = event => {
    setValues({ ...values, [event.target.name]: event.target.value })
    setPreview(null)
  }
  async function fetchPlan() {
    setWorking(true); setError('')
    try {
      setPreview(await api.request(base + '/plan', { method: 'POST', retry: false, query: work ? { work: work.id } : {}, body: trip }))
    } catch (err) { setError(err.message) } finally { setWorking(false) }
  }
  async function save(event) {
    event.preventDefault()
    if (!plan || !preview.technicians.some(x => x.id === Number(technician) && !x.busyReason)) return
    setWorking(true); setError('')
    try {
      const body = { technicianId: Number(technician), trip, revision: work?.revision ?? 0 }
      if (technical) {
        await api.request(retrievalApi + '/' + work.id + '/flight-revisit', { method: 'POST', body, retry: false })
        work.reload()
        return
      }
      const id = await api.request(work ? base + '/' + work.id + '/schedule' : base, { method: work ? 'PUT' : 'POST',
        retry: false, body: { ...body, zoneIds: selection, includeShared: shared } })
      navigate(route + '/' + id, { replace: Boolean(work) })
      if (work) work.reload()
    } catch (err) { setError(err.message) } finally { setWorking(false) }
  }
  return <form className="management-form retrieval-form" onSubmit={save}>
    {!technical && <fieldset><legend>Phạm vi công tác</legend>
      {zones.map(zone => <label className="rental-consent" key={zone.zoneId}><input type="checkbox" disabled={!!work}
        checked={selection.includes(zone.zoneId)} onChange={event => setSelection(event.target.checked ?
          [...selection, zone.zoneId] : selection.filter(id => id !== zone.zoneId))} />{zone.name}</label>)}
      {devices.some(device => device.zoneId == null) && <label className="rental-consent"><input type="checkbox" disabled={!!work}
        checked={shared} onChange={event => setShared(event.target.checked)} />Thiết bị dùng chung cấp nông trại</label>}
    </fieldset>}
    <ApiState vietnamese {...offices} />
    <div className="retrieval-grid">
      <label>Trụ sở<select name="officeCode" value={values.officeCode} onChange={change} required>
        <option value="">Chọn trụ sở</option>{(offices.data ?? []).map(office => <option key={office.code} value={office.code}>{office.label}</option>)}
      </select></label>
      <label>Giờ hẹn tại nông trại (UTC+7)<input name="appointmentAt" type="datetime-local" value={values.appointmentAt} onChange={change} required /></label>
      <label>Thời gian chuẩn bị (phút)<input name="preparation" type="number" step="1" min="0" value={values.preparation} onChange={change} required /></label>
      <label>Thời gian làm việc (phút)<input name="duration" type="number" step="1" min="1" value={values.duration} onChange={change} required /></label>
    </div>
    <Button htmlType="button" disabled={!valid || working} onClick={fetchPlan}>Tính lộ trình và kiểm tra lịch KTV</Button>
    {plan && <>
      <TripTimes plan={plan} />
      <label>Kỹ thuật viên<select value={technician} onChange={event => setTechnician(event.target.value)} required>
        <option value="">Chọn kỹ thuật viên</option>{preview.technicians.map(person => <option key={person.id} value={person.id}
          disabled={Boolean(person.busyReason)}>{person.name}{person.busyReason ? ' · ' + person.busyReason : ''}</option>)}
      </select></label>
      <Button type="primary" htmlType="submit" loading={working} disabled={!(technician && (technical || selection.length || shared))}>
        {technical ? 'Phân công bay kiểm tra lại' : work ? 'Lưu lịch mới' : 'Phân công thu hồi'}
      </Button>
    </>}
    {error && <p role="alert">{error}</p>}
  </form>
}

function TripTimes({ plan, row }) {
  const timings = [
    ['Chuẩn bị và xuất phát', plan.earliestDepartureAt, row?.departedAt],
    ['Đến nông trại', plan.appointmentAt, row?.arrivedAt],
    ['Thu hồi tại nông trại', plan.expectedCompletionAt, row?.fieldFinishedAt],
    ['Về HQ', plan.expectedReturnAt, row?.returnedAt],
  ]
  return <ol className="retrieval-timeline">{timings.map(([label, scheduled, actual]) => <li key={label}>
    <strong>{label}</strong><span>Dự kiến {time(scheduled)}</span>{actual && <span>Thực tế {time(actual)}</span>}
  </li>)}</ol>
}

function ProductImage({ id, item }) {
  const [src, setSrc] = useState(null)
  useEffect(() => {
    const controller = new AbortController()
    let url
    api.request(retrievalApi + '/' + id + '/items/' + item.id + '/image', { responseType: 'blob', signal: controller.signal })
      .then(blob => {
        if (!controller.signal.aborted) { url = URL.createObjectURL(blob); setSrc(url) }
      }).catch(() => {})
    return () => { controller.abort(); if (url) URL.revokeObjectURL(url) }
  }, [id, item.id])
  return src && <Image width={76} height={76} className="retrieval-photo" src={src} alt={item.device.name} />
}

function DeviceCard({ row, item, open, admin }) {
  const device = item.device
  return <article className="retrieval-device">
    {device.hasImage && <ProductImage id={row.id} item={item} />}
    <div>
      <h3>{device.name}</h3>
      <p><strong>{device.serial}</strong> · {device.sku || '—'}</p>
      <p>{row.zones.find(zone => zone.zoneId === device.zoneId)?.name || 'Dùng chung cấp nông trại'}
        {device.latitude != null && device.longitude != null && ' · ' + device.latitude + ', ' + device.longitude}</p>
      {device.locationNote && <p>{device.locationNote}</p>}
      <Tag>{outcomes[item.outcome]}</Tag>
      {item.receivedAt && <Tag title={time(item.receivedAt)}>HQ đã nhận</Tag>}
      {item.inspection && <Tag title={time(item.inspectedAt)}>{item.inspection === 'Available' ? 'Đã nhập kho' : 'Chờ sửa chữa'}</Tag>}
      {item.redeploymentApprovedAt && <Tag color="green" title={time(item.redeploymentApprovedAt)}>Đã duyệt tái cấp phát</Tag>}
      {admin && item.canApproveRedeployment && <Button onClick={() => open('approve-redeployment', item)}>{actionLabels['approve-redeployment']}</Button>}
      {item.note && <p>{item.note}</p>}
      <EvidenceImages images={item.images} vietnamese />
      <div className="rental-document-actions">
        {row.actions.includes('record') && <Button onClick={() => open('record', item)}>{actionLabels.record}</Button>}
        {row.actions.includes('receive') && item.removedAt && !item.receivedAt && <Button onClick={() => open('receive', item)}>{actionLabels.receive}</Button>}
        {row.actions.includes('inspect') && item.receivedAt && !item.inspectedAt && <Button onClick={() => open('inspect', item)}>{actionLabels.inspect}</Button>}
      </div>
    </div>
  </article>
}

function WorkDialog({ row, action, item, close, reload }) {
  const [openedRevision] = useState(row.revision)
  const approving = action === 'approve-redeployment'
  const [note, setNote] = useState(action === 'record' ? item.note ?? '' : '')
  const [images, setImages] = useState(action === 'record' ? item.images : [])
  const [outcome, setOutcome] = useState(item?.outcome === 'Pending' ? '' : item?.outcome ?? '')
  const [condition, setCondition] = useState('')
  const [busy, setBusy] = useState(false)
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const noteRequired = ['cancel', 'abort', 'revise'].includes(action) || action === 'record' && outcome !== 'Removed' ||
    action === 'inspect' && condition === 'WaitingRepair' || action === 'complete' && row.items.some(x => !x.removedAt)
  async function send(event) {
    event.preventDefault()
    setBusy(true); setError('')
    const path = retrievalApi + '/' + row.id
    const itemPath = path + '/items/' + item?.id
    try {
      const base = { revision: approving ? openedRevision : row.revision, note: note.trim() || null }
      if (action === 'record') await api.request(itemPath + '/outcome', { method: 'PUT', body: { ...base, outcome, images }, retry: false })
      else if (action === 'inspect') await api.request(itemPath + '/inspect', { method: 'POST', body: { ...base, condition }, retry: false })
      else if (action === 'approve-redeployment' || action === 'receive') await api.request(itemPath + '/' + action, { method: 'POST', body: base, retry: false })
      else await api.request(path + '/actions/' + action, { method: 'POST', body: { ...base, images }, retry: false })
      close(); reload()
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title={actionLabels[action]} closeLabel="Đóng" closeDisabled={busy} onClose={close}>
    <form className="management-form" onSubmit={send}>
      {item && <p>{item.device.name} · <strong>{item.device.serial}</strong></p>}
      {action === 'approve-redeployment' && <p>Kiểm tra đúng số sê-ri và đối soát dữ liệu cũ trước khi xác nhận.
        Kho có thể cấp lại riêng từng bộ thu. ESP8266 có thể ghép với Pi khác sau khi xác minh thiết bị. Giữ nguyên khóa Pi.
        Dữ liệu cũ vẫn thuộc nông trại trước.</p>}
      {action === 'record' && <label>Tình trạng tại nông trại<select value={outcome} onChange={e => setOutcome(e.target.value)} required disabled={!!item.removedAt}>
        <option value="">Chọn kết quả</option>{Object.entries(outcomes).filter(([key]) => key !== 'Pending')
          .map(([key, label]) => <option key={key} value={key}>{label}</option>)}</select></label>}
      {action === 'inspect' && <label>Kết quả kiểm kê<select value={condition} onChange={e => setCondition(e.target.value)} required>
        <option value="">Chọn tình trạng</option><option value="Available" disabled={item.outcome === 'Damaged'}>Tốt, nhập kho khả dụng</option>
        <option value="WaitingRepair">Chờ kiểm tra hoặc sửa chữa</option></select></label>}
      <label>{action === 'complete' && noteRequired ? 'Phương án xử lý số sê-ri còn lại' : 'Ghi chú'}<textarea value={note}
        onChange={event => setNote(event.target.value)} maxLength={2000} required={noteRequired} /></label>
      {['arrive', 'record', 'submit'].includes(action) && <EvidenceImages images={images} onChange={setImages} onBusyChange={setReading} vietnamese />}
      {error && <p role="alert">{error}</p>}
      {approving ? <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy} aria-busy={busy}>
        {busy ? 'Đang xác nhận…' : 'Xác nhận'}
      </button> : <Button type="primary" htmlType="submit" loading={busy} disabled={reading || action === 'arrive' && !images.length}>Xác nhận</Button>}
    </form>
  </ManagementDialog>
}

function Work({ id, admin }) {
  const query = useApiQuery('retrieval-work:' + id, signal => api.request(retrievalApi + '/' + id, { signal }), true, 5000, { keepDataOnReload: true })
  const [dialog, setDialog] = useState(null)
  const [reschedule, setReschedule] = useState(false)
  const [revisit, setRevisit] = useState(false)
  const [tab, setTab] = useState('devices')
  const row = [403, 404].includes(query.error?.status) ? null : query.data
  const open = (action, item) => setDialog({ action, item })
  return <>
    <PageHeader title={row ? row.farm + ' · Chuyến #' + row.id : 'Chuyến thu hồi #' + id}
      breadcrumbs={[{ to: route, label: 'Thu hồi thiết bị' }]} />
    <ApiState vietnamese {...query} />
    {row && <>
      <SectionCard title="Lịch và tiến độ">
        <p><Tag>{statusLabels[row.status]}</Tag>{row.owner} · {row.technician} · {row.plan.officeName}
          {admin && <> · <Link to={'/app/rental-contracts/electronic/' + row.rentalId}>HĐ-{row.rentalId}</Link></>}</p>
        {row.schedule ? <SchedulePanel schedule={row.schedule} reload={query.reload} employee={row.technician}>
          {!admin && <Reschedule schedule={row.schedule} reload={query.reload} />}
        </SchedulePanel> : <TripTimes plan={row.plan} row={row} />}
        {row.blockedReason && <p role="status">{row.blockedReason}</p>}
        {row.followUp && <p>Tiếp tục xử lý · {row.followUp}</p>}
        <Space wrap>{row.actions.filter(action => !['record', 'receive', 'inspect', 'flight-plan'].includes(action) &&
          !(row.schedule && action === 'reschedule') && (action !== 'depart' || !row.schedule ||
            row.schedule.canDepart && row.schedule.allowedActions.includes('DEPART'))).map(action =>
          <Button key={action} onClick={() => {
            if (action === 'reschedule') setReschedule(!reschedule)
            else if (action === 'flight-revisit') setRevisit(!revisit)
            else open(action)
          }}>{actionLabels[action]}</Button>)}</Space>
      </SectionCard>
      {reschedule && row.actions.includes('reschedule') && <Scope rental={row.rentalId} embedded work={{ ...row,
        reload: () => { setReschedule(false); query.reload() } }} />}
      {revisit && row.actions.includes('flight-revisit') && <SectionCard title="Công tác bay kiểm tra lại">
        <ScheduleForm row={row} devices={[]} technical work={{ ...row, reload: () => { setRevisit(false); query.reload() } }} />
      </SectionCard>}
      <SectionCard>
        <Tabs activeKey={tab} onChange={setTab} items={[
          { key: 'devices', label: 'Serial (' + row.items.length + ')', children: <>
            <p>Đã tháo {row.items.filter(x => x.removedAt).length}/{row.items.length} · HQ đã nhận {row.items.filter(x => x.receivedAt).length}
              {' · '}Đã kiểm kê {row.items.filter(x => x.inspectedAt).length}</p>
            <div className="retrieval-grid">{row.items.map(item => <DeviceCard admin={admin} key={item.id} row={row} item={item} open={open} />)}</div>
            <details><summary>Thiết bị dùng chung tiếp tục phục vụ ({row.retained.length})</summary>
              <DeviceList devices={row.retained} zones={row.zones} /></details>
          </> },
          { key: 'flights', label: 'Bay kiểm tra', children: <RentalRetrievalFlights row={row} admin={admin} reload={query.reload} /> },
          { key: 'history', label: 'Lịch sử', children: <>
            {row.previousVisits?.map(visit => <details key={visit.number}>
              <summary>Lượt công tác {visit.number} · {visit.technician}</summary><TripTimes plan={visit.plan}
                row={{ ...visit, fieldFinishedAt: visit.finishedAt }} />
            </details>)}
            <ul className="retrieval-list">{[...row.history].reverse().map(event =>
            <li key={event.revision}><strong>{historyLabels[event.action] || actionLabels[event.action] || 'Cập nhật chuyến thu hồi'}</strong>
              <span>{time(event.at)} · Người dùng #{event.actorId}</span>
              <div>{event.data?.note && <p>{event.data.note}</p>}
                {event.data?.images?.length > 0 && <EvidenceImages images={event.data.images} vietnamese />}</div></li>)}</ul></> },
        ]} />
      </SectionCard>
      {dialog && <WorkDialog {...dialog} row={row} close={() => setDialog(null)} reload={query.reload} />}
    </>}
  </>
}

export default function RentalRetrievals() {
  const { id } = useParams()
  const [search] = useSearchParams()
  const { canAny } = useAuth()
  const admin = canAny([P.RENTALS_MANAGE])
  const rental = Number(search.get('rental'))
  return <div className="retrieval-page">{id ? <Work key={id} id={id} admin={admin} /> :
    <Overview admin={admin} rental={rental > 0 ? rental : null} />}</div>
}
