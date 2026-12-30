import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import ApiState from '../../../shared/components/ApiState'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { DataTable, SectionCard, TablePagination } from '../../../shared/ui'
import { displayVietnameseTime as displayTime } from '../../../shared/utils/display'

const emptyZone = () => ({ name: '', crop: '', cropAgeDays: '', symptoms: '', installationLocation: '' })
const emptySurvey = () => ({ expectedRevision: 0, farmName: '', farmLocation: '', farmArea: '', monitoringNeeds: '', notes: '', zones: [emptyZone()], images: [] })

function SurveyZoneSummary({ zone }) {
  const lines = zone.symptoms?.split(/\r?\n/).filter(line => line.trim()) ?? []
  // Report snapshots prefix installation details with the zone name. Manual surveys store free text.
  const fromReport = zone.installationLocation === zone.name || zone.installationLocation?.startsWith(zone.name + ' · ')
  const observations = fromReport && lines.length === 2
    ? [['Tình trạng cây trồng', lines[0]], ['Ghi chú kỹ thuật', lines[1]]]
    : [['Ghi nhận về cây trồng', zone.symptoms || 'Chưa ghi nhận']]
  return <li>
    <h4>{zone.name}</h4>
    <dl>
      <div><dt>Cây trồng</dt><dd>{zone.crop || 'Chưa ghi nhận'}</dd></div>
      <div><dt>Tuổi cây</dt><dd>{zone.cropAgeDays == null ? 'Chưa rõ' : zone.cropAgeDays + ' ngày'}</dd></div>
      {observations.map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}
    </dl>
  </li>
}

export default function SurveyPanel({ consultationId, editable, onSaved, farmZones = [] }) {
  const [page, setPage] = useState(1)
  const [draft, setDraft] = useState(null)
  const triggerRef = useRef(null)
  const [selected, setSelected] = useState(null)
  const [pending, setPending] = useState(false)
  const [readingImages, setReadingImages] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const path = `/api/consultations/${consultationId}/surveys`
  const query = useApiQuery(`surveys:${consultationId}:${page}`, signal => api.request(path, { query: { page }, signal }))
  async function open(id, edit = false) {
    setPending(true); setError(''); setNotice('')
    try {
      const row = await api.request(`${path}/${id}`)
      if (edit) {
        setSelected(null)
        setDraft({ ...row, expectedRevision: row.revision, farmArea: row.farmArea ?? '', notes: row.notes ?? '',
          zones: row.zones.map(zone => ({ ...zone, crop: zone.crop ?? '', cropAgeDays: zone.cropAgeDays ?? '', symptoms: zone.symptoms ?? '' })) })
      } else { setSelected(row); setDraft(null) }
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  async function save(event) {
    event.preventDefault(); if (pending || readingImages) return
    setPending(true); setError(''); setNotice('')
    try {
      const saved = await api.request(path, { method: 'POST', toastMessage: 'Đã lưu khảo sát nông trại.', body: {
        expectedRevision: draft.expectedRevision, farmName: draft.farmName, farmLocation: draft.farmLocation,
        farmArea: draft.farmArea === '' ? null : Number(draft.farmArea), monitoringNeeds: draft.monitoringNeeds, notes: draft.notes || null,
        images: draft.images ?? [],
        zones: draft.zones.map(zone => ({ name: zone.name, crop: zone.crop || null, cropAgeDays: zone.cropAgeDays === '' ? null : Number(zone.cropAgeDays),
          symptoms: zone.symptoms || null, installationLocation: zone.installationLocation })),
      } })
      setSelected(saved); setDraft(null); setPage(1); query.reload(); setNotice(`Đã lưu bản khảo sát số ${saved.revision}.`)
      onSaved?.()
    } catch (err) { setError(err.message) } finally { setPending(false) }
  }
  const field = name => ({ value: draft[name], onChange: event => setDraft({ ...draft, [name]: event.target.value }) })
  const zoneField = (index, name) => ({ value: draft.zones[index][name], onChange: event => setDraft({ ...draft,
    zones: draft.zones.map((zone, i) => i === index ? { ...zone, [name]: event.target.value } : zone) }) })
  const surveyedNames = new Set(selected?.zones.map(zone => zone.name.trim().toLowerCase()))
  const otherZones = selected ? farmZones.filter(zone => !surveyedNames.has(zone.name.trim().toLowerCase())) : []
  const detail = selected && <section className="survey-snapshot" aria-label="Chi tiết khảo sát">
    {editable && <header>
      <h3>Phiên bản {selected.revision}: {selected.farmName}</h3>
      <button type="button" className="app-ui-button" onClick={() => setSelected(null)}>Thu gọn</button>
    </header>}
    <dl>
      <div><dt>Vị trí</dt><dd>{/^https?:\/\//i.test(selected.farmLocation)
        ? <a href={selected.farmLocation} target="_blank" rel="noreferrer">Xem vị trí ↗</a>
        : selected.farmLocation || 'Chưa ghi nhận'}</dd></div>
      <div><dt>Diện tích</dt><dd>{selected.farmArea == null ? 'Chưa rõ' : selected.farmArea + ' ha'}</dd></div>
      <div><dt>Nhu cầu theo dõi</dt><dd>{selected.monitoringNeeds}</dd></div>
      <div><dt>Mô tả và ghi chú nông trại</dt><dd>{selected.notes || 'Chưa ghi nhận'}</dd></div>
    </dl>
    <h3>Khu vực trong phiên bản này ({selected.zones.length})</h3>
    {!selected.zones.length && <p>Chưa ghi nhận khu vực trong phiên bản này.</p>}
    <ul className="consultation-survey__zone-list">{selected.zones.map((zone, index) =>
      <SurveyZoneSummary key={zone.id ?? index} zone={zone} />)}</ul>
    {otherZones.length > 0 && <aside className="survey-other-zones">
      <h4>Khu vực hiện tại chưa có tên trong phiên bản này ({otherZones.length})</h4>
      <ul>{otherZones.map(zone => <li key={zone.id}>{zone.name}</li>)}</ul>
    </aside>}
    {selected.images?.length > 0 && <h3>Ảnh khảo sát ({selected.images.length})</h3>}
    <EvidenceImages vietnamese images={selected.images} />
  </section>
  return <SectionCard className="consultation-survey" title="Khảo sát nông trại" description="Các phiên bản khảo sát lưu lại những quan sát trước đó.">
    <ApiState vietnamese {...query} />
    {error && <p role="alert">{error}</p>}{notice && <p role="status">{notice}</p>}
    {editable && !draft && !query.loading && !query.error && page === 1 && <button className="app-ui-button" disabled={pending} onClick={() => {
      const latest = query.data?.items[0]
      if (latest) open(latest.id, true)
      else { setDraft(emptySurvey()); setSelected(null); setError(''); setNotice('') }
    }}>{query.data?.items.length ? 'Chỉnh sửa bản khảo sát mới nhất' : 'Ghi nhận khảo sát'}</button>}
    {draft && <form aria-label="Phiên bản khảo sát" className="management-form" onSubmit={save}>
      <fieldset disabled={pending || readingImages} className="management-form"><legend>Phiên bản {draft.expectedRevision + 1}</legend>
        <section className="consultation-survey__group"><h3>Thông tin nông trại</h3>
        <div className="consultation-form-grid">
        <label>Tên nông trại<input required maxLength={150} {...field('farmName')} /></label>
        <label>Địa điểm nông trại<input required maxLength={500} {...field('farmLocation')} /></label>
        <label>Diện tích nông trại (ha, không bắt buộc)<input type="number" min="0.0001" max="100000000" step="0.0001" {...field('farmArea')} /></label>
        </div></section>
        <section className="consultation-survey__group"><h3>Nhu cầu và minh chứng</h3>
        <div className="consultation-form-grid">
        <label>Nhu cầu giám sát<textarea required maxLength={4000} {...field('monitoringNeeds')} /></label>
        <label>Ghi chú khảo sát (không bắt buộc)<textarea maxLength={4000} {...field('notes')} /></label>
        </div>
        <EvidenceImages vietnamese images={draft.images} onChange={images => setDraft(value => ({ ...value, images }))} onBusyChange={setReadingImages} /></section>
        <section className="consultation-survey__group"><h3>Khu vực khảo sát</h3>
        <div className="consultation-survey__zones">
        {draft.zones.map((zone, index) => <fieldset key={index} className="management-form"><legend>Khu vực {index + 1}</legend><div className="consultation-form-grid">
          <label>Tên khu vực<input required maxLength={150} {...zoneField(index, 'name')} /></label>
          <label>Cây trồng<input maxLength={150} {...zoneField(index, 'crop')} /></label>
          <label>Tuổi cây (ngày, không bắt buộc)<input type="number" min="0" max="36500" step="1" {...zoneField(index, 'cropAgeDays')} /></label>
          <label>Triệu chứng của cây (không bắt buộc)<textarea maxLength={2000} {...zoneField(index, 'symptoms')} /></label>
          </div>{draft.zones.length > 1 && <button type="button" onClick={() => setDraft({ ...draft, zones: draft.zones.filter((_, i) => i !== index) })}>Xóa khu vực {index + 1}</button>}
        </fieldset>)}
        </div><button type="button" className="app-ui-button" disabled={draft.zones.length >= 100} onClick={() => setDraft({ ...draft, zones: [...draft.zones, emptyZone()] })}>Thêm khu vực</button></section>
        <div className="management-row-actions"><button type="submit" className="app-ui-button app-ui-button--primary">Lưu phiên bản khảo sát</button>
          <button type="button" onClick={() => { setDraft(null); setError('') }}>Hủy bản nháp</button></div>
      </fieldset>
    </form>}
    {editable ? detail : selected && <ManagementDialog className="survey-version-dialog"
      title={`Chi tiết khảo sát · Phiên bản ${selected.revision}`}
      description={[selected.farmName, selected.createdAt && displayTime(selected.createdAt)].filter(Boolean).join(' · ')}
      fallbackFocusRef={triggerRef} onClose={() => setSelected(null)}>
      {detail}
    </ManagementDialog>}
    {(!query.error || query.data) && <DataTable vietnamese caption="Các phiên bản khảo sát" loading={query.loading} rows={query.data?.items ?? []} columns={[
      { key: 'revision', header: 'Phiên bản' }, { key: 'farmName', header: 'Nông trại' }, { key: 'createdAt', header: 'Ngày ghi nhận', render: displayTime },
      { key: 'action', header: 'Thao tác', render: (_, row) => <button className="app-ui-button" aria-haspopup={editable ? undefined : "dialog"}
        disabled={pending || readingImages} onClick={event => { triggerRef.current = event.currentTarget; open(row.id) }}>Xem phiên bản {row.revision}</button> },
    ]} footer={(query.data?.pagination?.totalItems ?? 0) > 0 && <TablePagination page={page} totalPages={query.data?.pagination?.totalPages} pageSize={query.data?.pagination?.pageSize} totalItems={query.data?.pagination?.totalItems} onPageChange={setPage} disabled={query.loading} label="Phân trang các phiên bản khảo sát" />} />}
  </SectionCard>
}
