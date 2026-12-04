import { useId, useRef, useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { showToast } from '../../utils/toast'
import GoogleMapLinkInput, { OpenGoogleMaps } from '../../components/app/GoogleMapLinkInput'
import ManagementDialog from '../../components/app/ManagementDialog'
import Icon from '../../components/Icon'
import { DataTable, SectionCard } from '../../components/app/ui'
import '../../styles/management.css'

const endpoint = '/api/site-visit-offices'

function OfficeForm({ office, onSaved, onCancel, onPendingChange }) {
  const [name, setName] = useState(office?.label ?? '')
  const [mapsUrl, setMapsUrl] = useState(office?.mapsUrl ?? '')
  const [errors, setErrors] = useState({})
  const [pending, setPending] = useState(false)
  const submitting = useRef(false)
  const nameErrorId = useId()
  const editing = Boolean(office)

  async function save(event) {
    event.preventDefault()
    if (submitting.current) return
    const body = { name: name.trim(), mapsUrl: mapsUrl.trim() }
    const nextErrors = {}
    if (!body.name) nextErrors.name = 'Nhập tên trụ sở.'
    if (!body.mapsUrl) nextErrors.mapsUrl = 'Nhập link Google Maps của trụ sở.'
    setErrors(nextErrors)
    if (Object.keys(nextErrors).length) return
    submitting.current = true
    setPending(true)
    onPendingChange?.(true)
    try {
      const saved = await api.request(editing ? endpoint + '/' + office.id : endpoint, {
        method: editing ? 'PUT' : 'POST', retry: false, toast: false, body,
      })
      setName('')
      setMapsUrl('')
      onSaved(saved)
      showToast('success', editing ? 'Cập nhật trụ sở thành công' : 'Thêm trụ sở thành công', { autoClose: 4000 })
    } catch (err) {
      setErrors({ mapsUrl: err.message })
    } finally {
      submitting.current = false
      setPending(false)
      onPendingChange?.(false)
    }
  }

  return <form className="management-form office-form" noValidate onSubmit={save} aria-busy={pending}>
    <div>
      <label>Tên trụ sở *<input required maxLength={120} value={name} disabled={pending}
        aria-invalid={Boolean(errors.name)} aria-describedby={errors.name ? nameErrorId : undefined}
        onChange={event => { setName(event.target.value); setErrors(previous => ({ ...previous, name: undefined })) }} /></label>
      {errors.name && <p className="office-field-error" id={nameErrorId} role="alert">{errors.name}</p>}
    </div>
    <GoogleMapLinkInput label="Link Google Maps của trụ sở" office value={mapsUrl} error={errors.mapsUrl}
      disabled={pending} onChange={value => { setMapsUrl(value); setErrors(previous => ({ ...previous, mapsUrl: undefined })) }} />
    <div className="office-form-actions">
      {editing && <button type="button" className="app-ui-button" onClick={onCancel} disabled={pending}>Hủy</button>}
      <button type="submit" className="app-ui-button app-ui-button--primary" disabled={pending}>
        {pending && <span className="office-spinner" aria-hidden="true" />}
        {editing ? 'Lưu thay đổi' : 'Thêm trụ sở'}
      </button>
    </div>
  </form>
}

export default function SiteVisitOfficesPage() {
  const [editing, setEditing] = useState(null)
  const [editingPending, setEditingPending] = useState(false)
  const query = useApiQuery('site-visit-offices', signal => api.request(endpoint, { signal }))
  const rows = query.data ?? []

  function updateList(saved) {
    if (!query.data || !saved?.code) {
      query.reload()
      return
    }
    query.replaceData(previous => [...(previous ?? []).filter(row => row.code !== saved.code), saved]
      .sort((left, right) => left.label.localeCompare(right.label, 'vi') || left.id - right.id))
  }

  return <div className="office-page">
    <SectionCard className="office-card" title={<span className="office-heading"><Icon name="map" size={19} />Quản lý trụ sở</span>}
      description="Khai báo các điểm xuất phát cho chuyến tư vấn tại vườn.">
      <h3>Thêm trụ sở</h3>
      <OfficeForm onSaved={updateList} />
    </SectionCard>
    <SectionCard className="office-card" title="Danh sách trụ sở" description="Quản lý thông tin các trụ sở đã khai báo."
      actions={query.data && <span>{rows.length} trụ sở</span>}>
      <DataTable vietnamese caption="Danh sách trụ sở" rowKey="code" rows={rows} loading={query.loading} clientPageSize={10}
        error={query.error?.message} errorAction={<button type="button" className="app-ui-button" onClick={query.reload}>Thử lại</button>}
        columns={[
          { key: 'label', header: 'Tên trụ sở' },
          { key: 'mapsUrl', header: 'Vị trí', render: url => <OpenGoogleMaps href={url} /> },
          { key: 'id', header: 'Thao tác', align: 'end', render: (_, row) =>
            <button type="button" className="app-ui-button office-edit" onClick={() => setEditing(row)}><Icon name="pencil" size={15} />Chỉnh sửa</button> },
        ]} />
    </SectionCard>
    {editing && <ManagementDialog title="Chỉnh sửa trụ sở" description="Cập nhật thông tin và vị trí trụ sở."
      closeLabel="Đóng chỉnh sửa" closeDisabled={editingPending} onClose={() => { if (!editingPending) setEditing(null) }}>
      <OfficeForm office={editing} onPendingChange={setEditingPending} onCancel={() => setEditing(null)}
        onSaved={saved => { updateList(saved); setEditing(null) }} />
    </ManagementDialog>}
  </div>
}
