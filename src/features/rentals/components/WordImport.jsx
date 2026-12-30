import { useRef, useState } from 'react'
import { Alert, Button, Drawer, Input } from 'antd'
import { api } from '../../../shared/api'
import { rentalTermsEndpoint } from '../constants/rentalContractSettings'

const labels = {
  company: 'Tên doanh nghiệp', address: 'Địa chỉ', taxId: 'Mã số thuế',
  representative: 'Người đại diện', contact: 'Liên hệ', rateBps: 'Tỷ lệ đặt cọc', terms: 'Điều khoản',
}

export default function WordImport({ current, onPublished, renderDetails }) {
  const picker = useRef(null)
  const [file, setFile] = useState(null)
  const [preview, setPreview] = useState(null)
  const [reason, setReason] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const rateChanged = preview?.changedFields.includes('rateBps')
  const disabled = !preview?.hasChanges || (rateChanged && !reason.trim())

  async function submit(selected, publish = false) {
    setBusy(true)
    setError('')
    const body = new FormData()
    body.append('file', selected)
    if (publish) {
      body.append('sourceSha256', preview.sourceSha256)
      body.append('expectedTermsVersionId', preview.currentTermsVersionId)
      body.append('expectedDepositPolicyVersionId', preview.currentDepositPolicyVersionId)
      if (rateChanged) body.append('changeReason', reason.trim())
    } else {
      setFile(selected)
      setPreview(null)
      setReason('')
    }
    try {
      const result = await api.request(rentalTermsEndpoint + '/import/' + (publish ? 'publish' : 'preview'),
        { method: 'POST', body, toast: false })
      if (publish) {
        setFile(null)
        setPreview(null)
        onPublished(result)
      } else setPreview(result)
    } catch (e) {
      if (e.status === 409) setPreview(null)
      setError(e.status === 413 ? 'Tệp Word vượt quá 2 MB.' : e.message || 'Không thể xử lý tệp Word.')
    } finally {
      setBusy(false)
    }
  }

  return <>
    <input type="file" hidden ref={picker} accept=".docx" aria-label="Chọn tệp Word" onChange={event => {
      const selected = event.target.files?.[0]
      event.target.value = ''
      if (selected) submit(selected)
    }} />
    <Button type="primary" disabled={busy} onClick={() => picker.current.click()}>Nhập Word</Button>
    <Drawer open={Boolean(file)} size="large" title="Xem trước mẫu hợp đồng"
      onClose={() => { if (!busy) setFile(null) }} closable={!busy}
      footer={<div className="sf-preview-actions">
        <Button disabled={busy} onClick={() => picker.current.click()}>Chọn tệp khác</Button>
        {!preview && error && <Button disabled={busy} onClick={() => submit(file)}>Xem trước lại</Button>}
        <Button type="primary" disabled={disabled || busy} onClick={() => submit(file, true)}>
          {busy && preview ? 'Đang phát hành…' : 'Xác nhận phát hành'}
        </Button>
      </div>}>
      <div className="app-ui rental-contract-settings" data-ui>
        <strong className="sf-filename">{file?.name}</strong>
        {busy && !preview && <span role="status">Đang kiểm tra tệp Word…</span>}
        {error && <Alert type="error" showIcon title={error} />}
        {preview && <>
          <Alert type={preview.hasChanges ? 'info' : 'success'} showIcon
            title={preview.hasChanges ? 'Thay đổi · ' + preview.changedFields.map(key => labels[key]).join(', ')
              : 'Không có thay đổi so với mẫu hiện hành.'}
            description={preview.articleCount + ' Điều · ' + (preview.content.nonPaymentForfeiture
              ? 'Đã nhận diện quy định giữ cọc.' : 'Chưa nhận diện quy định giữ cọc.')} />
          {rateChanged && <label className="sf-reason">Lý do thay đổi tỷ lệ đặt cọc (bắt buộc)
            <Input.TextArea value={reason} disabled={busy} maxLength={500} rows={2} showCount
              onChange={e => setReason(e.target.value)} />
          </label>}
          {renderDetails(preview.content, preview.changedFields, current?.id === preview.currentTermsVersionId ? current : null)}
        </>}
      </div>
    </Drawer>
  </>
}
