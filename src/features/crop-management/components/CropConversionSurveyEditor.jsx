import { useImperativeHandle, useRef, useState } from 'react'
import { SectionCard } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { Boundaries } from './ConversionBoundaries.jsx'

export function CropConversionSurveyEditor({ detail, row, draft, editorHandle, processingVersion, channel, canSubmit, onSubmitted }) {
  const [saved, setSaved] = useState(draft)
  const [dirty, setDirty] = useState(false)
  const [busy, setBusy] = useState(false)
  const [notice, setNotice] = useState('')
  const [error, setError] = useState('')
  const formRef = useRef(null)
  const saving = useRef(false)
  const path = '/api/consultations/' + row.id + '/online-report'
  const original = draft?.content
  const originalZone = original?.zones?.[0]
  useImperativeHandle(editorHandle, () => ({ dirty, busy, saveDraft: () => save(false) }))
  async function save(send) {
    if (saving.current || !formRef.current) return false
    saving.current = true
    const fields = Object.fromEntries(new FormData(formRef.current))
    const source = fields.verification
    const content = {
      ...original, farmName: detail.request.farm, address: row.farmLocation || detail.request.farm,
      areaUnit: 'ha', verification: source, crop: detail.request.requestedCrop,
      description: fields.farmCondition, monitoringNeeds: fields.monitoring, draftEditor: null,
      zones: [{ ...originalZone, key: saved?.content?.zones[0]?.key ?? crypto.randomUUID(),
        name: detail.request.zone, crop: detail.request.requestedCrop, power: fields.power,
        powerNotes: fields.powerNotes, terrain: fields.terrain, growth: fields.growth,
        description: fields.zoneCondition, cropCondition: fields.cropCondition, notes: fields.notes,
        verification: source, monitoring: [], deviceRecommendations: [] }],
    }
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const next = await api.request(path + '/draft', { method: 'PUT', retry: false, toast: false,
        body: { expectedVersion: saved?.version ?? 0, expectedProcessingVersion: processingVersion, content } })
      setSaved(next)
      setDirty(false)
      if (send) {
        await api.request(path + '/submit', { method: 'POST', retry: false, toast: false,
          body: { expectedVersion: next.version, expectedProcessingVersion: processingVersion } })
        onSubmitted()
      } else setNotice('Đã lưu bản nháp.')
      return true
    } catch (e) {
      setError(e.message)
      return false
    } finally {
      saving.current = false
      setBusy(false)
    }
  }
  return <SectionCard title="Khảo sát chuyển đổi cây trồng">
    <p>{detail.request.farm} · {detail.request.zone} · {detail.request.previousCrop} → {detail.request.requestedCrop}</p>
    <Boundaries detail={detail} />
    <form className="management-form" ref={formRef} onSubmit={event => {
      event.preventDefault()
      void save(event.nativeEvent.submitter?.value === 'send')
    }} onChange={() => setDirty(true)}>
      <div className="farm-detail-grid">
        <label>Nguồn thông tin<select name="verification" defaultValue={original?.verification ?? 'CUSTOMER'}>
          <option value="CUSTOMER">Khách hàng cung cấp</option>
          <option value="ESTIMATED">Dự kiến</option>
          <option value="UNVERIFIED">Chưa xác minh</option>
          {channel === 'ON_SITE' && <option value="ON_SITE_OBSERVED">Quan sát tại vườn</option>}
        </select></label>
        <label>Tình trạng trang trại<textarea name="farmCondition" required defaultValue={original?.description} /></label>
        <label>Nhu cầu giám sát<textarea name="monitoring" required defaultValue={original?.monitoringNeeds} /></label>
        <label>Giai đoạn cây trồng mới<input name="growth" required defaultValue={originalZone?.growth} /></label>
        <label>Mô tả khu vực<textarea name="zoneCondition" required defaultValue={originalZone?.description} /></label>
        <label>Tình trạng canh tác<textarea name="cropCondition" required defaultValue={originalZone?.cropCondition} /></label>
        <label>Nguồn điện<select name="power" defaultValue={originalZone?.power ?? 'UNKNOWN'}>
          <option value="UNKNOWN">Chưa ghi nhận</option><option value="GRID">Có điện lưới</option><option value="NO_GRID">Không có điện lưới</option>
        </select></label>
        <label>Ghi chú nguồn điện<input name="powerNotes" defaultValue={originalZone?.powerNotes} /></label>
        <label>Địa hình<input name="terrain" defaultValue={originalZone?.terrain} /></label>
        <label>Ghi chú kỹ thuật<textarea name="notes" required defaultValue={originalZone?.notes} /></label>
      </div>
      {notice && <p role="status">{notice}</p>}
      {error && <p role="alert">{error}</p>}
      <div>
        <button type="submit" className="app-ui-button" value="draft" formNoValidate disabled={busy}>Lưu bản nháp</button>{' '}
        <button type="submit" className="app-ui-button app-ui-button--primary" value="send" disabled={busy || !canSubmit}>Gửi quản trị viên duyệt</button>
      </div>
    </form>
  </SectionCard>
}
