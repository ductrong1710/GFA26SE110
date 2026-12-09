import { useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import ApiState from '../../../shared/components/ApiState'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { root } from '../constants/electronicRental.js'

const termsFields = {
  company: 'Tên doanh nghiệp', address: 'Địa chỉ', taxId: 'Mã số thuế',
  representative: 'Người đại diện', contact: 'Thông tin liên hệ', terms: 'Điều khoản hợp đồng đã được phê duyệt',
}

export function TermsDialog({ close }) {
  const query = useApiQuery(root + '/terms', signal => api.request(root + '/terms', { signal }))
  const [edits, setEdits] = useState({})
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const fields = Object.fromEntries(Object.keys(termsFields).map(key => [key, edits[key] ?? query.data?.[key] ?? '']))
  async function save(event) {
    event.preventDefault()
    setBusy(true); setError(''); setCancelError('')
    try {
      await api.request(root + '/terms', { method: 'POST', body: fields })
      close()
    } catch (err) { setError(err.message) } finally { setBusy(false) }
  }
  return <ManagementDialog title="Cấu hình hợp đồng" onClose={close} closeLabel="Đóng" closeDisabled={busy}>
    <ApiState vietnamese {...query} />
    <form className="management-form" onSubmit={save}>
      <p>{query.data?.id ? 'Phiên bản hiện hành: ' + query.data.id : 'Chưa có cấu hình.'} Mỗi lượt lưu tạo một phiên bản mới.</p>
      {Object.entries(termsFields).map(([key, label]) => {
        const props = { required: true, value: fields[key], maxLength: key === 'terms' ? 32000 : 300,
          onChange: event => setEdits({ ...edits, [key]: event.target.value }) }
        return <label key={key}>{label}{key === 'terms' ? <textarea rows={9} {...props} /> : <input {...props} />}</label>
      })}
      {error && <p role="alert">{error}</p>}
      <button type="submit" disabled={busy || query.loading || Boolean(query.error)}>Lưu phiên bản điều khoản</button>
    </form>
  </ManagementDialog>
}
