import { useRef, useState } from 'react'
import { api } from '../../../shared/api'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import { measurementsText } from '../../inventory/utils/inventoryCatalog'

const endpoint = '/api/admin/public-devices'
const formatRent = digits => digits.replace(/\B(?=(\d{3})+(?!\d))/g, '.')

function RentInput({ value, onChange, disabled }) {
  const formatted = formatRent(value)

  function update(input, next, caret, rejected = false) {
    const digits = next.replace(/\D/g, '')
    const amount = digits.replace(/^0+(?=\d)/, '')
    const retainValue = rejected || amount.length > 16
    const display = retainValue ? formatted : formatRent(amount)
    const digitOffset = next.slice(0, caret).replace(/\D/g, '').length
    let remaining = Math.max(0, digitOffset - (retainValue ? 0 : digits.length - amount.length))
    let position = 0
    while (remaining && position < display.length) {
      if (display[position++] !== '.') remaining--
    }
    input.value = display
    input.setSelectionRange(position, position)
    if (!retainValue) onChange(amount)
  }

  return <span className="device-publish-rent">
    <input name="rent" type="text" inputMode="numeric" placeholder="Nhập giá thuê" required
      pattern="[1-9][0-9]{0,2}(?:\.[0-9]{3})*" title="Nhập giá thuê là số nguyên dương"
      disabled={disabled} value={formatted} onChange={event => {
        const input = event.currentTarget
        const inserted = event.nativeEvent.data
        update(input, input.value, input.selectionStart,
          /[^0-9.]/.test(input.value) || (inserted != null && /\D/.test(inserted)))
      }} onPaste={event => {
        event.preventDefault()
        const text = event.clipboardData.getData('text').trim().replace(/\s*VNĐ$/i, '')
        if (!/^(?:\d+|\d{1,3}(?:\.\d{3})+)$/.test(text)) return
        const input = event.currentTarget
        const start = input.selectionStart
        const pasted = text.replaceAll('.', '')
        update(input, formatted.slice(0, start) + pasted + formatted.slice(input.selectionEnd), start + pasted.length)
      }} onKeyDown={event => {
        const input = event.currentTarget
        const { selectionStart: start, selectionEnd: end } = input
        if (start !== end || event.ctrlKey || event.altKey || event.metaKey) return
        if (event.key === 'Backspace' && formatted[start - 1] === '.') input.setSelectionRange(start - 2, start)
        if (event.key === 'Delete' && formatted[start] === '.') input.setSelectionRange(start, start + 2)
      }} />
    <span aria-hidden="true">VNĐ</span>
  </span>
}

export default function DevicePublicationDialog({ product, mode, onSaved, onClose }) {
  const publish = mode === 'publish'
  const hide = mode === 'hide'
  const [rent, setRent] = useState(String(product.estimatedMonthlyRentVnd ?? ''))
  const [description, setDescription] = useState(product.publicDescription ?? '')
  const [confirmed, setConfirmed] = useState(false)
  const [images, setImages] = useState([])
  const [reading, setReading] = useState(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const pending = useRef(false)
  const close = () => { if (!pending.current && !reading) onClose() }
  const measurements = measurementsText(product.measurementsJson)
  const needsMeasurements = !['UAV', 'UAV_GATEWAY', 'SENSOR_GATEWAY'].includes(product.deploymentRole)
  const missing = [!product.technicalSpecifications?.trim() && 'thông số kỹ thuật',
    needsMeasurements && measurements === '—' && 'chức năng đo'].filter(Boolean).join(' và ')
  const canPublish = confirmed && !missing && product.availableQuantity > 0 && (product.hasImage || images.length > 0)
  const action = hide ? 'Ẩn sản phẩm' : publish ? 'Lưu và công khai' : product.published ? 'Lưu thay đổi' : 'Lưu bản nháp'

  async function save(event) {
    event.preventDefault()
    if (pending.current || reading || (publish && !canPublish)) return
    if (!hide && !description.trim()) return setError('Nhập mô tả giới thiệu sản phẩm.')
    if (!hide && (!Number.isSafeInteger(Number(rent)) || Number(rent) <= 0)) return setError('Nhập giá thuê nguyên dương tối đa 9.007.199.254.740.991 đồng.')
    pending.current = true
    setSaving(true)
    setError('')
    const id = product.publicContentId
    const path = id ? endpoint + '/' + id : endpoint
    const expectedRevision = product.revision
    try {
      const saved = await api.request(hide ? path + '/unpublish' : path, {
        method: hide || !id ? 'POST' : 'PUT', retry: false, toast: false,
        body: hide ? { expectedRevision } : {
          kind: 'DEVICE', title: product.title, inventoryDeviceTypeId: product.id, expectedRevision,
          body: description.trim(), estimatedMonthlyRentVnd: Number(rent),
          ...(publish ? { publishOnSave: true, confirmSpecifications: confirmed,
            technicalSpecifications: product.technicalSpecifications, image: images[0] ?? null } : {}),
        },
      })
      onSaved(saved)
    } catch (cause) {
      setError(cause.message || 'Chưa lưu được sản phẩm. Vui lòng thử lại.')
    } finally {
      pending.current = false
      setSaving(false)
    }
  }

  return <ManagementDialog className="device-publication-dialog" closeDisabled={saving || reading}
    title={hide ? 'Ẩn sản phẩm khỏi trang chủ?' : publish ? 'Công khai sản phẩm cho thuê' : 'Chỉnh sửa thông tin cho thuê'} onClose={close}>
    <form id="device-publication-form" className="management-form device-publish-body" onSubmit={save}>
      <div className="device-publish-summary">
        <div className="device-publish-identity">
          {product.hasImage && <span className="device-publish-image"><CatalogProductImage inventory product={product} /></span>}
          <div><strong>{product.title}</strong><small>SKU · {product.sku}</small><small>{measurements}</small></div>
        </div>
        <strong>{product.availableQuantity} khả dụng</strong>
      </div>
      {hide ? <p>Giá thuê, mô tả và lịch sử giá sẽ được giữ lại. Thiết bị trong kho và hợp đồng đang hoạt động không thay đổi.</p> : <>
        {product.technicalSpecifications && <div><strong>Thông số kỹ thuật</strong>
          <p className="inventory-specifications-text">{product.technicalSpecifications}</p></div>}
        {publish && !product.hasImage && <fieldset disabled={saving}>
          <legend>Ảnh dùng chung cho SKU (bắt buộc khi công khai)</legend>
          <EvidenceImages vietnamese inventoryPhoto images={images} maxImages={1} onChange={setImages} onBusyChange={setReading} />
        </fieldset>}
        <label>Giá thuê mỗi thiết bị/tháng (VNĐ)<RentInput value={rent} onChange={setRent} disabled={saving} /></label>
        <label>Mô tả giới thiệu sản phẩm<textarea name="body" rows={4} required maxLength={4000}
          disabled={saving} value={description} onChange={event => setDescription(event.target.value)} /></label>
        {publish && missing && <p role="alert">Chọn Chỉnh sửa trong kho để bổ sung {missing} trước khi công khai.</p>}
        {publish && product.availableQuantity < 1 && <p role="alert">Cần ít nhất một thiết bị khả dụng để công khai.</p>}
        {publish && !missing && <label className="management-check">
          <input type="checkbox" checked={confirmed} disabled={saving} onChange={event => setConfirmed(event.target.checked)} />
          Đã đối chiếu thông số với tài liệu kỹ thuật của nhà cung cấp.
        </label>}
        {!publish && <p>{product.published ? 'Thay đổi sẽ hiển thị trên trang chủ ngay khi lưu.' : 'Bản nháp chưa hiển thị trên trang chủ.'}</p>}
      </>}
      {error && <p role="alert">{error}</p>}
    </form>
    <footer>
      <button className="app-ui-button" type="button" disabled={saving || reading} onClick={close}>Hủy</button>
      <button className="app-ui-button app-ui-button--primary" form="device-publication-form" type="submit"
        disabled={saving || reading || (publish && !canPublish)}>{saving ? 'Đang lưu…' : action}</button>
    </footer>
  </ManagementDialog>
}
