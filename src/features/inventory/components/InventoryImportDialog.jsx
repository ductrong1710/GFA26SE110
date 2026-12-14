import { useRef, useState } from 'react'
import { DataTable } from '../../../shared/ui'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { measurementLabels, useInstallationHardware } from '../../installations/api/installationHardware'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import FirmwareDriverField from './FirmwareDriverField'
import InventoryWorkbookImport from './InventoryWorkbookImport'
import { root, measurementsText } from '../utils/inventoryCatalog.js'
import { HardwareProfileField } from './HardwareProfileField.jsx'

function receiptRequestId() {
  if (crypto.randomUUID) return crypto.randomUUID()
  const bytes = crypto.getRandomValues(new Uint8Array(16))
  bytes[6] = (bytes[6] & 15) | 64
  bytes[8] = (bytes[8] & 63) | 128
  return Array.from(bytes, (byte, index) => ([4, 6, 8, 10].includes(index) ? '-' : '') + byte.toString(16).padStart(2, '0')).join('')
}

export function ImportDialog({ products, productId, locked = false, onClose, onSaved }) {
  const [excelSaved, setExcelSaved] = useState(false)
  const [mode, setMode] = useState(locked || products.some(product => product.sku) ? 'manual' : 'excel')
  const [sku, setSku] = useState(products.find(product => product.id === productId)?.sku ?? '')
  const [productSearch, setProductSearch] = useState('')
  const [newType, setNewType] = useState(!products.some(product => product.sku))
  const [images, setImages] = useState([])
  const [readingImage, setReadingImage] = useState(false)
  const [measurement, setMeasurement] = useState('')
  const [measurements, setMeasurements] = useState([])
  const [driverCode, setDriverCode] = useState('')
  const [firmwareDriverId, setFirmwareDriverId] = useState(0)
  const [sensorBoardCode, setSensorBoardCode] = useState('')
  const hardware = useInstallationHardware(newType && mode === 'manual')
  const drivers = hardware.data?.drivers ?? []
  const boards = hardware.data?.boards ?? []
  const driver = drivers.find(item => item.code === driverCode)
  const categories = useApiQuery('inventory-categories', signal => api.request(root + '/categories', { signal }), newType && mode === 'manual')
  const [manual, setManual] = useState(false)
  const [serialText, setSerialText] = useState('')
  const [quantity, setQuantity] = useState('1')
  const [batch, setBatch] = useState('')
  const [newSku, setNewSku] = useState('')
  const [receiptId, setReceiptId] = useState(null)
  const [uncertain, setUncertain] = useState(false)
  const pending = useRef(false)
  const attempt = useRef(null)
  const receipt = useApiQuery('inventory-result:' + receiptId, signal => api.request(root + '/imports/' + receiptId, { signal }), Boolean(receiptId))
  const serials = serialText.replace(/\r/g, '').replace(/\n$/, '').split('\n')
  const count = manual ? (serialText ? serials.length : 0) : Number(quantity)
  const validCount = Number.isInteger(count) && count >= 1 && count <= 500
  const total = priceValue => BigInt(priceValue).toLocaleString('vi-VN') + ' ₫'
  const [price, setPrice] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const product = products.find(entry => entry.sku === sku)
  async function run(action) {
    if (pending.current) return
    pending.current = true
    setBusy(true); setError('')
    try { await action() }
    catch (cause) { setError(cause.message) }
    finally { pending.current = false; setBusy(false) }
  }
  const send = () => run(async () => {
    try {
      const id = await api.request(root + '/imports', { method: 'POST', body: attempt.current, toast: false })
      if (!Number.isInteger(id) || id < 1) throw new Error('Chưa nhận được mã phiếu.')
      setUncertain(false)
      setReceiptId(id)
    } catch (failure) {
      if (!failure.status || failure.status >= 500 || failure.status === 408) setUncertain(true)
      else if (!uncertain) attempt.current = null
      throw new Error(failure.errors?.find(e => e.message)?.message ?? failure.message)
    }
  })
  const submit = event => {
    event.preventDefault()
    if (pending.current || uncertain) return
    if (manual && !serialText.trim()) return setError('Vui lòng nhập mã số sê-ri.')
    if (!validCount) return setError('Số lượng phải là số nguyên từ 1 đến 500.')
    if (manual && serials.some(v => !v || v !== v.trim() || v.length > 120 || /\p{Cc}/u.test(v)))
      return setError('Kiểm tra dòng trống, khoảng trắng và độ dài từng mã (tối đa 120 ký tự).')
    if (manual && new Set(serials.map(v => v.toUpperCase())).size !== count) return setError('Danh sách có mã thiết bị trùng nhau.')
    if (!manual && !batch.trim()) return setError('Vui lòng nhập mã lô.')
    if (newType && firmwareDriverId && sensorBoardCode) {
      setError('Trình điều khiển phần mềm thiết bị chỉ áp dụng cho cảm biến, không áp dụng cho bộ thu cảm biến.')
      return
    }
    const values = new FormData(event.currentTarget)
    const entry = { sku, purchasePrice: price || null, batchCode: batch || null,
      supplier: values.get('supplier') || null, importDate: values.get('importDate') || null, note: values.get('note') || null }
    if (newType) Object.assign(entry, { sku: newSku, title: values.get('title'),
      categoryId: Number(values.get('categoryId')) || null, deploymentRole: values.get('role') || null,
      measurements: driver?.measurements ?? (sensorBoardCode ? [] : measurements),
      driverCode: driverCode || null, sensorBoardCode: sensorBoardCode || null,
      firmwareDriverId: firmwareDriverId || null, technicalSpecifications: values.get('technicalSpecifications'), image: images[0] })
    attempt.current = { requestId: receiptRequestId(), newType, entries: [entry], quantity: count, ...(manual ? { serials } : {}) }
    send()
  }
  const title = locked ? 'Nhập thêm thiết bị' : 'Nhập kho'
  if (receiptId) return <ManagementDialog title={title} onClose={onSaved} closeLabel="Đóng hộp thoại">
    <div className="management-form">
      <h3>Đã nhập kho · Phiếu #{receiptId}</h3>
      <p>SKU {newType ? newSku : sku}</p>
      {receipt.loading && <p role="status">Đang tải phiếu…</p>}
      {receipt.error && <p role="alert">Chưa tải được chi tiết phiếu. <button type="button" onClick={receipt.reload}>Tải lại phiếu</button></p>}
      {receipt.data && <>
        <p>{receipt.data.quantity} thiết bị · {receipt.data.purchaseTotalVnd == null ? 'Chưa nhập giá' : total(receipt.data.purchaseTotalVnd)}</p>
        <DataTable vietnamese caption="Mã thiết bị đã nhập" clientPageSize={10} rows={receipt.data.devices}
          columns={[{ key: 'deviceCode', header: 'Mã thiết bị' }, { key: 'batchCode', header: 'Mã lô' }]} />
      </>}
      <Link to={'/app/inventory?tab=history&receipt=' + receiptId} onClick={onSaved}>Xem lịch sử nhập</Link>
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={onSaved}>Hoàn tất</button>
    </div>
  </ManagementDialog>
  return <ManagementDialog className="inventory-import-dialog" title={title} closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => {
      if (!pending.current && (!uncertain || window.confirm('Chưa rõ kết quả nhập. Nếu đóng, hãy đối chiếu lịch sử trước khi nhập lại.'))) (excelSaved ? onSaved : onClose)()
    }}>
    {!locked && <div className="content-category-filters" aria-label="Phương thức nhập">
      <button type="button" disabled={busy || uncertain} aria-pressed={mode === 'manual'} onClick={() => { setMode('manual'); setError('') }}>Nhập thủ công</button>
      {!locked && <button type="button" disabled={busy || uncertain} aria-pressed={mode === 'excel'} onClick={() => { setMode('excel'); setError('') }}>Nhập Excel</button>}
    </div>}
    {mode === 'manual' ? <form className="management-form" onSubmit={submit}>
      <fieldset className="management-form" disabled={busy || uncertain}>
        <legend>Thông tin nhập kho</legend>
        {!locked && <label>Loại nhập<select value={newType ? 'new' : 'existing'} onChange={event => setNewType(event.target.value === 'new')}>
          <option value="existing" disabled={!products.some(entry => entry.sku)}>Nhập thêm thiết bị đã có</option>
          <option value="new">Nhập loại thiết bị mới</option>
        </select></label>}
        {newType ? <>
          <div className="inventory-import-grid">
          <label>Tên thiết bị<input name="title" required maxLength={200} /></label>
          <label>Mã loại thiết bị (SKU)<input name="newSku" value={newSku} onChange={e => setNewSku(e.target.value)} required maxLength={64} /></label>
          </div>
          <label>Danh mục<select name="categoryId"><option value="">Chưa phân loại</option>
            {categories.data?.map(c => <option key={c.id} value={c.id}>{c.code} · {c.name}</option>)}</select></label>
          {categories.error && <button type="button" onClick={categories.reload}>Tải lại danh mục</button>}
          <label>Vai trò triển khai<select name="role">
            <option value="">Theo hồ sơ phần cứng hoặc chưa gán</option>
            <option value="UAV_GATEWAY">Bộ thu trên thiết bị bay</option><option value="UAV">Thiết bị bay</option>
            <option value="SENSOR">Cảm biến</option><option value="SENSOR_GATEWAY">Bộ thu dữ liệu cảm biến</option>
            <option value="OTHER">Khác</option></select></label>
          {hardware.error && <p role="alert">Chưa tải được catalog phần cứng. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
          <HardwareProfileField label="Trình điều khiển cảm biến" options={drivers} value={driverCode} onChange={value => { setDriverCode(value); if (value) setSensorBoardCode('') }} />
          <HardwareProfileField label="Cấu hình bo mạch bộ thu dữ liệu cảm biến" options={boards} value={sensorBoardCode} onChange={value => { setSensorBoardCode(value); if (value) setDriverCode('') }} />
          <FirmwareDriverField value={firmwareDriverId} onChange={setFirmwareDriverId} compatible={!sensorBoardCode} disabled={busy || uncertain} />
          {driver && <p>Chức năng đo theo trình điều khiển: {driver.measurements.map(code => measurementLabels[code] ?? code).join(' · ')}</p>}
          {!driverCode && !sensorBoardCode && <><div className="inventory-import-measure">
          <label>Chức năng đo<input value={measurement} maxLength={150} onChange={event => setMeasurement(event.target.value)} /></label>
          <button type="button" className="app-ui-button" disabled={!measurement.trim()} onClick={() => {
            setMeasurements(values => [...new Set([...values, measurement.trim()])]); setMeasurement('')
          }}>Thêm chức năng đo</button></div>
          <div className="app-ui-actions">
          {measurements.map(value => <button key={value} type="button" className="app-ui-button"
            onClick={() => setMeasurements(values => values.filter(item => item !== value))}>{value} ×</button>)}
          </div></>}
          <EvidenceImages vietnamese inventoryPhoto maxImages={1} images={images} onChange={setImages} onBusyChange={setReadingImage} />
          <label>Thông số kỹ thuật<textarea name="technicalSpecifications" rows={4} maxLength={2000}
            placeholder="Nhập dải đo, độ chính xác hoặc điều kiện sử dụng theo tài liệu nhà cung cấp" /></label>
        </> : !locked && <><label>Tìm loại thiết bị<input value={productSearch} onChange={event => setProductSearch(event.target.value)} /></label>
        <label>Sản phẩm<select required value={sku} onChange={event => setSku(event.target.value)}>
          <option value="">Chọn sản phẩm</option>{products.filter(entry => entry.sku && (entry.sku === sku ||
            [entry.sku, entry.title].some(value => value.toLowerCase().includes(productSearch.trim().toLowerCase())))).map(entry =>
            <option key={entry.id} value={entry.sku}>{entry.title} · {entry.sku}</option>)}
        </select></label></>}
        {!newType && product && <div className="receiving-product"><CatalogProductImage inventory product={product} /><p>SKU {product.sku} · {product.availableQuantity} khả dụng</p>
          <p>{product.title} · {measurementsText(product.measurementsJson)}</p>
          {!locked && <p className="inventory-specifications-text">{product.technicalSpecifications || 'Chưa có thông số kỹ thuật.'}</p>}</div>}
        <div className="inventory-add-device-body">
          <label>Cách cấp mã<select value={manual ? 'list' : 'auto'} onChange={e => { setManual(e.target.value === 'list'); setError('') }}>
            <option value="auto">Tự sinh mã thiết bị</option><option value="list">Nhập danh sách serial thực tế</option>
          </select></label>
          {manual && <label>Mã số sê-ri<textarea rows={3} placeholder="Mỗi dòng một mã thiết bị" value={serialText} onChange={e => setSerialText(e.target.value)} /></label>}
          <div className="inventory-import-grid">
            {!manual && <label>Số lượng<input type="number" min="1" max="500" required value={quantity} onChange={e => setQuantity(e.target.value)} /></label>}
            <label>Mã lô<input name="batchCode" value={batch} onChange={e => setBatch(e.target.value)} required={!manual} maxLength={120} /></label>
            <label>Giá nhập mỗi thiết bị (VNĐ)<input type="text" inputMode="numeric" maxLength={18} pattern="[0-9]*" value={price}
              onChange={e => setPrice(e.target.value)} /></label>
            <label>Nhà cung cấp<input name="supplier" maxLength={200} /></label>
            <label>Ngày nhập<input type="date" name="importDate" /></label>
          </div>
          <label>Ghi chú<textarea name="note" rows={2} maxLength={1000} /></label>
          {!manual && batch.trim() && <small>Tiền tố minh họa: {(newType ? newSku : sku).trim().toUpperCase()}-{batch.trim().toUpperCase()}-…</small>}
          <p>{validCount ? count : 0} thiết bị · Tổng tiền: {validCount && /^[0-9]{1,18}$/.test(price) ? total(BigInt(price) * BigInt(count)) : '—'}</p>
        </div>
        <div className="app-ui-actions">
          <button type="button" className="app-ui-button" onClick={onClose}>Hủy</button>
          <button className="app-ui-button app-ui-button--primary" disabled={newType ? readingImage || !images.length : !sku}>{busy ? 'Đang nhập…' : 'Xác nhận nhập kho'}</button>
        </div>
      </fieldset>
      {uncertain && <p role="status">Chưa rõ kết quả. <button type="button" className="app-ui-button" disabled={busy} onClick={send}>Thử lại cùng yêu cầu</button></p>}
    </form> : <InventoryWorkbookImport run={run} busy={busy} onImported={() => setExcelSaved(true)} onSaved={onSaved} />}
    {error && <p role="alert">{error}</p>}
  </ManagementDialog>
}
