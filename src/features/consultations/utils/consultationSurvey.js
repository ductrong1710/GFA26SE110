import { reportStatus } from './reportDraft.js'

export const detailPath = id => '/app/consultations/' + id

export const surveyPath = (id, reportId) => detailPath(id) + '/survey/' + reportId

export const channelName = channel => channel === 'ON_SITE' ? 'Tư vấn tại vườn' : 'Tư vấn trực tuyến'

export const statusName = { ...reportStatus, Draft: 'Đã lưu bản nháp', Pending: 'Chờ quản trị viên phê duyệt' }

export const validId = value => /^[1-9]\d*$/.test(value ?? '') && Number(value) <= 2147483647

export function consultationSurveyAccess(row, visit) {
  const current = visit?.current
  const channel = visit && 'processingChannel' in visit ? visit.processingChannel : visit?.channel ?? row?.channel ?? row?.preferredChannel
  const onSite = channel === 'ON_SITE'
  const onSiteReady = Boolean(onSite && current?.reviewStatus === 'APPROVED' && current.scheduledAt &&
    (current.amountVnd === 0 || current.paymentStatus === 'CONFIRMED' || current.payment) &&
    !['CREATING', 'PENDING', 'RECONCILIATION_REQUIRED'].includes(current.payOs?.status) &&
    current.arrivedAt && current.surveyStartedAt && current.arrivalImages?.length && ['SURVEYING', 'WAITING_RETURN', 'RETURNING', 'COMPLETED'].includes(current?.workStatus) &&
    (!current.workIssue || current.surveyStartedAt))
  const onlineReady = Boolean(channel === 'ONLINE' && visit && !['PENDING', 'RETURNED'].includes(current?.reviewStatus))
  const dossier = row?.history?.findLast(item => ['INSTALLATION_SUBMITTED', 'INSTALLATION_APPROVED', 'INSTALLATION_RETURNED'].includes(item.action))
  return { channel, onSite, onSiteReady, onlineReady, ready: onSiteReady || onlineReady, dossier,
    locked: Boolean(dossier && dossier.action !== 'INSTALLATION_RETURNED') }
}
