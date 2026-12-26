import { useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { api } from '../../../shared/api'
import { root } from '../utils/inventoryCatalog'

export default function InventoryActionDialog({ item, kind, device, onClose, onSaved }) {
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const close = () => { if (!saving) onClose() }
  const identity = <strong>{item.title} · {item.sku}</strong>
  if (kind === 'published') return <ManagementDialog title="Thiết bị đang công khai" onClose={close}>
    <div className="management-form">
      {identity}
      <p>Hãy tắt công tắc <strong>Công khai</strong> tại dòng thiết bị trong Tồn kho thiết bị trước khi chỉnh sửa hoặc xóa.</p>
    </div>
    <footer><button className="app-ui-button app-ui-button--primary" onClick={close}>Đã hiểu</button></footer>
  </ManagementDialog>

  const deleting = kind === 'delete'
  async function submit(event) {
    event.preventDefault()
    if (saving) return
    const fields = new FormData(event.currentTarget)
    setSaving(true)
    setError('')
    try {
      if (deleting) {
        await api.request(root + '/products/' + item.id, { method: 'DELETE', retry: false, toast: false })
      } else {
        await api.put(root + '/devices/' + device.id, { supplier: fields.get('supplier'), note: fields.get('note') })
      }
      onSaved()
    } catch (err) {
      setError(err.message)
      setSaving(false)
    }
  }
  return <ManagementDialog title={deleting ? 'Xác nhận xóa khỏi kho' : 'Chỉnh sửa chi tiết thiết bị'}
    closeDisabled={saving} onClose={close}>
    <form id="inventory-action" className="management-form" onSubmit={submit}>
      {identity}
      {deleting ? <p>Bạn muốn xóa SKU này và ngừng sử dụng toàn bộ {item.total} thiết bị thuộc SKU?
        Lịch sử kho vẫn được giữ lại. Mã SKU và số sê-ri sẽ không thể dùng lại.</p> : <>
        <p>Số sê-ri <strong>{device.deviceCode}</strong> · Lô {device.batchCode || '—'}</p>
        <label>Nhà cung cấp<input name="supplier" maxLength={200} defaultValue={device.supplier ?? ''} disabled={saving} /></label>
        <label>Ghi chú<textarea name="note" maxLength={1000} rows={4} defaultValue={device.note ?? ''} disabled={saving} /></label>
      </>}
      {error && <p role="alert" className="management-error">{error}</p>}
    </form>
    <footer>
      <button className="app-ui-button" type="button" onClick={close} disabled={saving}>Hủy</button>
      <button className={'app-ui-button app-ui-button--' + (deleting ? 'danger' : 'primary')} type="submit"
        form="inventory-action" disabled={saving}>{saving ? 'Đang xử lý…' : deleting ? 'Xác nhận xóa' : 'Lưu thay đổi'}</button>
    </footer>
  </ManagementDialog>
}
