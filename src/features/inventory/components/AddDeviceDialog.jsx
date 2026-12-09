import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { showToast } from '../../../shared/utils/toast'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import { root, measurementsText } from '../utils/inventoryCatalog.js'

export function AddDeviceDialog({ product, onClose, onSaved }) {
  const serialRef = useRef(null)
  const pending = useRef(false)
  const [busy, setBusy] = useState(false)
  const [errors, setErrors] = useState({})
  const now = new Date()
  const today = [now.getFullYear(), now.getMonth() + 1, now.getDate()].map(value => String(value).padStart(2, '0')).join('-')
  const fields = [
    { name: 'deviceCode', label: 'Mã số sê-ri', maxLength: 120, required: true },
    { name: 'purchasePrice', label: 'Giá nhập (VNĐ)', type: 'number', min: 0, step: 1 },
    { name: 'batchCode', label: 'Mã lô', maxLength: 120 },
    { name: 'importDate', label: 'Ngày nhập', type: 'date', max: today, defaultValue: today },
    { name: 'supplier', label: 'Nhà cung cấp', maxLength: 200, wide: true },
    { name: 'note', label: 'Ghi chú', maxLength: 1000, wide: true },
  ]

  async function submit(event) {
    event.preventDefault()
    if (pending.current) return
    const form = event.currentTarget
    const values = new FormData(form)
    const deviceCode = values.get('deviceCode')
    const nextErrors = {}
    for (const { name } of fields) {
      const input = form.elements.namedItem(name)
      if (!input.validity.valid) nextErrors[name] = input.validationMessage
    }
    if (!deviceCode.trim()) nextErrors.deviceCode = 'Vui lòng nhập mã số sê-ri.'
    else if (deviceCode !== deviceCode.trim() || /[\u0000-\u001f\u007f]/.test(deviceCode))
      nextErrors.deviceCode = 'Mã số sê-ri không được có khoảng trắng ở đầu, cuối hoặc ký tự điều khiển.'
    setErrors(nextErrors)
    if (Object.keys(nextErrors).length) {
      form.elements.namedItem(Object.keys(nextErrors)[0]).focus()
      return
    }
    pending.current = true
    setBusy(true)
    const price = values.get('purchasePrice')
    try {
      await api.request(root + '/imports', { method: 'POST', toast: false, body: {
        newType: false,
        entries: [{ sku: product.sku, deviceCode, purchasePrice: price === '' ? null : Number(price),
          batchCode: values.get('batchCode') || null, supplier: values.get('supplier') || null,
          importDate: values.get('importDate') || null, note: values.get('note') || null }],
      } })
      showToast('success', 'Đã nhập thêm thiết bị vào kho.')
      onSaved()
    } catch (cause) {
      const detail = cause.errors?.find(error => error.message)
      let message = detail?.message ?? cause.message
      if (cause.status === 400 && !detail && (cause.cause ?? cause.message) === 'Validation failed.') {
        const matches = await api.request(root + '/history', {
          query: { search: deviceCode, pageSize: 100 }, toast: false,
        }).catch(() => null)
        message = matches?.items.some(item => item.deviceCode === deviceCode)
          ? 'Mã thiết bị đã có trong kho.'
          : 'Thông tin nhập kho không hợp lệ. Vui lòng kiểm tra mã số sê-ri, giá và ngày nhập.'
      }
      setErrors(/mã thiết bị.*(đã có|trùng)/i.test(message ?? '') ? { deviceCode: message } :
        { form: message || 'Không thể nhập thiết bị. Vui lòng thử lại.' })
    } finally {
      pending.current = false
      setBusy(false)
    }
  }

  return <ManagementDialog className="inventory-add-device" title="Nhập thêm thiết bị"
    description="Thêm một thiết bị vật lý vào kho" initialFocusRef={serialRef}
    closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!pending.current) onClose() }}>
    <form className="inventory-add-device-form" onSubmit={submit} noValidate>
      <div className="inventory-add-device-body management-form">
        <div className="inventory-add-device-summary">
          <div className="inventory-add-device-photo"><CatalogProductImage inventory product={product} /></div>
          <div><strong>{product.title}</strong><p>SKU {product.sku}</p><p>{measurementsText(product.measurementsJson)}</p></div>
          <p className="inventory-add-device-stock">Khả dụng <strong>{product.availableQuantity}</strong></p>
        </div>
        <div className="inventory-add-device-fields">
          {fields.map(({ name, label, wide, required, ...props }) => {
            const error = errors[name]
            const input = { ...props, name, required, disabled: busy, 'aria-invalid': error ? true : undefined,
              'aria-describedby': error ? 'inventory-add-error-' + name : undefined,
              onChange: () => setErrors(previous => ({ ...previous, [name]: undefined, form: undefined })) }
            return <label key={name} className={wide ? 'inventory-add-device-wide' : undefined}>
              <span>{label}{required && <span aria-hidden="true"> *</span>}</span>
              {name === 'note' ? <textarea {...input} rows={2} /> : <input {...input} ref={name === 'deviceCode' ? serialRef : undefined} />}
              {error && <small id={'inventory-add-error-' + name} role="alert">{error}</small>}
            </label>
          })}
        </div>
        <p className="inventory-add-device-note">Mỗi lần nhập thủ công chỉ thêm 1 thiết bị vào kho.</p>
        {errors.form && <p role="alert">{errors.form}</p>}
      </div>
      <footer>
        <span>Số lượng nhập: <strong>1 thiết bị</strong></span>
        <div className="inventory-add-device-actions">
          <button type="button" className="app-ui-button" disabled={busy} onClick={onClose}>Hủy</button>
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy}>{busy ? 'Đang nhập…' : 'Xác nhận nhập kho'}</button>
        </div>
      </footer>
    </form>
  </ManagementDialog>
}
