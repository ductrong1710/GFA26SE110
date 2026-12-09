import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { API_BASE_URL } from '../../../app/config/api'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { operationHistoryLabels } from '../../../shared/constants/operationLabels'
import { getStatusLabel } from '../../../shared/ui/uiState'
import { displayTime, formatVnd } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import UavServiceCreateForm from '../components/UavServiceCreateForm'
import { UavActionForm, UavAcceptanceForm, UavFlightForm, UavPaymentForm, UavQuoteForm, UavScheduleForm, UavUploadForm } from '../components/UavServiceForms'
import { DataTable, PageHeader, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'

const typeLabels = { SENSOR: 'Thu thập cảm biến', VIDEO: 'Quay video', BOTH: 'Cảm biến và video' }

export function UavVideo({ requestId, video }) {
  const [playback, setPlayback] = useState(null)
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  async function play() {
    if (pending) return
    setPending(true); setError('')
    try {
      const result = await api.request(`/api/uav-services/${requestId}/videos/${video.id}/playback-token`, { method: 'POST', toast: false })
      const url = new URL(result.url, API_BASE_URL)
      if (!['https:', 'http:'].includes(url.protocol) || url.origin !== new URL(API_BASE_URL).origin) throw new Error('Đường dẫn video không hợp lệ.')
      setPlayback({ ...result, url: url.href })
    } catch (cause) { setError(cause.message) } finally { setPending(false) }
  }
  return <article><h4>{video.name}</h4><p>{(video.bytes / 1048576).toFixed(1)} MiB · {Math.round(video.durationSeconds)} giây · lưu đến {displayTime(video.retainUntil)}</p>
    {video.ready ? <button type="button" disabled={pending} onClick={play}>{playback ? 'Lấy lại quyền phát video' : 'Xem video'}</button> : <p>Video chưa sẵn sàng hoặc đã hết hạn lưu trữ.</p>}
    {pending && <p role="status">Đang lấy quyền phát…</p>}{error && <p role="alert">{error}</p>}
    {playback && <><video src={playback.url} controls preload="metadata" aria-label={`Video ${video.name}`} style={{ maxWidth: '100%', width: 720 }} onError={() => setError('Không thể phát video. Nếu quyền phát đã hết hạn, hãy lấy lại quyền phát.')} />
      <p>Quyền phát hết hạn lúc {displayTime(playback.expiresAt)}.</p></>}
  </article>
}

export default function UavServicesPage() {
  const { can } = useAuth()
  const [params] = useSearchParams()
  const [page, setPage] = useState(1)
  const [creating, setCreating] = useState(false)
  const [id, setId] = useState(() => Number(params.get('requestId')) || null)
  const list = useApiQuery(`uav-services:${page}`, signal => api.request('/api/uav-services', { query: { page }, signal }))
  const detail = useApiQuery(`uav-service:${id}`, signal => api.request(`/api/uav-services/${id}`, { signal }), Boolean(id))
  const row = detail.data
  const action = name => row?.allowedActions?.includes(name)
  function saved(result) {
    if (result?.id && result?.allowedActions) detail.replaceData(result)
    else detail.reload()
    list.reload()
  }
  return <><PageHeader title="Dịch vụ UAV" description="Yêu cầu, báo giá, lịch bay, video và nghiệm thu theo từng hồ sơ." actions={can(P.UAV_SERVICES_CREATE) && <button type="button" onClick={() => setCreating(true)}>Yêu cầu dịch vụ UAV</button>} />
    {creating && <SectionCard title="Yêu cầu mới"><UavServiceCreateForm onCancel={() => setCreating(false)} onSaved={result => { setCreating(false); setId(result.id ?? result); list.reload() }} /></SectionCard>}
    <ApiState loading={list.loading} error={list.error} reload={list.reload} /><ApiState loading={detail.loading} error={detail.error} reload={detail.reload} />
    {row && <SectionCard title={`Dịch vụ UAV #${row.id}`} actions={<button type="button" onClick={detail.reload}>Tải lại hồ sơ</button>}>
      <p><StatusBadge status={row.status} /> · Phiên bản hồ sơ {row.revision}</p>
      <dl><dt>Nhu cầu</dt><dd>{typeLabels[row.type]}</dd><dt>Nông trại / khu vực</dt><dd>#{row.farmId} / {row.zoneId ? `#${row.zoneId}` : 'Toàn nông trại'}</dd>
        <dt>Người yêu cầu</dt><dd>#{row.requestedById}</dd><dt>Khung giờ mong muốn</dt><dd>{displayTime(row.desiredStartAt)} → {displayTime(row.desiredEndAt)}</dd>
        <dt>Người vận hành</dt><dd>{row.operatorId ? `#${row.operatorId}` : 'Chưa phân công'}</dd><dt>Người xếp lịch</dt><dd>{row.scheduledById ? `#${row.scheduledById}` : 'Chưa xếp lịch'}</dd>
        <dt>Lịch thực hiện</dt><dd>{row.startAt ? `${displayTime(row.startAt)} → ${displayTime(row.endAt)}` : 'Chưa xếp lịch'}</dd>
        <dt>Chuyến bay</dt><dd><StatusBadge status={row.flightStatus} /></dd><dt>Tải video lên</dt><dd><StatusBadge status={row.uploadStatus} /></dd><dt>Nghiệm thu</dt><dd><StatusBadge status={row.acceptanceStatus} /></dd></dl>
      <p style={{ whiteSpace: 'pre-wrap' }}>{row.notes}</p>{row.flightNote && <p>Kết quả chuyến bay: {row.flightNote}</p>}{row.acceptanceReason && <p>Ý kiến nghiệm thu: {row.acceptanceReason}</p>}
      {row.coveredContractId && <p>Đã bao gồm trong hợp đồng #{row.coveredContractId}: {row.coverageReason}. Không thu thêm phí.</p>}
      {row.currentQuote && <section aria-label="Báo giá hiện hành"><h3>Báo giá v{row.currentQuote.version}</h3><p>{row.currentQuote.scope} · {row.currentQuote.flightMinutes} phút bay</p>
        <ul>{row.currentQuote.lines.map((line, index) => <li key={index}>{line.description}: {formatVnd(line.amountVnd)}</li>)}</ul>
        <p>Tổng: <strong>{formatVnd(row.currentQuote.totalVnd)}</strong> · {row.currentQuote.acceptedAt ? 'Khách đã chấp nhận' : 'Chờ khách chấp nhận'} · {row.currentQuote.totalVnd === 0 ? 'Không cần thu phí' : row.currentQuote.paid ? 'Đã xác nhận khoản thu' : 'Chưa xác nhận khoản thu'}</p>
      </section>}
      {can(P.UAV_SERVICES_MANAGE) && action('QUOTE') && <UavQuoteForm key={`quote:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      {can(P.UAV_SERVICES_ACCEPT) && action('ACCEPT_QUOTE') && <UavActionForm row={row} action="accept-quote" title={`Chấp nhận báo giá v${row.currentQuote.version} — ${formatVnd(row.currentQuote.totalVnd)}`} onSaved={saved} build={() => ({ quoteVersion: row.currentQuote.version })}><p>Chấp nhận phạm vi và tổng phí của đúng phiên bản đang hiển thị.</p></UavActionForm>}
      {can(P.UAV_SERVICES_MANAGE) && action('PAYMENT') && <UavPaymentForm key={`payment:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      {can(P.UAV_SERVICES_MANAGE) && action('SCHEDULE') && <UavScheduleForm key={`schedule:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      {can(P.UAV_SERVICES_WORK) && action('FLIGHT') && <UavFlightForm key={`flight:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      {row.missionId && <section aria-label="Kết quả cảm biến"><h3>Nhiệm vụ cảm biến #{row.missionId}</h3><p>Thu tại thiết bị và đồng bộ lên server là hai bước riêng. Chỉ dữ liệu đã đồng bộ mới có thể xem trên web.</p>
        {row.dataTransfer && <p>Thiết bị báo đã thu: {row.dataTransfer.collectedRecords == null ? 'Chưa có báo cáo thu thập' : `${row.dataTransfer.collectedRecords} bản ghi mẫu`} · Server đã nhận: {row.dataTransfer.syncedRecords} giá trị kênh · Đồng bộ gần nhất: {displayTime(row.dataTransfer.lastSyncedAt)}</p>}
        {can(P.MISSIONS_VIEW) && <Link to={`/app/missions/${row.missionId}`}>Xem tiến độ thu và đồng bộ cảm biến</Link>}</section>}
      {can(P.UAV_SERVICES_WORK) && action('UPLOAD') && <UavUploadForm key={`upload:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      {row.videos?.length > 0 && <section aria-label="Video kết quả"><h3>Video đã lưu</h3>{row.videos.map(video => <UavVideo key={video.id} requestId={row.id} video={video} />)}</section>}
      {can(P.UAV_SERVICES_ACCEPT) && action('ACCEPTANCE') && <UavAcceptanceForm key={`acceptance:${row.id}:${row.revision}`} row={row} onSaved={saved} />}
      <details><summary>Lịch sử báo giá ({row.quotes?.length ?? 0})</summary>{row.quotes?.map(quote => <p key={quote.version}>v{quote.version} · {formatVnd(quote.totalVnd)} · {displayTime(quote.createdAt)} · {quote.acceptedAt ? 'Đã chấp nhận' : 'Chưa chấp nhận'}</p>)}</details>
      <h3>Lịch sử xử lý</h3><ol>{row.history?.map((item, index) => <li key={index}>{operationHistoryLabels[item.action] ?? getStatusLabel(item.action)} · Người dùng #{item.actorId} · {displayTime(item.at)}<p>{item.note === item.action ? operationHistoryLabels[item.note] ?? getStatusLabel(item.note) : item.note}</p></li>)}</ol>
    </SectionCard>}
    <DataTable caption="Yêu cầu dịch vụ UAV" loading={list.loading} rows={list.data?.items ?? []} columns={[
      { key: 'id', header: 'Mã' }, { key: 'farmId', header: 'Nông trại' }, { key: 'type', header: 'Nhu cầu', render: value => typeLabels[value] ?? 'Không xác định' },
      { key: 'desiredStartAt', header: 'Giờ mong muốn', render: displayTime }, { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} /> },
      { key: 'action', header: 'Thao tác', render: (_, item) => <button type="button" onClick={() => { setCreating(false); if (id === item.id) detail.reload(); else setId(item.id) }}>Mở yêu cầu #{item.id}</button> },
    ]} footer={list.data?.pagination.totalItems > 0 && <TablePagination page={page} totalPages={list.data.pagination.totalPages} pageSize={list.data.pagination.pageSize} totalItems={list.data.pagination.totalItems} onPageChange={setPage} disabled={list.loading} label="Phân trang dịch vụ UAV" />} />
  </>
}
