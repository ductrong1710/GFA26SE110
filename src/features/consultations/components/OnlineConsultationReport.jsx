import SurveyFarmFields from './SurveyFarmFields'
import SurveyZoneFields from './SurveyZoneFields'
import { loadReportProducts, saveReportDraft, submitSurveyReport, reviewSurveyReport } from '../api/onlineReport'
import { reportSubmissionIssues } from '../utils/reportSubmissionIssues.js'
import { useEffect, useId, useImperativeHandle, useRef, useState } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { validateReportBoundary } from '../utils/validateReportBoundary.js'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useInstallationHardware } from '../../installations/api/installationHardware'
import { calculatePolygonArea, isPointInsidePolygon } from '../../../shared/utils/geo'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import ConsultationReportMap, { zoneColor } from './ConsultationReportMap'
import Icon from '../../../shared/components/Icon'
import FieldBoundaryEditor, { BoundaryPointList, boundaryLabel, boundaryVertices, fieldPolygon, movePoint, orderedPoints } from '../../../shared/components/FieldBoundaryEditor'
import { SectionCard } from '../../../shared/ui'
import { showToast } from '../../../shared/utils/toast'
import { farmSubmissionFields, installationDate, rentalMonthsError, validRentalMonths, zoneSubmissionFields } from '../utils/surveySubmission'
import { useConsultationExpansion } from '../../rentals/hooks/useConsultationExpansion.js'
import { zoneExpansionPath } from '../../rentals/utils/zoneExpansion.js'
import { estimateExpansionTerm } from '../../rentals/utils/zoneExpansionTerm'
import { cropFlexLabels, cropFlexQuote, paidCropFlex, rentalAmount, reopenCropFlex, selectCropFlex, validReportCropFlexPolicy } from '../../crop-management/utils/reportCropFlex'
import '../styles/online-consultation-report.css'
import { reportStatus, reportError, steps, draftStep, containsDraftSnapshot, serializeZone, initial } from '../utils/reportDraft.js'
import { formatVnd, monthlyRental, periodRental, rentalPriceChanged, proposedQuantity } from '../utils/reportPricing.js'
import { ZoneConnectionWarnings } from './ProposedDeviceMap.jsx'
import { measurementKey, measurementLabel, productMeasurements, matchesMeasurement } from '../utils/reportMeasurements.js'
import { verification, withoutCheck, draftSurveyChecks } from '../utils/reportVerification.js'
import { ReportWarning } from './ReportWarning.jsx'
import { number, ha, polygonHa, zonesHa, declaredHa } from '../utils/surveyArea.js'
import { zoneFieldPlaceholders } from './SurveyReportFields.jsx'
import { ZoneCropFlex, CropFlexComparison } from './SurveyCropFlex.jsx'
import { staleCropFlex } from '../utils/reportCropFlexPolicy.js'
import { farmDeviceRole, emptyFarmDevices, defaultFarmRoles } from '../utils/farmDeviceProposal.js'
import { FarmDeviceEditor } from './FarmDeviceEditor.jsx'
import { ReportReview } from './ReportReview.jsx'
import { useConsultationReports } from '../hooks/useConsultationReports.js'
import { AdjustmentComparison } from './AdjustmentComparison.jsx'
export { reportStatus, draftStep } from '../utils/reportDraft.js'
export { useConsultationReports } from '../hooks/useConsultationReports.js'

export default function OnlineConsultationReport({ row, editable, admin, canReview = admin, editorHandle, processingVersion = 0, surveyChannel = 'ONLINE',
  hideWhenEmpty = false, arrivalImages = [], canSubmit = true, submitBlockedReason, onSubmitted, onReviewed, mode, title, reportId, reportQuery, adjustment, inlineReport }) {
  const navigate = useNavigate()
  const expansionQuery = useConsultationExpansion(row.zoneExpansionId ? row.id : null)
  const expansion = expansionQuery.data
  const zoneLimit = expansion ? 1 : 100
  const applyTerm = (zone, installationAt = form?.requestedInstallationAt) => expansion ? { ...zone,
    rentalMonths: expansion.months, expansionTerm: estimateExpansionTerm(expansion, new Date(), installationAt) } : zone
  const [pricingOpen, setPricingOpen] = useState(false)
  const dedicatedEditor = mode === 'edit'
  const dedicatedView = mode === 'view'
  const path = '/api/consultations/' + row.id + '/online-report'
  const standaloneQuery = useConsultationReports(row.id, !reportQuery)
  const query = reportQuery ?? standaloneQuery
  const catalog = useApiQuery('online-report-products:' + Boolean(admin), signal => loadReportProducts(admin, signal), true, 30_000)
  const hardware = useInstallationHardware(Boolean(editable && !admin))
  const [form, setForm] = useState(null)
  const policyPath = '/api/consultations/' + row.id + '/crop-flex-policy'
  const policyQuery = useApiQuery(policyPath, signal => api.request(policyPath, { signal, toast: false }), Boolean(form && editable && !admin))
  const policy = validReportCropFlexPolicy(policyQuery.data) ? policyQuery.data : null
  const [comparisonPolicy, setComparisonPolicy] = useState(null)
  const [step, setStep] = useState(0)
  const [collapsed, setCollapsed] = useState(false)
  const [collapseDialog, setCollapseDialog] = useState(false)
  const [selected, setSelected] = useState('farm')
  const [newZone, setNewZone] = useState(null)
  const [zoneEditor, setZoneEditor] = useState(null)
  const [measurementFilter, setMeasurementFilter] = useState('')
  const measurementPopoverId = useId()
  const measurementOptions = new Map()
  for (const product of catalog.data ?? []) {
    for (const value of productMeasurements(product)) {
      const key = measurementKey(value)
      if (key && !measurementOptions.has(key))
        measurementOptions.set(key, measurementLabel(value))
    }
  }
  const activeMeasurement = measurementOptions.has(measurementFilter) ? measurementFilter : ''
  const measurementZone = zoneEditor?.value.key
  const measurementMissing = Boolean(catalog.data && measurementFilter && !activeMeasurement)
  useEffect(() => { setMeasurementFilter('') }, [measurementZone])
  useEffect(() => { if (measurementMissing) setMeasurementFilter('') }, [measurementMissing])
  const [fieldBoundary, setFieldBoundary] = useState(null)
  const [boundaryEdit, setBoundaryEdit] = useState(null)
  const [boundaryExit, setBoundaryExit] = useState(null)
  const [deleteTarget, setDeleteTarget] = useState(null)
  const [fieldPosition, setFieldPosition] = useState(null)
  const [outsideBoundaryWarning, setOutsideBoundaryWarning] = useState(false)
  const [collectionChoice, setCollectionChoice] = useState(null)
  const [drawZoneChoice, setDrawZoneChoice] = useState(false)
  const [locatingFieldPoint, setLocatingFieldPoint] = useState(false)
  const [zonePaused, setZonePaused] = useState(false)
  const saveDraftButton = useRef(null)
  const [discardZone, setDiscardZone] = useState(false)
  const [fieldErrors, setFieldErrors] = useState({})
  const [submitDialog, setSubmitDialog] = useState(false)
  const [showSubmitIssues, setShowSubmitIssues] = useState(false)
  const [serverSubmitIssues, setServerSubmitIssues] = useState([])
  const [submitFailure, setSubmitFailure] = useState('')
  const [unconfirmedSubmit, setUnconfirmedSubmit] = useState(null)
  const submitIssuesRef = useRef(null)
  const [mapMode, setMapMode] = useState(null)
  const [resumeMap, setResumeMap] = useState(null)
  const mapDraftHandle = useRef(null)
  const [permissionLost, setPermissionLost] = useState(false)
  const [confirmedFarmRental, setConfirmedFarmRental] = useState(null)
  const editingRecord = useRef(null)
  const editorProcessingVersion = useRef(0)
  const mutation = useRef(false)
  const reportRef = useRef(null)
  const zoneNameRef = useRef(null)
  const addZoneRef = useRef(null)
  const [zoneDialog, setZoneDialog] = useState(false)
  const [drawTarget, setDrawTarget] = useState(null)
  const [exitPath, setExitPath] = useState(null)
  const [showReport, setShowReport] = useState(admin)
  const [view, setView] = useState(null)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState(false)
  const [reading, setReading] = useState(false)
  const [error, setError] = useState('')
  const [decision, setDecision] = useState(null)
  const [note, setNote] = useState('')
  const rows = query.data ?? []
  const latest = rows[0]
  const unsavedDraft = dirty || Boolean(form && step !== draftStep(editingRecord.current?.content))
  const depositPolicy = useApiQuery("adjustment-deposit-policy:" + row.id,
    signal => api.request("/api/admin/rental-deposit-policies/current", { signal }), Boolean(admin && adjustment && dedicatedView))
  const record = dedicatedView ? rows.find(r => r.id === reportId) : rows.find(r => r.id === view) ?? latest
  const opened = useRef(false)
  const paidZones = form?.zones.filter(zone => paidCropFlex(zone.cropFlex)) ?? []
  const stalePolicy = [...paidZones, zoneEditor?.value, newZone].some(zone => staleCropFlex(zone, policy))
  const promptedPolicy = useRef(null)
  const cropFlexEnabled = Boolean(form && editable && !admin)
  useEffect(() => {
    if (!cropFlexEnabled) return
    window.addEventListener('focus', policyQuery.reload)
    return () => window.removeEventListener('focus', policyQuery.reload)
  }, [cropFlexEnabled, policyQuery.reload])
  useEffect(() => {
    if (policyQuery.error?.status === 403) {
      setPermissionLost(true)
      setError(reportError(policyQuery.error))
    }
  }, [policyQuery.error])
  useEffect(() => {
    if (!stalePolicy || busy || comparisonPolicy || promptedPolicy.current === policy.policyVersionId) return
    promptedPolicy.current = policy.policyVersionId
    setSubmitDialog(false)
    setComparisonPolicy(policy)
  }, [stalePolicy, busy, comparisonPolicy, policy])

  function acceptCropFlexPolicy(accepted) {
    const confirmZone = zone => staleCropFlex(zone, accepted)
      ? { ...zone, cropFlex: selectCropFlex(zone.cropFlex.packageCode, accepted) } : zone
    update(content => ({ ...content, zones: content.zones.map(confirmZone) }))
    setZoneEditor(editor => editor && { ...editor, original: confirmZone(editor.original), value: confirmZone(editor.value) })
    setNewZone(confirmZone)
    setComparisonPolicy(null)
    setError('')
  }

  function matchesArrivalImage(image) {
    return arrivalImages.some(arrival =>
      arrival.contentType === image.contentType && arrival.dataBase64 === image.dataBase64)
  }

  function validateSurveySelection(images) {
    if (images.some(matchesArrivalImage)) {
      return 'Ảnh này đã được dùng để xác nhận đến trang trại. Vui lòng chọn ảnh minh chứng khảo sát khác.'
    }
  }

  function surveyImages(content) {
    const images = content.images ?? []
    if (content.surveyChannel === 'ONLINE' || !arrivalImages.length) return images
    // Older on-site reports may have copied arrival evidence into the report payload.
    return images.filter(image => !matchesArrivalImage(image))
  }

  useEffect(() => {
    if (mode || (!unsavedDraft && !zoneEditor && !mapMode && !newZone && !fieldBoundary)) return
    const warn = event => { event.preventDefault(); event.returnValue = '' }
    const link = event => {
      const target = event.target.closest?.('a[href]')
      if (!target || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey ||
          target.target || target.hasAttribute('download') || target.origin !== location.origin ||
          target.pathname === location.pathname && target.search === location.search) return
      event.preventDefault()
      event.stopPropagation()
      setExitPath(target.pathname + target.search + target.hash)
    }
    window.addEventListener('beforeunload', warn)
    document.addEventListener('click', link, true)
    return () => { window.removeEventListener('beforeunload', warn); document.removeEventListener('click', link, true) }
  }, [mode, unsavedDraft, zoneEditor, mapMode, newZone, fieldBoundary])

  useEffect(() => {
    if (!dedicatedEditor || !editable || opened.current || query.loading || query.error || expansionQuery.loading || expansionQuery.error) return
    opened.current = true
    void edit()
    // Initialize once for this mounted editor. Saving must not reset its workspace.
  }, [dedicatedEditor, editable, query.loading, query.error, expansionQuery.loading, expansionQuery.error, expansion])

  function update(updateContent) {
    setForm(updateContent)
    setDirty(true)
    setServerSubmitIssues([])
  }

  async function edit() {
    if (query.loading || query.error || expansionQuery.loading || expansionQuery.error || mutation.current) return
    let report = latest
    if (report && !dedicatedEditor) {
      mutation.current = true
      setBusy(true)
      setError('')
      try {
        const refreshed = await api.request(path)
        query.replaceData(refreshed)
        report = refreshed[0]
        if (!report || !['Draft', 'Returned'].includes(report.status)) {
          setCollapsed(false)
          setForm(null)
          setError('Bản nháp hiện không còn ở trạng thái có thể chỉnh sửa. Vui lòng kiểm tra lại hồ sơ.')
          return
        }
      } catch (err) {
        setError(reportError(err))
        return
      } finally { mutation.current = false; setBusy(false) }
    }
    editingRecord.current = report
    editorProcessingVersion.current = processingVersion
    setFieldErrors({})
    const base = report?.content ?? initial(row)
    const content = expansion ? { ...base, farmName: expansion.farmName, address: expansion.farmAddress || row.farmLocation,
      declaredArea: polygonHa(expansion.farmBoundary), areaUnit: 'ha', boundary: expansion.farmBoundary, fieldPoints: null } : base
    const workspace = content.draftEditor
    const restorePoints = value => value ? { ...value, points: orderedPoints(value.points, value.target) } : null
    setFieldBoundary(surveyChannel === 'ON_SITE' ? restorePoints(workspace?.fieldBoundary) : null)
    setBoundaryEdit(restorePoints(workspace?.boundaryEdit))
    setFieldPosition(null)
    promptedPolicy.current = null
    setShowSubmitIssues(false)
    setServerSubmitIssues([])
    setSubmitFailure('')
    const zones = content.zones.map(zone => applyTerm({
      ...reopenCropFlex(zone), rentalMonths: zone.rentalMonths ?? (zone.deviceRecommendations?.length ? content.rentalMonths : null),
    }, content.requestedInstallationAt))
    setForm({ ...content, zones, images: surveyImages(content) })
    setStep(draftStep(content))
    setSelected(workspace?.boundaryEdit?.target ?? workspace?.map?.target ?? workspace?.selectedTarget ?? workspace?.zone?.key ?? 'farm')
    setResumeMap(workspace?.map ?? null)
    setNewZone(workspace?.drawingZone ? applyTerm(workspace.drawingZone) : null)
    const zone = workspace?.zone
    setZoneEditor(zone ? { original: zones.find(item => item.key === zone.key), value: applyTerm(zone), creating: workspace.creatingZone } : null)
    setZonePaused(Boolean(workspace?.zonePaused))
    setError(''); setView(null); setCollapsed(false)
  }

  function addZone(draw = false, content = form, fieldMethod = null) {
    if (zonePaused && zoneEditor) { setZonePaused(false); return }
    if (content.zones.length >= zoneLimit || !content.boundary) return
    const key = globalThis.crypto?.randomUUID?.() ?? 'xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx'.replace(/[xy]/g,
      c => { const n = globalThis.crypto.getRandomValues(new Uint8Array(1))[0] & 15; return (c === 'x' ? n : (n & 3) | 8).toString(16) })
    let index = 0
    let name
    do { name = 'Zone ' + (index < 26 ? String.fromCharCode(65 + index) : index + 1); index++ }
    while (content.zones.some(z => z.name === name))
    const zone = applyTerm({ key, name: expansion?.zoneName ?? name, crop: expansion?.crop ?? '', declaredAreaHa: expansion?.areaHa ?? '', power: '',
      monitoring: [], verification: 'UNVERIFIED', boundary: null, deviceRecommendations: [], cropFlex: { packageCode: 'NONE' } })
    if (draw) {
      setNewZone(zone)
      if (fieldMethod) setFieldBoundary({ target: key, points: [], method: fieldMethod })
      else setDrawTarget(key)
    } else {
      openZone(zone, true)
    }
  }
  function openZone(zone, creating = false) {
    if (zonePaused && zoneEditor) { setZonePaused(false); return }
    setFieldErrors({})
    setZoneEditor({ original: zone, value: zone, creating })
  }

  function closeZone() {
    if (busy) return
    if (zoneEditor.original !== zoneEditor.value) setDiscardZone(true)
    else discardZoneEditor()
  }

  function discardZoneEditor() {
    if (zoneEditor?.creating && selected === zoneEditor.value.key) setSelected('farm')
    setZoneEditor(null)
    setZonePaused(false)
  }

  function afterBoundaryEdit(action) {
    if (!boundaryEdit) { action(); return true }
    setBoundaryExit(() => action)
    return false
  }

  function selectBoundary(key) {
    if (key === selected) return true
    return afterBoundaryEdit(() => setSelected(key))
  }

  function focusField(name, scope = reportRef.current) {
    requestAnimationFrame(() => {
      const field = scope?.querySelector('[data-report-field="' + name + '"]')
      const control = field?.matches('.ant-picker') ? field.querySelector('input') : field
      control?.focus()
    })
  }

  function goTo(next) {
    if (busy || reading) {
      setError('Chờ thao tác hiện tại hoàn tất trước khi chuyển bước.')
      return
    }
    if (zoneEditor && !zonePaused) setZonePaused(true)
    if (next !== 1 && mapMode) {
      const map = mapDraftHandle.current?.snapshot()
      if (map) setResumeMap(map)
      setMapMode(null)
    }
    setFieldErrors({})
    setError('')
    setStep(next)
  }

  function saveZone(next) {
    const { value, creating } = zoneEditor
    const errors = {}
    const recommendations = value.deviceRecommendations ?? []
    const overStock = recommendations.find(item => item.quantity > (catalog.data?.find(product =>
      product.id === item.publicContentId)?.availableQuantity ?? 0) -
      proposedQuantity(form.zones.filter(zone => zone.key !== value.key), item.publicContentId))
    const needsCatalog = !adjustment || recommendations.some(item => item.quantity >
      (zoneEditor.original?.deviceRecommendations?.find(old => old.publicContentId === item.publicContentId)?.quantity ?? 0))
    if (needsCatalog && recommendations.length && (!catalog.data || catalog.error)) errors.devices = 'Cần tải danh mục thiết bị để kiểm tra tồn kho.'
    else if (overStock && (!adjustment || overStock.quantity > (zoneEditor.original?.deviceRecommendations?.find(item => item.publicContentId === overStock.publicContentId)?.quantity ?? 0))) errors.devices = 'Số lượng đề xuất vượt tồn kho hoặc thiết bị đã ngừng cung cấp.'
    if (!expansion && (!adjustment || value.rentalMonths != null && value.rentalMonths !== "") && !validRentalMonths(value.rentalMonths))
      errors.rentalMonths = rentalMonthsError
    else if (!adjustment && paidCropFlex(value.cropFlex) && !cropFlexQuote(value))
      errors.cropFlex = 'Cần thiết bị, thời hạn thuê và số tiền hợp lệ cho gói CropFlex. Bạn vẫn có thể lưu bản nháp.'
    if (!adjustment && !value.name?.trim()) errors.name = 'Vui lòng nhập tên khu vực.'
    if (!adjustment && (!value.boundary || value.declaredAreaHa) && (!(number(value.declaredAreaHa) > 0) || number(value.declaredAreaHa) > 1e12))
      errors.declaredAreaHa = 'Nhập diện tích lớn hơn 0 và không vượt quá 10¹² ha.'
    setFieldErrors(errors)
    const first = Object.keys(errors)[0]
    if (first) { focusField(first, zoneNameRef.current?.closest('dialog')); return }
    const zone = adjustment ? value : { ...value, name: value.name.trim(), reason: '' }
    const content = { ...form, zones: creating ? [...form.zones, zone] : form.zones.map(z => z.key === zone.key ? zone : z) }
    update(content)
    setError('')
    setSelected(zone.key)
    setZoneEditor(null)
    showToast('success', creating ? 'Đã thêm khu vực ' + zone.name + ' vào báo cáo.' : 'Đã cập nhật thông tin khu vực ' + zone.name + '.')
    if (next) addZone(true, content)
  }

  function deleteBoundary() {
    const key = deleteTarget
    const wholeFarm = key === 'farm'
    update({
      ...form,
      ...(wholeFarm ? { boundary: null, fieldPoints: null, fieldClosure: null, boundaryMethod: null, polygonAreaM2: null,
        verifiedFarmChecks: withoutCheck(form.verifiedFarmChecks, 'boundary') } : {}),
      zones: wholeFarm ? [] : form.zones.filter(zone => zone.key !== key),
    })
    if (wholeFarm || zoneEditor?.value.key === key) {
      setZoneEditor(null)
      setZonePaused(false)
    }
    if (wholeFarm || fieldBoundary?.target === key) {
      setFieldBoundary(null)
      setFieldPosition(null)
      setLocatingFieldPoint(false)
    }
    if (wholeFarm || newZone?.key === key) setNewZone(null)
    if (wholeFarm || drawTarget === key) setDrawTarget(null)
    if (wholeFarm || resumeMap?.target === key) setResumeMap(null)
    if (wholeFarm || boundaryEdit?.target === key) setBoundaryEdit(null)
    setError('')
    setDeleteTarget(null)
    setSelected('farm')
  }

  function changeBoundary(key, boundary, fieldPoints = null, fieldClosure = null, boundaryMethod = fieldPoints ? null : "DRAWN") {
    if (key === 'center') { update({ ...form, ...boundary }); return }
    validateReportBoundary(key, boundary, { expansion, form, newZone, zoneEditor })
    const polygonAreaM2 = calculatePolygonArea(boundary)
    const fields = { boundary, fieldPoints, fieldClosure, boundaryMethod, polygonAreaM2 }
    const creatingZone = newZone?.key === key
    if (zoneEditor?.creating && zoneEditor.value.key === key) {
      setZoneEditor(editor => ({ ...editor, value: { ...editor.value, ...fields } }))
      setZonePaused(false)
      setDirty(true)
      return
    }
    if (creatingZone) {
      setFieldErrors({})
      setZoneEditor({ original: newZone, value: { ...newZone, ...fields }, creating: true })
      setZonePaused(false)
      setSelected(key)
      setNewZone(null)
      setDirty(true)
      return
    }
    update(key === 'farm' ? { ...form, ...fields, verifiedFarmChecks: withoutCheck(form.verifiedFarmChecks, 'boundary') }
      : { ...form, zones: form.zones.map(zone => zone.key === key
        ? { ...zone, ...fields, verifiedChecks: withoutCheck(zone.verifiedChecks, 'boundary') } : zone) })
  }

  function saveBoundaryEdit(continueWith) {
    try {
      const original = selectedShape
      const first = boundaryEdit.points[0]
      const closure = original.fieldClosure
      const start = closure?.startPoint
      const validClosure = start && first?.latitude === start.latitude && first?.longitude === start.longitude &&
        (!start.id || first.id === start.id)
      changeBoundary(boundaryEdit.target, fieldPolygon(boundaryEdit.points), boundaryEdit.points,
        validClosure ? closure : null, original.boundaryMethod)
      setBoundaryEdit(null)
      setBoundaryExit(null)
      setError('')
      if (continueWith) {
        if (zoneEditor?.creating) setZonePaused(true)
        continueWith()
      }
    } catch (err) { setError(boundaryError(err)) }
  }

  const boundaryError = err => err.message.startsWith('Ranh giới')
    ? 'Ranh giới không hợp lệ. Kiểm tra điểm trùng, thẳng hàng và đường tự cắt.' : err.message

  function completeFieldBoundary(fieldClosure = null) {
    try {
      const { target, points } = fieldBoundary
      changeBoundary(target, fieldPolygon(points), points, fieldClosure ? {
        closedAt: fieldClosure.closedAt,
        startPoint: { ...fieldClosure.startPoint, status: 'CONFIRMED', confirmedAt: fieldClosure.startPoint.confirmedAt ?? fieldClosure.closedAt },
        closingPoint: { ...fieldClosure.closingPoint, status: 'CONFIRMED', confirmedAt: fieldClosure.closedAt },
        distanceMeters: fieldClosure.distanceMeters,
      } : null)
      setFieldBoundary(null)
      setFieldPosition(null)
      setError('')
    } catch (err) { setError(boundaryError(err)) }
  }

  function replace(saved) {
    query.replaceData([saved, ...rows.filter(r => r.id !== saved.id)])

  }

  function submissionIssues() {
    return reportSubmissionIssues({ canSubmit, submitBlockedReason, pendingInput: reading || locatingFieldPoint,
      editingWorkspace: currentWorkspace() || mapMode, legacyFarmItems, form, showFarmDevices, farmDefaultsReady,
      catalogById, catalogLoaded: Boolean(catalog.data), surveyChannel, expansion })
  }

  function revealSubmissionIssues() {
    setShowSubmitIssues(true)
    requestAnimationFrame(() => submitIssuesRef.current?.focus())
  }

  function captureServerIssues(error) {
    const details = error.errors?.filter(item => item?.message) ?? []
    const issues = details.map(item => {
      const [, zoneKey, field] = /^zones\.([\w-]+)\.(\w+)$/i.exec(item.field ?? '') ?? []
      const zone = form.zones.find(entry => entry.key === zoneKey)
      if (zone) return { scope: zone.name, message: item.message, target: 1, zoneKey, field }
      if (item.field?.startsWith('farm.')) return { scope: 'Thông tin trang trại', message: item.message, target: 0, field: item.field.slice(5) }
      if (item.field === 'boundary' || item.field?.startsWith('map.') || item.field === 'report.workspace')
        return { scope: 'Bản đồ và ranh giới', message: item.message, target: 1 }
      return { scope: 'Máy chủ', message: item.message }
    })
    setServerSubmitIssues(issues.length ? issues : [{ scope: 'Máy chủ', message: reportError(error) }])
    setSubmitDialog(false)
    revealSubmissionIssues()
  }

  function editIssue({ target, zoneKey, field, message }) {
    setStep(target)
    setError('')
    if (field === 'farmDevices' && showFarmDevices) {
      requestAnimationFrame(() => {
        const section = reportRef.current?.querySelector('[data-report-field="farmDevices"]')
        section?.scrollIntoView({ block: 'start' })
        section?.focus({ preventScroll: true })
      })
      return
    }
    if (target === 1 && (!zoneKey || field === 'boundary')) {
      setSelected(zoneKey ?? 'farm')
      requestAnimationFrame(() => reportRef.current?.querySelector('.online-map-heading')?.scrollIntoView?.({ block: 'center' }))
      return
    }
    if (zoneKey) {
      const zone = form.zones.find(entry => entry.key === zoneKey)
      if (zone && (!zoneEditor || zoneEditor.value.key === zoneKey)) {
        setSelected(zoneKey)
        if (zoneEditor) setZonePaused(false)
        else openZone(zone)
      } else if (zoneEditor) {
        setError('Hoàn tất hoặc hủy khu vực đang chỉnh sửa trước khi mở khu vực khác.')
        return
      }
    }
    if (field) {
      setFieldErrors(errors => ({ ...errors, [field]: message }))
      requestAnimationFrame(() => focusField(field, zoneKey ? zoneNameRef.current?.closest('dialog') : reportRef.current))
    }
  }

  function confirmSubmit() {
    if (unconfirmedSubmit) { checkSubmissionStatus(); return }
    setError('')
    setSubmitFailure('')
    setServerSubmitIssues([])
    if (submissionIssues().length) { revealSubmissionIssues(); return }
    setShowSubmitIssues(false)
    if (stalePolicy) setComparisonPolicy(policy)
    else setSubmitDialog(true)
  }

  function completeSubmission(saved) {
    replace(saved)
    setForm(null)
    setSubmitDialog(false)
    setUnconfirmedSubmit(null)
    setShowReport(true)
    showToast('success', () => <div><strong>Gửi báo cáo thành công</strong><div>Báo cáo đã được gửi đến quản trị viên phê duyệt.</div></div>,
      { toastId: 'online-report-submitted-' + saved.id + '-' + saved.version })
    onSubmitted?.()
  }

  function failSubmission(message) {
    setSubmitDialog(false)
    setSubmitFailure(message)
    requestAnimationFrame(() => submitIssuesRef.current?.focus())
  }

  async function reconcileSubmission(attempt, reason) {
    try {
      const reports = await api.request(path, { retry: false, toast: false })
      const latestReport = reports[0]
      if (latestReport?.id === attempt.id && latestReport.version > attempt.version &&
          latestReport.submittedAt && ['Pending', 'Approved', 'Returned'].includes(latestReport.status)) {
        completeSubmission(latestReport)
        return true
      }
      if (latestReport?.id === attempt.id && latestReport.version === attempt.version && latestReport.status === 'Draft') {
        setUnconfirmedSubmit(null)
        failSubmission(reason ? reason + ' Máy chủ vẫn ghi nhận bản nháp.' : 'Máy chủ vẫn ghi nhận bản nháp. Bạn có thể thử gửi lại.')
        return false
      }
    } catch {
      // A failed read leaves the outcome unresolved.
    }
    setUnconfirmedSubmit(attempt)
    failSubmission('Chưa xác định được kết quả gửi báo cáo. Vui lòng kiểm tra lại trạng thái báo cáo.')
    return false
  }

  async function checkSubmissionStatus() {
    if (!unconfirmedSubmit || mutation.current) return
    mutation.current = true
    setBusy(true)
    try { await reconcileSubmission(unconfirmedSubmit) }
    finally { mutation.current = false; setBusy(false) }
  }

  function currentWorkspace() {
    if (adjustment) return null
    const map = mapDraftHandle.current?.snapshot() ?? resumeMap
    return zoneEditor || newZone || map || fieldBoundary || boundaryEdit ? {
      zone: zoneEditor ? serializeZone(zoneEditor.value) : null,
      creatingZone: Boolean(zoneEditor?.creating),
      drawingZone: newZone ? serializeZone(newZone) : null,
      map, fieldBoundary, boundaryEdit, zonePaused, selectedTarget: selected,
    } : null
  }

  async function save(submit = false, confirmedPricing = null, draftSuccessMessage = 'Đã lưu bản nháp') {
    if (submit && adjustment && !adjustmentPricesReady) return false
    if (submit && unconfirmedSubmit) return checkSubmissionStatus()
    if (submit && !mutation.current && form && !permissionLost && submissionIssues().length) {
      setSubmitDialog(false)
      revealSubmissionIssues()
      return false
    }
    if (mutation.current || reading || locatingFieldPoint || permissionLost || !form) return false
    mutation.current = true
    setBusy(true); setError('')
    if (submit) setSubmitFailure('')
    let attempt = null
    try {
      let saved = editingRecord.current
      const workspace = currentWorkspace()
      if (submit) {
        if (paidZones.length) {
          let currentPolicy
          try { currentPolicy = await api.request(policyPath, { retry: false, toast: false }) }
          catch (err) {
            if ([401, 403].includes(err.status)) throw err
            policyQuery.reload()
            failSubmission('Không thể xác thực chính sách CropFlex. Vui lòng thử lại.')
            return false
          }
          if (!validReportCropFlexPolicy(currentPolicy)) {
            failSubmission('Chính sách CropFlex chưa hợp lệ. Vui lòng thử lại.')
            return false
          }
          policyQuery.replaceData(currentPolicy)
          if (paidZones.some(zone => staleCropFlex(zone, currentPolicy))) {
            promptedPolicy.current = currentPolicy.policyVersionId
            setSubmitDialog(false)
            setComparisonPolicy(currentPolicy)
            return false
          }
        }
      }
      if (!submit || unsavedDraft || !saved || !saved.content.rentalPlanVersion || saved.status === 'Returned' || saved.content.draftEditor ||
          form.images.length !== (saved.content.images?.length ?? 0)) {
        const content = adjustment ? { ...saved.content, draftStep: step, draftEditor: null, devicePoints: form.devicePoints,
          zones: saved.content.zones.map((base, index) => ({
            ...base, deviceRecommendations: (confirmedPricing ?? form).zones[index].deviceRecommendations,
            rentalMonths: number(form.zones[index].rentalMonths), cropFlex: (confirmedPricing ?? form).zones[index].cropFlex,
          })) } : { ...form, draftStep: step, draftEditor: workspace, declaredArea: number(form.declaredArea),
          requestedInstallationAt: installationDate(form.requestedInstallationAt)?.toISOString() ?? null,
          zones: form.zones.map(serializeZone) }
        saved = await saveReportDraft(path, { expectedVersion: saved?.version ?? 0, expectedProcessingVersion: editorProcessingVersion.current, content,
            ...(confirmedPricing ? { confirmCurrentPrices: true } : {}) })
        editingRecord.current = saved
        replace(saved)
        if (workspace && !containsDraftSnapshot(workspace, saved.content?.draftEditor)) {
          setDirty(true)
          setError('Máy chủ chưa lưu đủ khu vực hoặc điểm ranh giới đang chỉnh sửa. Dữ liệu đang nhập vẫn được giữ. Vui lòng thử lưu lại.')
          return false
        }
        if (!dedicatedEditor || !workspace) setForm({ ...saved.content, zones: saved.content.zones.map(zone => applyTerm(zone, saved.content.requestedInstallationAt)) })
        setDirty(false)
      }
      if (submit) {
        attempt = { id: saved.id, version: saved.version }
        saved = await submitSurveyReport(path, { expectedVersion: saved.version, expectedProcessingVersion: editorProcessingVersion.current })
        if (saved?.status !== 'Pending' || saved.id !== attempt.id || !(saved.version > attempt.version))
          return await reconcileSubmission(attempt)
        completeSubmission(saved)
      } else {
        showToast('success', draftSuccessMessage, { toastId: 'online-report-draft' })
      }
      return true
    } catch (err) {
      if (attempt && (!err.status || err.status >= 500 || err.status === 408))
        return await reconcileSubmission(attempt, err.status >= 500 ? reportError(err) : undefined)
      if (err.status === 403) setPermissionLost(true)
      if (adjustment && err.status === 409) {
        setForm(current => ({ ...current, rentalPricesConfirmed: false }))
        catalog.reload()
        policyQuery.reload()
      }
      if (err.status === 409 && err.errors?.some(item => item.field === 'cropFlexPolicyVersion')) {
        policyQuery.reload()
        setSubmitDialog(false)
        setError(err.message)
      } else if (err.status === 409 && /giá thuê/i.test(err.message ?? '')) {
        catalog.reload()
        if (submit) failSubmission(adjustment ? 'Giá thuê đã thay đổi. Kiểm tra và xác nhận lại giá hiện hành trước khi gửi.'
          : 'Giá thuê đã thay đổi. Mở khu vực và chọn Dùng giá mới sau khi kiểm tra danh mục.')
        else setError(err.message)
      } else if ((err.status === 409 && /kho không đủ/i.test(err.message ?? '')) ||
        (err.status === 400 && /ngừng cung cấp/i.test(err.message ?? ''))) {
        catalog.reload()
        if (submit) failSubmission(err.message)
        else setError(err.message)
      } else if (submit && [400, 422].includes(err.status)) {
        captureServerIssues(err)
      } else if (submit) {
        const message = err.status === 401 ? 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.'
          : err.status === 409 ? err.message : reportError(err)
        failSubmission(message)
        if (err.status === 403) setError(message)
      } else setError(reportError(err))
    } finally { mutation.current = false; setBusy(false) }
  }

  async function review() {
    if (mutation.current || permissionLost) return
    mutation.current = true
    setBusy(true); setError('')
    try {
      const saved = await reviewSurveyReport(path, { expectedVersion: record.version, approve: decision === 'approve', note,
          ...(adjustment ? { expectedDepositPolicyVersionId: depositPolicy.data?.id, expectedProcessingVersion: processingVersion } : {}) })
      replace(saved); setDecision(null); setNote('')
      showToast('success', 'Đã lưu kết quả xử lý.')
      onReviewed?.()
    } catch (err) {
      if (err.status === 403) setPermissionLost(true)
      if (adjustment && err.status === 409 && /chính sách đặt cọc/i.test(err.message ?? "")) {
        depositPolicy.reload()
        setDecision(null)
      }
      if (err.status === 409 && /kho không đủ|ngừng cung cấp|không còn cho thuê/i.test(err.message ?? '')) {
        catalog.reload()
        setError(err.message)
      } else setError(reportError(err))
    } finally { mutation.current = false; setBusy(false) }
  }

  useImperativeHandle(editorHandle, () => ({
    get dirty() {
      if (dedicatedEditor) return Boolean(form && (mutation.current || unsavedDraft ||
        !containsDraftSnapshot(currentWorkspace(), editingRecord.current?.content.draftEditor)))
      return !collapsed && (unsavedDraft || Boolean(zoneEditor || mapMode || newZone || fieldBoundary || editingRecord.current?.content.draftEditor))
    },
    saveDraft: () => save(),
  }))

  const allowedSources = surveyChannel === 'ON_SITE' ? verification : Object.fromEntries(
    Object.entries(verification).filter(([key]) => key !== 'ON_SITE_OBSERVED'),
  )
  const zoned = form?.zones.find(z => z.key === selected)
  const pausedZone = zonePaused && zoneEditor?.creating ? zoneEditor.value : null
  const mapZones = pausedZone?.boundary ? [...form.zones, pausedZone] : form?.zones ?? []
  const selectedShape = selected === 'farm' ? form : mapZones.find(zone => zone.key === selected)
  const directBoundary = !(expansion && selected === 'farm') && !fieldBoundary && !mapMode && (!zoneEditor || zonePaused) && selectedShape?.boundary
    ? boundaryEdit ?? { target: selected, points: orderedPoints(boundaryVertices(selectedShape.boundary, selectedShape.fieldPoints).map(point => ({
          ...point, source: point.source ?? (selectedShape.boundaryMethod === 'DRAWN' ? 'DRAWN' : 'UNVERIFIED'),
          status: 'CONFIRMED',
        })), selected) }
    : null
  let boundaryPreview
  let boundaryWarning
  if (boundaryEdit) {
    try {
      const shape = fieldPolygon(boundaryEdit.points)
      boundaryPreview = polygonHa(shape)
      validateReportBoundary(boundaryEdit.target, shape, { expansion, form, newZone, zoneEditor })
    } catch (err) { boundaryWarning = boundaryError(err) }
  }
  const change = (key, value) => {
    const next = { ...form, [key]: value }
    const check = { address: 'address', crop: 'crop', description: 'conditions', monitoringNeeds: 'monitoring' }[key]
    if (check && form.verifiedFarmChecks) next.verifiedFarmChecks = withoutCheck(form.verifiedFarmChecks, check)
    if (expansion && key === 'requestedInstallationAt') next.zones = next.zones.map(zone => applyTerm(zone, value))
    update(next)
    if (fieldErrors[key] && !farmSubmissionFields(next, surveyChannel === 'ON_SITE')[key])
      setFieldErrors(({ [key]: cleared, ...errors }) => errors)
  }
  const zoneDraft = zoneEditor?.value
  const otherZones = form?.zones.filter(zone => zone.key !== zoneDraft?.key) ?? []
  const selectedDevices = zoneDraft?.deviceRecommendations ?? []
  const hiddenConflict = activeMeasurement && selectedDevices.some(item => {
    const product = catalog.data?.find(entry => entry.id === item.publicContentId)
    return product && !matchesMeasurement(product, activeMeasurement) &&
      (rentalPriceChanged(item, product) ||
        item.quantity > product.availableQuantity - proposedQuantity(otherZones, product.id))
  })
  const changeZone = (key, value) => {
    const check = { name: 'name', crop: 'crop-type', growth: 'growth', description: 'description', cropCondition: 'crop',
      power: 'power', powerNotes: 'power', terrain: 'terrain' }[key]
    setZoneEditor(editor => ({ ...editor, value: { ...editor.value, [key]: value,
      ...(check && editor.value.verifiedChecks ? { verifiedChecks: editor.value.verifiedChecks.filter(item => item !== check) } : {}),
    } }))
    if (fieldErrors[key] && !['devices', 'cropFlex'].includes(key) &&
        !zoneSubmissionFields({ ...zoneDraft, [key]: value }, surveyChannel === 'ON_SITE')[key])
      setFieldErrors(({ [key]: cleared, ...errors }) => errors)
    if (key === 'rentalMonths' && validRentalMonths(value) ||
        key === 'cropFlex' && (value.packageCode === 'NONE' || cropFlexQuote(zoneDraft, value))) {
      setFieldErrors(errors => {
        const next = { ...errors }
        delete next[key]
        return next
      })
    }
    if (['deviceRecommendations', 'rentalMonths'].includes(key) && cropFlexQuote({ ...zoneDraft, [key]: value })) {
      setFieldErrors(({ cropFlex, ...rest }) => rest)
    }
  }
  const recommendationDetails = product => ({
    inventoryDeviceTypeId: product.inventoryDeviceTypeId, productName: product.title, sku: product.sku,
    measurementsJson: product.measurementsJson, technicalSpecifications: product.technicalSpecifications,
    deploymentRole: product.deploymentRole, driverCode: product.driverCode, sensorBoardCode: product.sensorBoardCode,
    priceRevision: product.revision, monthlyRentVnd: product.estimatedMonthlyRentVnd,
  })
  const refreshRecommendationPrice = (recommendations, index, product) => recommendations.map((entry, i) => i === index
    ? { ...entry, ...recommendationDetails(product) }
    : entry)
  const formAllowed = editable && !permissionLost && (!latest || ['Draft', 'Returned'].includes(latest.status))
  const sourceReport = adjustment ? rows.find(item => item.id === adjustment.sourceReportId) : null
  const catalogById = new Map((catalog.data ?? []).map(item => [item.id, item]))
  const isFarmItem = item => farmDeviceRole(catalogById.get(item.publicContentId)?.deploymentRole ?? item.deploymentRole)
  const legacyFarmItems = (form?.zones ?? []).flatMap(zone => (zone.deviceRecommendations ?? []).filter(isFarmItem))
  const showFarmDevices = form && !form.isCropConversion && !form.isZoneExpansion && !expansion && !adjustment
  const farm = form?.farmDevices ?? emptyFarmDevices
  const farmDefaults = defaultFarmRoles.map(role => {
    const candidates = (catalog.data ?? []).filter(product => product.deploymentRole === role && product.availableQuantity > 0)
    const preferred = [...farm.devices, ...legacyFarmItems].find(item =>
      candidates.some(product => product.id === item.publicContentId))
    return candidates.find(product => product.id === preferred?.publicContentId) ??
      candidates.sort((left, right) => left.id - right.id)[0]
  })
  const farmDefaultsReady = Boolean(!catalog.error && farmDefaults.every(Boolean))
  const farmRentalKey = JSON.stringify([row.id, (form?.farmDevices?.devices ?? []).map(item =>
    [item.publicContentId, item.quantity, item.priceRevision, item.monthlyRentVnd])])

  useEffect(() => {
    if (!showFarmDevices || !formAllowed || !farmDefaultsReady || busy || zoneEditor) return
    const devices = farmDefaults.map(product => ({ publicContentId: product.id, ...recommendationDetails(product), quantity: 1 }))
    const devicesMatch = farm.devices.length === 2 && devices.every(item => farm.devices.some(existing =>
      existing.publicContentId === item.publicContentId && existing.quantity === 1 && existing.deploymentRole === item.deploymentRole &&
      existing.priceRevision === item.priceRevision && existing.monthlyRentVnd === item.monthlyRentVnd))
    if (devicesMatch && !farm.landingPoints.length && !farm.gatewayMounts.length && !legacyFarmItems.length) return
    const zones = form.zones.map(zone => ({ ...zone, deviceRecommendations: (zone.deviceRecommendations ?? []).filter(item => !isFarmItem(item)) }))
    const devicePoints = form.devicePoints?.filter(point =>
      !form.zones.some(zone => zone.key === point.zoneKey &&
        zone.deviceRecommendations?.some(item => item.publicContentId === point.publicContentId && isFarmItem(item))))
    update({ ...form, zones, devicePoints, farmDevices: { ...emptyFarmDevices, devices, pricing: devicesMatch ? farm.pricing : null } })
  })
  const adjustmentPricing = adjustment && form && !catalog.error && catalog.data &&
    form.zones.every(zone => zone.deviceRecommendations?.length && zone.deviceRecommendations.every(item => catalogById.has(item.publicContentId))) &&
    (!form.zones.some(zone => paidCropFlex(zone.cropFlex)) || policy && !policyQuery.error) ? {
      ...form, zones: form.zones.map(zone => ({
        ...zone, cropFlexSnapshot: null, estimatedRentalTotalVnd: null, monthlyRentalTotalVnd: null,
        cropFlex: paidCropFlex(zone.cropFlex) ? selectCropFlex(zone.cropFlex.packageCode, policy) : zone.cropFlex,
        deviceRecommendations: zone.deviceRecommendations.map(item => ({
          ...item, ...recommendationDetails(catalogById.get(item.publicContentId)), quantity: item.quantity,
        })),
      })),
    } : null
  const adjustmentPricesReady = Boolean(adjustmentPricing && form.rentalPricesConfirmed && editingRecord.current?.status === 'Draft' && !unsavedDraft &&
    form.zones.every(zone => !staleCropFlex(zone, policy) && zone.deviceRecommendations.every(item =>
      !rentalPriceChanged(item, catalogById.get(item.publicContentId)))))
  const visibleSubmitIssues = form && step === 2 && (showSubmitIssues || !canSubmit)
    ? [...submissionIssues(), ...serverSubmitIssues] : []
  if (hideWhenEmpty && !record && !query.error) return null
  function collapse() {
    setError('')
    if (unsavedDraft || mapMode || zoneEditor || newZone || fieldBoundary || editingRecord.current?.content.draftEditor) setCollapseDialog(true)
    else setCollapsed(true)
  }

  async function saveAndCollapse() {
    if (!(await save())) return
    setZoneEditor(null)
    setNewZone(null)
    setFieldBoundary(null)
    setFieldPosition(null)
    setDrawTarget(null)
    setResumeMap(null)
    setMapMode(null)
    setCollapseDialog(false)
    setCollapsed(true)
  }

  const saveButton = <button ref={saveDraftButton} type="button" className="app-ui-button app-ui-button--primary"
    disabled={busy || reading || locatingFieldPoint} onClick={() => dedicatedEditor ? save() : saveAndCollapse()}>
    <Icon name="save" size={16} /> {busy ? 'Đang lưu…' : 'Lưu nháp'}
  </button>
  const saveInZone = dedicatedEditor && zoneEditor && !zonePaused


  return <SectionCard className="online-report"
    title={title ?? <><Icon name="report" size={17} /> Báo cáo khảo sát và đề xuất kỹ thuật</>}
    description={mode && ('Yêu cầu #' + row.id + ' · Tư vấn ' + (surveyChannel === 'ON_SITE' ? 'tại vườn' : 'trực tuyến') +
      (dedicatedEditor && latest?.content.draftSavedAt ? ' · Lưu nháp lúc ' + time(latest.content.draftSavedAt) : ''))}
    actions={form && formAllowed && !collapsed && <>
      {!saveInZone && saveButton}
      {!dedicatedEditor && <button type="button" className="app-ui-button online-report-collapse"
        disabled={busy || reading} onClick={collapse}><Icon name="chevron" size={14} /> Thu gọn</button>}
    </>}>
    {collapsed && formAllowed ? <div className="management-form">
      <p>{latest?.status === 'Draft' ? 'Đã lưu bản nháp' : 'Chưa lập báo cáo'} · Bước {step + 1} / {steps.length} · {steps[step]}</p>
      {latest?.content.draftSavedAt && <p>Lưu gần nhất {time(latest.content.draftSavedAt)}</p>}
      {error && <p role="alert">{error}</p>}
      <button type="button" className="app-ui-button online-report-action" disabled={busy} onClick={latest?.status === 'Draft' ? edit : () => setCollapsed(false)}>
        {latest?.status === 'Draft' ? 'Tiếp tục lập báo cáo' : 'Tạo báo cáo'}
      </button>
    </div> :
    <div className="management-form" ref={reportRef}>
    <ApiState vietnamese {...query} />
    <ApiState vietnamese {...expansionQuery} />
    {expansion && <p><Link to={zoneExpansionPath(expansion.id)}>Thuê cho khu vực mới</Link> · {expansion.farmName} · HĐ-{expansion.contractId}</p>}
    {(!zoneEditor || zonePaused) && <ApiState vietnamese {...catalog} />}
    {formAllowed && latest?.status === 'Draft' && surveyChannel === 'ON_SITE' && latest.content.surveyChannel === 'ONLINE' &&
      <p>Vui lòng kiểm tra thông tin trang trại, ranh giới và từng khu vực trong bản nháp theo kết quả khảo sát thực tế.</p>}
    {error && !decision && !submitDialog && !collapseDialog && (!zoneEditor || zonePaused) && !mapMode && <p role="alert">{error}</p>}
    {!query.loading && !query.error && !form && !dedicatedEditor && <>
      <p>{(record && showReport ? record.content.surveyChannel : surveyChannel) === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Khảo sát trực tuyến miễn phí · 0 đ'} · {record?.status === 'Draft' ? 'Đã lưu bản nháp' : reportStatus[record?.status] ?? 'Chưa lập báo cáo'}{record && record.status !== 'Draft' && ' · ' + time(record.reviewedAt ?? record.submittedAt ?? record.createdAt)}</p>
      {formAllowed && latest?.status === 'Draft' && <p>
        Bước {draftStep(latest.content) + 1} / {steps.length} · {steps[draftStep(latest.content)]}
        {latest.content.draftSavedAt && ' · Lưu gần nhất ' + time(latest.content.draftSavedAt)}
      </p>}
      {dedicatedView && record && <div className="consultation-survey-meta">
        <span>Báo cáo #{record.id} · Phiên bản {record.revision}</span>
        <span>AE lập báo cáo · {record.engineerName}</span>
        {record.submittedAt && <span>Gửi lúc {time(record.submittedAt)}</span>}
      </div>}
      {!dedicatedView && (!record ? <div className="online-report-empty">
        <Icon name="report" size={26} />
        <div><h3>Chưa lập báo cáo.</h3><p>Ghi nhận thông tin trang trại, xác định khu vực canh tác và đề xuất nhu cầu giám sát dựa trên kết quả tư vấn khách hàng.</p></div>
        {formAllowed && <button type="button" className="app-ui-button app-ui-button--primary" onClick={edit}>
          <Icon name="plus" size={16} /> Tạo báo cáo
        </button>}
      </div> : formAllowed && <button type="button" className="app-ui-button app-ui-button--primary online-report-action" disabled={busy} onClick={edit}>
        {latest.status === 'Draft' ? 'Tiếp tục lập báo cáo' : 'Chỉnh sửa báo cáo khảo sát'}
      </button>)}
      {record?.status === 'Returned' && <p>Yêu cầu chỉnh sửa · {time(record.reviewedAt)} · {record.reviewNote}</p>}
      {!dedicatedView && record && !showReport && !formAllowed && <button type="button" className="app-ui-button online-report-action" onClick={() => setShowReport(true)}>Xem báo cáo khảo sát</button>}
      {rows.length > 1 && !(admin && dedicatedView) && <label>Lịch sử phiên bản<select value={record?.id} onChange={e => {
        if (dedicatedView) navigate('/app/consultations/' + row.id + '/survey/' + e.target.value)
        else { setView(Number(e.target.value)); setShowReport(true); setDecision(null) }
      }}>
        {rows.map(r => <option key={r.id} value={r.id}>Phiên bản {r.revision} · {reportStatus[r.status]}</option>)}</select></label>}
      {record && (dedicatedView || showReport) && <ReportReview key={record.id} row={row} record={record} admin={admin} inlineReport={inlineReport} versions={record.history ?? rows} surveyChannel={record.content.surveyChannel}
        content={{ ...record.content, images: surveyImages(record.content) }} products={catalog.data ?? []} />}
      {adjustment && record && <AdjustmentComparison source={sourceReport} content={record.content}
        adjustment={adjustment} depositPolicy={admin ? depositPolicy.data : null} />}
      {adjustment && admin && <ApiState vietnamese {...depositPolicy} />}
      {canReview && !permissionLost && record?.id === latest?.id && record?.status === 'Pending' && <>
        <div className="online-report-controls report-review-decisions">
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => setDecision('approve')}>Phê duyệt báo cáo</button>
          <button type="button" className="app-ui-button" onClick={() => setDecision('return')}>{dedicatedView ? 'Trả lại báo cáo' : 'Yêu cầu chỉnh sửa'}</button>
        </div>
        {decision && <ManagementDialog className="report-decision-dialog" title={<>
          <span className="report-decision-icon" data-tone={decision === 'approve' ? 'success' : 'warning'}>
            <Icon name={decision === 'approve' ? 'check' : 'pencil'} size={22} />
          </span>
          {decision === 'approve' ? 'Xác nhận phê duyệt' : 'Trả lại báo cáo'}
        </>}
          closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) { setDecision(null); setNote(''); setError('') } }}>
          <div className="report-decision-body">
          {error && <p role="alert" className="online-field-error">{error}</p>}
          <label>{decision === 'approve' ? 'Ghi chú (tùy chọn)' : 'Lý do trả lại (bắt buộc)'}
            <textarea rows={3} maxLength={2000} value={note} disabled={busy} required={decision === 'return'}
              placeholder={decision === 'approve' ? 'Nhập ghi chú (nếu có)…' : 'Nhập nội dung cần chỉnh sửa…'}
              onChange={e => setNote(e.target.value)} /></label>
          <div className="online-report-controls">
            <button type="button" className="app-ui-button" disabled={busy} onClick={() => { setDecision(null); setNote('') }}>Hủy</button>
            <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || decision === 'return' && !note.trim() || Boolean(adjustment && decision === 'approve' && (!depositPolicy.data || depositPolicy.loading || depositPolicy.error))} onClick={review}>
              {!busy && decision === 'approve' && <Icon name="check" size={17} />}
              {busy ? 'Đang xử lý…' : decision === 'approve' ? 'Xác nhận' : 'Xác nhận trả lại'}
            </button>
          </div>
          </div>
        </ManagementDialog>}
      </>}
    </>}
    {form && formAllowed && <fieldset disabled={busy} className="online-report-fieldset">
      <nav aria-label="Các bước lập báo cáo"><ol className="online-report-stepper">{steps.map((label, i) => (
        <li key={label} data-complete={i < step}>
          <button type="button" aria-label={`${i + 1}. ${label}`} aria-current={step === i ? 'step' : undefined} disabled={busy} onClick={() => goTo(i)}>
            <span className="online-step-number">{i < step ? <Icon name="check" size={16} /> : i + 1}</span><span>{label}</span>
            {i < step && <span className="app-ui-sr-only">Đã hoàn thành</span>}
          </button>
        </li>
      ))}</ol></nav>
      {adjustment && <><p>Nội dung khách yêu cầu: {adjustment.reason}</p><p>Giá danh mục và phí gói hiển thị để tham khảo trước khi chốt phương án.</p></>}
      {step === 0 && <SurveyFarmFields row={row} form={form} adjustment={adjustment} expansion={expansion}
        surveyChannel={surveyChannel} allowedSources={allowedSources} fieldErrors={fieldErrors} change={change}
        validateSurveySelection={validateSurveySelection} onReading={setReading} />}
      {step === 1 && <div className="online-report-grid">
        {adjustment ? <>
          <ConsultationReportMap farm={form} zones={form.zones} selected={selected} onSelect={setSelected} readOnly />
          <aside>
            {form.zones.map(zone => <div key={zone.key} className="online-zone-actions">
              <strong>{zone.name}</strong>
              <button type="button" className="app-ui-button" onClick={() => openZone(zone)}>Điều chỉnh {zone.name}</button>
            </div>)}
          </aside>
        </> : <>
        <div className="online-map-guide">
          <div className="online-map-heading">
            <h3>Bản đồ và khu vực canh tác</h3>
            {zonePaused && zoneEditor && <button type="button" className="app-ui-button" onClick={() => afterBoundaryEdit(() => setZonePaused(false))}>Tiếp tục chỉnh sửa khu vực</button>}
          </div>
          <div>
            <ol className="online-map-progress" aria-label="Tiến độ bản đồ">
              {['Xác định vị trí', surveyChannel === 'ON_SITE' ? 'Xác định ranh giới trang trại' : 'Vẽ trang trại', 'Phân chia khu vực'].map((label, i) =>
                <li key={label} aria-current={i === (form.boundary ? 2 : form.latitude != null || mapMode === 'farm' ? 1 : 0) ? 'step' : undefined}>{label}</li>)}
            </ol>
            <p>{surveyChannel === 'ON_SITE' ? 'Ưu tiên thu thập tọa độ tại các góc ranh giới. Có thể nhập điểm đo hoặc vẽ ranh giới dự kiến.'
              : form.boundary ? 'Khoanh từng khu vực rồi nhập thông tin cho khu vực vừa vẽ. Ranh giới vẽ là dự kiến.'
              : 'Tìm địa chỉ trang trại, sau đó quan sát bản đồ vệ tinh để xác định khu vực cần khoanh vùng.'}</p>
          </div>
          {!form.boundary && <p role="status">Xác định ranh giới trang trại trước khi thêm khu vực hoặc tiếp tục.</p>}
        </div>
        {surveyChannel === 'ON_SITE' && <div className="field-boundary-controls">
          {!fieldBoundary && <div className="app-ui-actions">
             {!expansion && <button type="button" className="app-ui-button" disabled={Boolean(mapMode || zoneEditor)}
               onClick={() => setCollectionChoice({ target: 'farm', method: 'GPS', reuse: true })}>Thu thập ranh giới trang trại</button>}
             <button type="button" className="app-ui-button" disabled={Boolean(!form.boundary || mapMode || zoneEditor)}
               onClick={() => setCollectionChoice({ target: form.zones.length >= zoneLimit ? (zoned ?? form.zones[0]).key : '', method: 'GPS', reuse: true })}>Thu thập ranh giới khu vực</button>
           </div>}
          {fieldBoundary && <FieldBoundaryEditor initialMethod={fieldBoundary.method} name={fieldBoundary.target === 'farm' ? 'Trang trại' : newZone?.name ?? form.zones.find(zone => zone.key === fieldBoundary.target)?.name}
            points={fieldBoundary.points}
            onBusyChange={setLocatingFieldPoint}
            onPosition={setFieldPosition}
            pendingPoint={fieldBoundary.pendingPoint} replacementPointId={fieldBoundary.replacementPointId}
            closureCandidate={fieldBoundary.closure}
            outsideWarning={outsideBoundaryWarning}
            acceptsPoint={fieldBoundary.target === 'farm' ? undefined : point => Boolean(form.boundary && isPointInsidePolygon(point, form.boundary))}
            onOutsideChange={outside => setOutsideBoundaryWarning(outside)}
            onPendingChange={pending => setFieldBoundary(current => current ? { ...current, pendingPoint: pending?.point ?? null,
              replacementPointId: pending?.replacementPointId ?? null } : current)}
            onClosureChange={closure => setFieldBoundary(current => current ? { ...current, closure: closure ? {
              closedAt: null,
              startPoint: current.points[0],
              closingPoint: closure.point,
              distanceMeters: closure.distanceMeters,
            } : null } : current)}
            shared={[{ name: 'Trang trại', fieldPoints: form.fieldPoints }, ...form.zones].flatMap(zone =>
              (zone.fieldPoints ?? []).map(point => ({ label: zone.name, point })))}
            onChange={points => { setFieldBoundary({ ...fieldBoundary, points: orderedPoints(points, fieldBoundary.target) }); setDirty(true) }}
            onFinish={completeFieldBoundary}
            onCancel={() => { setFieldBoundary(null); setFieldPosition(null); setNewZone(null); setError(''); setDirty(true) }} />}
        </div>}
        <ConsultationReportMap farmReadOnly={Boolean(expansion)} referenceZones={expansion?.existingZones} farm={form} zones={mapZones} selected={selected} onSelect={selectBoundary} onBoundary={changeBoundary}
          onDeleteBoundary={setDeleteTarget}
          allowGpsLocate={surveyChannel === 'ON_SITE'}
          onFarmPosition={expansion ? undefined : position => update({ ...form, latitude: position.latitude, longitude: position.longitude })}
          fieldBoundary={fieldBoundary} directBoundary={directBoundary} editingBoundary={Boolean(boundaryEdit)} fieldPosition={fieldPosition}
          onDrawFarm={() => afterBoundaryEdit(() => { setSelected('farm'); setDrawTarget('farm') })}
          onFieldPointDrag={(target, id, latitude, longitude) => {
            const active = fieldBoundary ?? directBoundary
            const point = active?.points.find(item => item.id === id)
            if (active?.target !== target || !point || (point.latitude === latitude && point.longitude === longitude)) return
            const points = active.points.map(item => item.id === id ? movePoint(item, latitude, longitude) : item)
            if (fieldBoundary) setFieldBoundary({ ...fieldBoundary, points })
            else setBoundaryEdit({ target, points })
            if (target !== 'farm' && form.boundary)
              setOutsideBoundaryWarning(!isPointInsidePolygon({ latitude, longitude }, form.boundary))
            setError('')
            setDirty(true)
          }}
          onPendingPointDrag={(latitude, longitude) => {
            if (!fieldBoundary?.pendingPoint) return
            const pendingPoint = {
              ...fieldBoundary.pendingPoint,
              latitude,
              longitude,
              adjusted: true,
              originalLatitude: fieldBoundary.pendingPoint.originalLatitude ?? fieldBoundary.pendingPoint.latitude,
              originalLongitude: fieldBoundary.pendingPoint.originalLongitude ?? fieldBoundary.pendingPoint.longitude,
              gpsAccuracy: fieldBoundary.pendingPoint.gpsAccuracy ?? fieldBoundary.pendingPoint.accuracy,
            }
            setFieldBoundary({ ...fieldBoundary, pendingPoint })
            setOutsideBoundaryWarning(fieldBoundary.target !== 'farm' &&
              Boolean(form.boundary) && !isPointInsidePolygon({ latitude, longitude }, form.boundary))
            setDirty(true)
          }}
          drawTarget={drawTarget} onDrawStart={() => setDrawTarget(null)} onDrawCancel={() => setNewZone(null)} onDrawZone={() => afterBoundaryEdit(() => zoned ? setDrawZoneChoice(true) : addZone(true))} onModeChange={setMapMode} onZoneDetails={fieldBoundary || boundaryEdit ? undefined : openZone}
          draftHandle={mapDraftHandle} resumeDraft={resumeMap} onResumeDraft={setResumeMap} savingDraft={busy}
          draftError={mapMode && !collapseDialog ? error : undefined} />
        {showFarmDevices && <FarmDeviceEditor content={form} products={catalog.data ?? []} configured={farmDefaultsReady}
          saving={busy} confirmed={confirmedFarmRental === farmRentalKey}
          disabled={Boolean(reading || locatingFieldPoint || mapMode || fieldBoundary || boundaryEdit || zoneEditor)}
          onConfirm={async () => {
            if (await save(false, null, 'Đã lưu đề xuất thuê UAV và UAV Gateway')) setConfirmedFarmRental(farmRentalKey)
          }} />}
        {collectionChoice && (() => {
          const { target, method, reuse } = collectionChoice
          const object = target === 'farm' ? form : form.zones.find(zone => zone.key === target)
          const vertices = boundaryVertices(object?.boundary, object?.fieldPoints)
          const changeChoice = fields => setCollectionChoice(current => ({ ...current, ...fields }))
          const title = target === 'farm' ? 'Thu thập ranh giới trang trại' : 'Thu thập ranh giới ' + (object?.name || 'khu vực')
          return <ManagementDialog title={title} className="boundary-collection-dialog"
            closeLabel="Đóng hộp thoại" onClose={() => setCollectionChoice(null)}>
            <div className="boundary-collection-body">
              {target === 'farm' ? <div className="boundary-collection-target"><span>Đối tượng thu thập</span><strong>Trang trại</strong></div>
                : <label className="boundary-collection-target"><span>Đối tượng thu thập</span>
                <select value={target} onChange={event => changeChoice({ target: event.target.value, reuse: true })}>
                  <option value="" disabled={form.zones.length >= zoneLimit}>Tạo khu vực mới</option>
                  {form.zones.map(zone => <option key={zone.key} value={zone.key}>{zone.name}</option>)}
                </select>
              </label>}
              <fieldset className="boundary-method-group">
                <legend>Chọn phương thức thu thập</legend>
                <div className="boundary-method-grid">
                  {[
                    { value: 'GPS', icon: 'target', label: 'GPS', hint: 'Thu thập vị trí trực tiếp' },
                    { value: 'MANUAL', icon: 'mapPin', label: 'Nhập tọa độ thủ công', hint: 'Nhập các điểm ranh giới' },
                  ].map(option => <label className="boundary-method-card" key={option.value}>
                    <span className="boundary-method-card-top">
                      <Icon name={option.icon} size={20} />
                      <input type="radio" name="boundary-collection-method" value={option.value}
                        aria-label={option.label} checked={method === option.value}
                        onChange={event => changeChoice({ method: event.target.value })} />
                    </span>
                    <strong>{option.label}</strong>
                    <span className="boundary-method-hint">{option.hint}</span>
                  </label>)}
                </div>
              </fieldset>
              {object?.boundary && <p>Ranh giới hiện có chỉ được cập nhật khi bạn hoàn tất phiên thu thập.</p>}
              {vertices.length > 0 && <label><input type="checkbox" checked={reuse}
                onChange={event => changeChoice({ reuse: event.target.checked })} /> Sử dụng lại {vertices.length} điểm hiện có</label>}
            </div>
            <footer>
              <button type="button" className="app-ui-button" onClick={() => setCollectionChoice(null)}>Hủy</button>
              <button type="button" className="app-ui-button app-ui-button--primary" disabled={!target && form.zones.length >= zoneLimit}
                onClick={() => {
                  setCollectionChoice(null)
                  afterBoundaryEdit(() => {
                    if (!target) { addZone(true, form, method); return }
                    const points = reuse ? vertices.map(point => ({ ...point,
                      source: point.source ?? (object.boundaryMethod === 'DRAWN' ? 'DRAWN' : 'UNVERIFIED'),
                      status: 'CONFIRMED',
                    })) : []
                    setSelected(target)
                    setFieldBoundary({ target, method, points: orderedPoints(points, target) })
                  })
                }}>Bắt đầu thu thập</button>
            </footer>
          </ManagementDialog>
        })()}
        {drawZoneChoice && <ManagementDialog title="Chọn khu vực cần vẽ" closeLabel="Đóng hộp thoại" onClose={() => setDrawZoneChoice(false)}>
          <div className="online-report-controls">
            <button type="button" className="app-ui-button" onClick={() => setDrawZoneChoice(false)}>Hủy</button>
            {zoned && <button type="button" className="app-ui-button" onClick={() => {
              setDrawZoneChoice(false); setDrawTarget(zoned.key)
            }}>{zoned.boundary ? 'Vẽ lại' : 'Bổ sung ranh giới'} · {zoned.name}</button>}
            <button type="button" className="app-ui-button app-ui-button--primary" disabled={form.zones.length >= 100}
              onClick={() => { setDrawZoneChoice(false); addZone(true) }}>Vẽ khu vực mới</button>
          </div>
        </ManagementDialog>}
        {boundaryEdit && <div className="online-report-controls" aria-label="Thay đổi ranh giới">
          {boundaryPreview != null && <span>Diện tích xem trước · {ha(boundaryPreview)}</span>}
          {boundaryWarning && <p role="alert">{boundaryWarning}</p>}
          <button type="button" className="app-ui-button" onClick={() => { setBoundaryEdit(null); setError('') }}>Hủy thay đổi</button>
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveBoundaryEdit()}>Lưu ranh giới</button>
        </div>}
        <aside className="online-zone-sidebar" aria-label="Khu vực canh tác">
          <div className="online-zone-farm">
            <button type="button" className="app-ui-button" aria-pressed={selected === 'farm'} disabled={Boolean(mapMode || fieldBoundary)} onClick={() => selectBoundary('farm')}>
              <Icon name="map" size={16} /> Trang trại
            </button>
            <strong>{form.farmName || 'Chưa đặt tên trang trại'}</strong>
            {form.address && <p>{form.address}</p>}
            <dl>
              <div><dt>Diện tích khai báo</dt><dd>{ha(declaredHa(form))}</dd></div>
              <div><dt>Ranh giới trên bản đồ</dt><dd>{form.boundary ? ha(polygonHa(form.boundary)) : 'Chưa vẽ'}</dd></div>
              <div><dt>Khu vực canh tác</dt><dd>{form.zones.length}</dd></div>
              {form.boundary && <div><dt>Phương thức tạo ranh giới</dt><dd>{boundaryLabel(form.boundary, form.fieldPoints, form.boundaryMethod)}</dd></div>}
            </dl>
            <BoundaryPointList shape={form} />
            {form.boundary && zonesHa(form.zones) - polygonHa(form.boundary) > .0001 &&
              <p role="alert">Tổng diện tích khu vực vượt diện tích nông trại đo từ bản đồ.</p>}
          </div>
          <section className="online-zone-list" aria-label="Danh sách khu vực">
            <header><h3>Danh sách khu vực canh tác ({form.zones.length})</h3>
              <button type="button" className="app-ui-button app-ui-button--primary" aria-haspopup="dialog"
                ref={addZoneRef} onClick={() => afterBoundaryEdit(() => setZoneDialog(true))} disabled={!form.boundary || Boolean(mapMode || fieldBoundary) || form.zones.length >= zoneLimit}>
                <Icon name="plus" size={16} /> Thêm khu vực
              </button></header>
            {form.zones.length ? <ul>{form.zones.map(zone => <li key={zone.key}>
              <div className="online-zone-card-actions">
                <button type="button" className="online-zone-row" aria-pressed={selected === zone.key}
                  disabled={Boolean(mapMode || fieldBoundary)} onClick={() => selectBoundary(zone.key)}>
                  <span className="online-zone-swatch" style={{ background: zoneColor(zone.key) }} />
                  <span><strong>{zone.name || 'Khu vực'}</strong><small>{zone.crop || 'Chưa ghi cây trồng'}</small></span>
                  <small>{ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa))}</small>
                  <small className="online-zone-status">{zone.boundary ? 'Có ranh giới' : 'Chưa xác định ranh giới'} · {zone.name.trim() && (zone.boundary || number(zone.declaredAreaHa) > 0) ? 'Đủ thông tin cơ bản' : 'Cần bổ sung'}</small>
                </button>
                <button type="button" className="app-ui-button online-zone-edit-button" aria-haspopup="dialog"
                  aria-label={`Chỉnh sửa ${zone.name || 'khu vực'}`} title={`Chỉnh sửa ${zone.name || 'khu vực'}`}
                  disabled={Boolean(mapMode || fieldBoundary || busy)} onClick={() => afterBoundaryEdit(() => openZone(zone))}>
                  <Icon name="pencil" size={16} />
                </button>
              </div>
              {zone.boundary && <p>{boundaryLabel(zone.boundary, zone.fieldPoints, zone.boundaryMethod)}</p>}
              <BoundaryPointList shape={zone} />
            </li>)}</ul> : <div className="online-zone-empty">
              <Icon name="polygon" size={26} />
              <strong>Chưa có khu vực</strong>
              <p>Thêm khu vực bằng cách vẽ ranh giới trên bản đồ hoặc nhập thông tin thủ công.</p>
            </div>}
          </section>
          {zoned && <div className="online-zone-actions">
            <strong>{zoned.name}</strong>
            <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)} onClick={() => afterBoundaryEdit(() => openZone(zoned))}>Chỉnh sửa thông tin</button>
            {zoned.boundary && <p>Diện tích từ polygon <strong>{ha(polygonHa(zoned.boundary))}</strong></p>}
            <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)}
              onClick={() => setDeleteTarget(zoned.key)}>Xóa khu vực</button>
          </div>}
        </aside>
        </>}
        {zoneEditor && !zonePaused && !comparisonPolicy && <ManagementDialog title={adjustment ? 'Điều chỉnh thiết bị thuê' : zoneEditor.creating ? 'Thiết lập khu vực canh tác' : 'Chỉnh sửa thông tin khu vực'}
          description={zoneEditor.creating && zoneDraft.boundary ? 'Nhập thông tin cho khu vực vừa xác định ranh giới.' : undefined}
          className="online-zone-dialog" initialFocusRef={zoneNameRef} fallbackFocusRef={addZoneRef} closeLabel="Đóng hộp thoại" closeDisabled={busy}
          onClose={() => { if (!busy) { if (adjustment) { closeZone(); return } setZonePaused(true); requestAnimationFrame(() => saveDraftButton.current?.focus({ preventScroll: true })) } }}>
          <div className="online-zone-editor">
            <aside className="online-zone-preview">
              <strong>{zoneDraft.name}</strong>
              {zoneDraft.boundary ? <>
                <p>Diện tích đo từ bản đồ <strong>{ha(polygonHa(zoneDraft.boundary))}</strong></p>
                <ConsultationReportMap farm={form} zones={[...form.zones.filter(z => z.key !== zoneDraft.key), zoneDraft]}
                  selected={zoneDraft.key} readOnly preview />
              </> : <p>Chưa xác định ranh giới</p>}
            </aside>
            <div className="management-form online-zone-form">
            <SurveyZoneFields zoneDraft={zoneDraft} adjustment={adjustment} allowedSources={allowedSources}
              surveyChannel={surveyChannel} fieldErrors={fieldErrors} changeZone={changeZone} zoneNameRef={zoneNameRef} />
            <fieldset data-report-field="devices" tabIndex={-1}><legend>Thiết bị đề xuất lắp đặt</legend>
              <ApiState vietnamese {...catalog} />
              <div className="online-measurement-filter">
                <button type="button" className="app-ui-button" popoverTarget={measurementPopoverId}>
                  <Icon name="listFilter" size={16} /> Lọc thiết bị phù hợp
                </button>
                <div id={measurementPopoverId} popover="auto" className="online-measurement-options"
                  role="group" aria-label="Chức năng đo">
                  {[['', 'Tất cả'], ...measurementOptions].map(([key, label]) =>
                    <button key={key} type="button" className="app-ui-button" aria-pressed={activeMeasurement === key}
                      popoverTarget={measurementPopoverId} popoverTargetAction="hide"
                      onClick={() => setMeasurementFilter(key)}>{label}</button>)}
                </div>
                {activeMeasurement && <>
                  <span>Đang lọc {measurementOptions.get(activeMeasurement)}</span>
                  <button type="button" className="app-ui-button" onClick={() => setMeasurementFilter('')}>Bỏ lọc</button>
                </>}
              </div>
              {hiddenConflict && <p role="alert">Thiết bị đã chọn có thay đổi giá hoặc tồn kho. Bỏ lọc để kiểm tra.</p>}
              {(catalog.data ?? []).filter(product => !farmDeviceRole(product.deploymentRole) && matchesMeasurement(product, activeMeasurement)).map(product => {
                const items = zoneDraft.deviceRecommendations ?? []
                const index = items.findIndex(item => item.publicContentId === product.id)
                const item = items[index]
                const quantity = item?.quantity ?? 0
                const elsewhere = proposedQuantity(otherZones, product.id)
                const limit = Math.min(1000, Math.max(0, product.availableQuantity - elsewhere))
                const updateQuantity = raw => {
                  const next = Number(raw)
                  if (!Number.isInteger(next) || next < 0 || next > Math.max(limit, quantity) || next === quantity) return
                  const otherItems = items.filter(entry => entry.publicContentId !== product.id)
                  changeZone('deviceRecommendations', next === 0 ? otherItems : [...otherItems, {
                    ...(item ?? { publicContentId: product.id, ...recommendationDetails(product) }),
                    quantity: next,
                  }])
                }
                return <div className="online-report-fields online-rental-product" key={product.id}>
                  <div><CatalogProductImage product={product} />
                    <strong>{product.title}</strong> {product.sku && <span>· {product.sku}</span>} {product.model && <span>· {product.model}</span>}
                    <p>{productMeasurements(product).map(measurementLabel).join(' · ')}</p>
                    {product.technicalSpecifications && <details><summary>Thông số kỹ thuật</summary>
                      <p style={{ whiteSpace: 'pre-wrap', overflowWrap: 'anywhere' }}>{product.technicalSpecifications}</p>
                    </details>}
                    <p>{adjustment ? "Giá danh mục tham khảo: " : ""}{formatVnd(product.estimatedMonthlyRentVnd)}/thiết bị/tháng</p>
                    {adjustment && item?.monthlyRentVnd != null && <p>Giá đang lưu trong nháp: {formatVnd(item.monthlyRentVnd)}/tháng</p>}
                    <p>Kho khả dụng: {product.availableQuantity} · khu vực khác: {elsewhere} · Có thể đề xuất: {limit}</p>
                    {quantity > limit && <p role="alert">Giảm số lượng để phù hợp với kho hiện tại.</p>}
                    {!adjustment && item && rentalPriceChanged(item, product) &&
                      <p role="alert">Giá thuê đã thay đổi. <button type="button" onClick={() => changeZone('deviceRecommendations', refreshRecommendationPrice(items, index, product))}>Dùng giá mới</button></p>}
                  </div>
                  <div>
                    <label htmlFor={'quantity-' + product.id}>Số lượng {product.title}</label>
                    <div className="online-rental-quantity">
                      <button className="app-ui-button" type="button" aria-label={'Giảm ' + product.title} disabled={!quantity} onClick={() => updateQuantity(quantity - 1)}>−</button>
                      <input id={'quantity-' + product.id} type="number" min="0" max={limit} step="1" value={quantity} onChange={event => updateQuantity(event.target.value)} />
                      <button className="app-ui-button" type="button" aria-label={'Tăng ' + product.title} disabled={quantity >= limit} onClick={() => updateQuantity(quantity + 1)}>+</button>
                    </div>
                    <p>Thành tiền mỗi tháng: {formatVnd(rentalAmount([{ quantity, monthlyRentVnd: item?.monthlyRentVnd ?? product.estimatedMonthlyRentVnd }], 1))}</p>
                  </div>
                </div>
              })}
              {selectedDevices.some(isFarmItem) && <p role="alert">UAV và UAV Gateway thuộc trang trại. Mở phần Thiết bị dùng chung ở Tổng quan để chuyển, hoặc bỏ từng thiết bị tại đây.</p>}
              {selectedDevices.filter(isFarmItem).map(item => <p key={item.publicContentId}>{item.sku ?? item.productName}{' '}
                <button type="button" onClick={() => changeZone('deviceRecommendations', selectedDevices.filter(entry => entry !== item))}>Bỏ khỏi khu vực</button></p>)}
              {catalog.data && !catalog.error && selectedDevices.filter(item => !isFarmItem(item) && !catalog.data.some(product =>
                product.id === item.publicContentId)).map((item, index) =>
                <p key={index} role="alert">{item.productName || 'Thiết bị đã lưu'} hiện không còn đủ tồn khả dụng, không phù hợp hoặc đã ngừng cung cấp. Hãy kiểm tra và điều chỉnh đề xuất.
                  <button type="button" onClick={() => changeZone('deviceRecommendations', zoneDraft.deviceRecommendations.filter(entry => entry !== item))}>Bỏ thiết bị</button></p>)}
              {expansion ? <p>Thời lượng thuê theo yêu cầu: {expansion.months} tháng, {expansion.days} ngày.</p> : <label>Thời hạn thuê dự kiến (tháng)
                <input type="number" min="1" max="12" step="1" data-report-field="rentalMonths"
                  aria-label="Thời hạn thuê dự kiến (tháng)" aria-describedby="zone-rental-months-help"
                  aria-invalid={Boolean(fieldErrors.rentalMonths || zoneDraft.rentalMonths != null &&
                    zoneDraft.rentalMonths !== '' && !validRentalMonths(zoneDraft.rentalMonths))}
                  placeholder={zoneFieldPlaceholders.rentalMonths} value={zoneDraft.rentalMonths ?? ''}
                  onChange={event => changeZone('rentalMonths', event.target.value)} />
                <small id="zone-rental-months-help">Thời hạn thuê từ 1 đến 12 tháng</small>
                {(fieldErrors.rentalMonths || zoneDraft.rentalMonths != null && zoneDraft.rentalMonths !== '' &&
                  !validRentalMonths(zoneDraft.rentalMonths)) &&
                  <small className="online-field-error" role="alert">{fieldErrors.rentalMonths || rentalMonthsError}</small>}
              </label>}
              <p>{(zoneDraft.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0)} thiết bị · {formatVnd(monthlyRental(zoneDraft))}/tháng · Tổng dự kiến: {formatVnd(periodRental(zoneDraft))}</p>
              <ZoneConnectionWarnings zone={zoneDraft} devicePoints={form.devicePoints} products={catalogById} hardware={hardware} />
            </fieldset>
            {fieldErrors.devices && <p role="alert">{fieldErrors.devices}</p>}
            {paidCropFlex(zoneDraft.cropFlex) && !selectedDevices.some(item => item.quantity > 0) && <ReportWarning>
              Chưa có thiết bị thuê. Bạn đang chọn {cropFlexLabels[zoneDraft.cropFlex.packageCode]}. Vui lòng bổ sung thiết bị hoặc chọn không đăng ký CropFlex.
            </ReportWarning>}
            <ZoneCropFlex zone={zoneDraft} policy={policy} query={policyQuery} stale={staleCropFlex(zoneDraft, policy)}
              onChange={choice => changeZone('cropFlex', choice)} compare={() => setComparisonPolicy(policy)} />
            {fieldErrors.cropFlex && <p role="alert">{fieldErrors.cropFlex}</p>}
            </div>
          </div>
          <footer className="online-report-controls">
            {saveInZone && !adjustment && saveButton}
            <button type="button" className="app-ui-button" onClick={closeZone}>Hủy</button>
            <button type="button" className="app-ui-button" onClick={() => saveZone(false)}>Lưu khu vực</button>
            {error && <p role="alert">{error}</p>}
            {zoneEditor.creating && form.boundary && form.zones.length < 99 && <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveZone(true)}>Lưu và vẽ khu vực tiếp theo</button>}
          </footer>
        </ManagementDialog>}
        {discardZone && <ManagementDialog title={zoneEditor.creating ? 'Hủy tạo khu vực?' : 'Hủy chỉnh sửa khu vực?'}
          description={zoneDraft.boundary && zoneEditor.creating ? 'Ranh giới vừa vẽ và thông tin chưa lưu sẽ bị loại bỏ.' : 'Thông tin chưa lưu sẽ bị loại bỏ.'} closeLabel="Đóng hộp thoại" onClose={() => setDiscardZone(false)}>
          <footer>
            <button type="button" className="app-ui-button" onClick={() => setDiscardZone(false)}>Tiếp tục nhập</button>
            <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => { setDiscardZone(false); discardZoneEditor() }}>{zoneEditor.creating ? 'Hủy tạo khu vực' : 'Hủy chỉnh sửa'}</button>
          </footer>
        </ManagementDialog>}
        {zoneDialog && <ManagementDialog title="Thêm khu vực" closeLabel="Đóng hộp thoại" onClose={() => setZoneDialog(false)}>
          <div className="online-zone-options">
            <button type="button" disabled={!form.boundary} onClick={() => { setZoneDialog(false); addZone(true) }}>
              <span className="online-zone-illustration"><Icon name="polygon" size={42} /></span>
              <strong>Vẽ khu vực trên bản đồ</strong>
              <span>{form.boundary ? 'Khi biết vị trí và ranh giới khu vực trồng cây.' : 'Vẽ ranh giới nông trại trước để dùng lựa chọn này.'}</span>
            </button>
            <button type="button" onClick={() => { setZoneDialog(false); addZone() }}>
              <span className="online-zone-illustration online-zone-illustration--fields" aria-hidden="true">
                <span>Tên khu vực</span><span>Diện tích (ha)</span>
              </span>
              <strong>Tạo khu vực thủ công</strong>
              <span>Áp dụng khi chưa xác định được ranh giới GPS.</span>
            </button>
          </div>
          <footer><button type="button" className="app-ui-button" onClick={() => setZoneDialog(false)}>Hủy</button></footer>
        </ManagementDialog>}
      </div>}
      {adjustment && step === 2 && <AdjustmentComparison source={sourceReport}
        content={adjustmentPricing ?? form} adjustment={adjustment} preview />}
      {adjustment && step === 2 && !adjustmentPricing && <p role="alert">Kiểm tra thiết bị còn cung cấp và chính sách CropFlex trước khi xác nhận giá.</p>}
      {step === 2 && form.zones.map(zone => <ZoneConnectionWarnings key={zone.key} zone={zone} devicePoints={form.devicePoints} products={catalogById} hardware={hardware} />)}
      {step === 2 && <ReportReview row={row} record={latest} content={form} surveyChannel={surveyChannel} products={catalog.data ?? []}
        compactZones
        draftChecks={surveyChannel === 'ON_SITE' && !expansion && !adjustment && !form.isCropConversion
          ? draftSurveyChecks(form, latest?.surveyChecks) : undefined} />}
      {!adjustment && step === 2 && stalePolicy && <p role="alert">Cần xác nhận chính sách CropFlex trước khi gửi. <button type="button" onClick={() => setComparisonPolicy(policy)}>Đối chiếu chính sách</button></p>}
      {!adjustment && step === 2 && paidZones.length > 0 && !policy && <p role="status">Chưa xác thực được chính sách CropFlex. <button type="button" onClick={policyQuery.reload}>Thử lại</button></p>}
      {step === 2 && submitFailure && <ReportWarning className="online-report-warning online-report-error" tabIndex={-1} ref={submitIssuesRef}>
        <strong>{unconfirmedSubmit ? 'Chưa xác định kết quả gửi báo cáo' : 'Gửi báo cáo thất bại'}</strong>
        <p>{submitFailure}</p><p>Dữ liệu đã nhập vẫn được giữ nguyên.</p>
      </ReportWarning>}
      {step === 2 && !submitFailure && visibleSubmitIssues.length > 0 && <ReportWarning className="online-report-warning online-report-error" tabIndex={-1} ref={submitIssuesRef}>
        <strong>Báo cáo chưa đủ điều kiện gửi</strong>
        <p>Vui lòng bổ sung các thông tin sau:</p>
        <ul>{visibleSubmitIssues.map((issue, index) => <li key={index}>
          <div><strong>{issue.scope}</strong><p>{issue.message}</p></div>
          {issue.target !== undefined && <button type="button" className="app-ui-button" onClick={() => editIssue(issue)}>Chỉnh sửa</button>}
        </li>)}</ul>
      </ReportWarning>}
      {step !== 2 && form.boundary && declaredHa(form) != null && Math.abs(declaredHa(form) - polygonHa(form.boundary)) >= .0001 &&
        <p role="status">Diện tích khai báo ({ha(declaredHa(form))}) khác diện tích bản đồ ({ha(polygonHa(form.boundary))}). Hãy kiểm tra hai giá trị.</p>}
      <div className="online-report-controls">
        {step > 0 && <button type="button" className="app-ui-button" disabled={Boolean(mapMode || fieldBoundary)} onClick={() => goTo(step - 1)}>Quay lại chỉnh sửa</button>}
        {adjustment && step === 2 && <button type="button" className="app-ui-button"
          disabled={busy || !adjustmentPricing} onClick={() => setPricingOpen(true)}>Xác nhận giá và CropFlex hiện hành</button>}
        <button type="button" className="app-ui-button app-ui-button--primary"
          disabled={busy || (step === 2 ? !canSubmit || Boolean(adjustment && !adjustmentPricesReady) : reading)}
          onClick={() => step === 2 ? confirmSubmit() : goTo(step + 1)}>{step === 2
            ? busy ? 'Đang xử lý báo cáo…' : unconfirmedSubmit ? 'Kiểm tra trạng thái báo cáo' : 'Gửi quản trị viên phê duyệt' : 'Tiếp tục'}<Icon name={step === 2 ? 'send' : 'chevron'} size={16} /></button>
      </div>
    </fieldset>}
    {boundaryExit && <ManagementDialog title="Ranh giới có thay đổi chưa lưu" closeLabel="Đóng hộp thoại" onClose={() => setBoundaryExit(null)}>
      {error && <p role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" onClick={() => setBoundaryExit(null)}>Tiếp tục chỉnh sửa</button>
        <button type="button" className="app-ui-button" onClick={() => { setBoundaryEdit(null); setBoundaryExit(null); setError(''); boundaryExit() }}>Hủy thay đổi</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => saveBoundaryEdit(boundaryExit)}>Lưu ranh giới và tiếp tục</button>
      </footer>
    </ManagementDialog>}
    {deleteTarget && <ManagementDialog title={deleteTarget === 'farm' ? 'Xóa ranh giới trang trại?' : 'Xóa khu vực canh tác?'}
      description={deleteTarget === 'farm'
        ? `Ranh giới trang trại và toàn bộ ${form.zones.length} khu vực canh tác sẽ bị xóa, bao gồm tọa độ, thông tin đang nhập và thiết bị đề xuất.`
        : `Khu vực ${form.zones.find(zone => zone.key === deleteTarget)?.name || ''} sẽ bị xóa cùng ranh giới, tọa độ và thiết bị đề xuất.`}
      closeLabel="Đóng hộp thoại" onClose={() => setDeleteTarget(null)}>
      <footer>
        <button type="button" className="app-ui-button" onClick={() => setDeleteTarget(null)}>Hủy</button>
        <button type="button" className="app-ui-button app-ui-button--primary" onClick={deleteBoundary}>Xác nhận xóa</button>
      </footer>
    </ManagementDialog>}
    {collapseDialog && <ManagementDialog title="Thu gọn báo cáo"
      description="Báo cáo có nội dung chưa được lưu. Dùng nút Lưu nháp ở đầu báo cáo để lưu và thu gọn."
      closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) { setCollapseDialog(false); setError('') } }}>
      {error && <p className="online-dialog-error" role="alert">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => { setCollapseDialog(false); setError('') }}>Quay lại</button>
      </footer>
    </ManagementDialog>}
    {exitPath && <ManagementDialog title="Rời báo cáo?" description="Báo cáo có thay đổi chưa lưu." closeLabel="Đóng hộp thoại"
      closeDisabled={busy} onClose={() => { if (!busy) setExitPath(null) }}>
      {error && <p role="alert" className="online-dialog-error">{error}</p>}
      <footer>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => setExitPath(null)}>Ở lại</button>
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => navigate(exitPath)}>Rời khỏi không lưu</button>
      </footer>
    </ManagementDialog>}
    {comparisonPolicy && formAllowed && <CropFlexComparison zones={form.zones} editor={zoneEditor} drawingZone={newZone}
      policy={comparisonPolicy} dismiss={() => setComparisonPolicy(null)} confirm={acceptCropFlexPolicy} />}
    {pricingOpen && <ManagementDialog title="Xác nhận giá và CropFlex hiện hành"
      description="Áp dụng giá và chính sách hiện hành cho toàn bộ khu vực, kể cả các mục không đổi." closeDisabled={busy}
      onClose={() => { if (!busy) setPricingOpen(false) }}>
      <AdjustmentComparison source={sourceReport} content={adjustmentPricing ?? form} adjustment={adjustment} preview />
      <footer className="online-report-controls">
        <button type="button" className="app-ui-button" disabled={busy} onClick={() => setPricingOpen(false)}>Quay lại</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || !adjustmentPricing}
          onClick={async () => { if (await save(false, adjustmentPricing)) setPricingOpen(false) }}>Áp dụng giá hiện hành</button>
      </footer>
      {error && <p role="alert">{error}</p>}
    </ManagementDialog>}
    {submitDialog && <ManagementDialog title="Gửi báo cáo khảo sát để phê duyệt?" description="Quản trị viên sẽ xem xét thông tin trang trại và các khu vực đã ghi nhận." closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) setSubmitDialog(false) }}>
      {error && <p className="online-dialog-error" role="alert">{error}</p>}
      <p className="online-dialog-details">{form.farmName} · {form.zones.length} khu vực · {surveyChannel === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Trực tuyến miễn phí · 0 đ'}</p>
      <footer><button type="button" className="app-ui-button" disabled={busy} onClick={() => setSubmitDialog(false)}>Kiểm tra lại</button>
        <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || permissionLost} onClick={() => save(true)}>{busy ? 'Đang gửi…' : 'Xác nhận gửi báo cáo'}</button></footer>
    </ManagementDialog>}
    </div>}
  </SectionCard>
}
