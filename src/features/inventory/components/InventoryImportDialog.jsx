import { useState } from 'react'
import { api } from '../../../shared/api'
import { measurementLabels, useInstallationHardware } from '../../installations/api/installationHardware'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import FirmwareDriverField from './FirmwareDriverField'
import InventoryWorkbookImport from './InventoryWorkbookImport'
import { root, measurementsText } from '../utils/inventoryCatalog.js'
import { HardwareProfileField } from './HardwareProfileField.jsx'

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
  const [deviceCode, setDeviceCode] = useState('')
  const [price, setPrice] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const product = products.find(entry => entry.sku === sku)
  async function run(action) {
    setBusy(true); setError('')
    try { await action() }
    catch (cause) { setError(cause.message) }
    finally { setBusy(false) }
  }
  const submit = event => {
    event.preventDefault()
    if (newType && firmwareDriverId && sensorBoardCode) {
      setError('Trình điều khiển phần mềm thiết bị chỉ áp dụng cho cảm biến, không áp dụng cho bộ thu cảm biến.')
      return
    }
    const values = new FormData(event.currentTarget)
    run(async () => {
      await api.post(root + '/imports', { newType, entries: [{ sku, deviceCode,
        ...(newType ? { sku: values.get('newSku'), title: values.get('title'), measurements: driver?.measurements ?? (sensorBoardCode ? [] : measurements),
          driverCode: driverCode || null, sensorBoardCode: sensorBoardCode || null,
          firmwareDriverId: firmwareDriverId || null,
          technicalSpecifications: values.get('technicalSpecifications'), image: images[0] } : {}),
        purchasePrice: price === '' ? null : Number(price), batchCode: values.get('batchCode') || null,
        supplier: values.get('supplier') || null, importDate: values.get('importDate') || null, note: values.get('note') || null }] })
      onSaved()
    })
  }
  return <ManagementDialog className="inventory-import-dialog" title="Nhập kho" closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={excelSaved ? onSaved : onClose}>
    <div className="content-category-filters" aria-label="Phương thức nhập">
      <button type="button" disabled={busy} aria-pressed={mode === 'manual'} onClick={() => { setMode('manual'); setError('') }}>Nhập thủ công</button>
      {!locked && <button type="button" disabled={busy} aria-pressed={mode === 'excel'} onClick={() => { setMode('excel'); setError('') }}>Nhập Excel</button>}
    </div>
    {mode === 'manual' ? <form className="management-form" onSubmit={submit}>
      <fieldset className="management-form" disabled={busy}>
        <legend>Thông tin nhập kho</legend>
        {!locked && <label>Loại nhập<select value={newType ? 'new' : 'existing'} onChange={event => setNewType(event.target.value === 'new')}>
          <option value="existing" disabled={!products.some(entry => entry.sku)}>Nhập thêm thiết bị đã có</option>
          <option value="new">Nhập loại thiết bị mới</option>
        </select></label>}
        {newType ? <>
          <div className="inventory-import-grid">
          <label>Tên thiết bị<input name="title" required maxLength={200} /></label>
          <label>Mã loại thiết bị (SKU)<input name="newSku" required maxLength={64} /></label>
          </div>
          {hardware.error && <p role="alert">Chưa tải được catalog phần cứng. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
          <HardwareProfileField label="Trình điều khiển cảm biến" options={drivers} value={driverCode} onChange={value => { setDriverCode(value); if (value) setSensorBoardCode('') }} />
          <HardwareProfileField label="Cấu hình bo mạch bộ thu dữ liệu cảm biến" options={boards} value={sensorBoardCode} onChange={value => { setSensorBoardCode(value); if (value) setDriverCode('') }} />
          <FirmwareDriverField value={firmwareDriverId} onChange={setFirmwareDriverId} compatible={!sensorBoardCode} disabled={busy} />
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
        {!newType && product && <div><CatalogProductImage inventory product={product} /><p>SKU {product.sku} · {product.availableQuantity} khả dụng</p>
          <p>{product.title} · {measurementsText(product.measurementsJson)}</p>
          <p className="inventory-specifications-text">{product.technicalSpecifications || 'Chưa có thông số kỹ thuật.'}</p></div>}
        <p>Mỗi lần nhập thủ công tạo một thiết bị.</p>
        <div className="inventory-import-grid">
        <label>Giá nhập mỗi thiết bị (VNĐ)<input type="text" inputMode="numeric" value={price.replace(/\B(?=(\d{3})+(?!\d))/g, '.')}
          onChange={event => { if (/^[\d.]*$/.test(event.target.value)) setPrice(event.target.value.replaceAll('.', '').slice(0, 18)) }} /></label>
        <label>Mã số sê-ri<input required maxLength={120} value={deviceCode} onChange={event => setDeviceCode(event.target.value)} /></label>
        <label>Mã lô<input name="batchCode" maxLength={120} /></label>
        <label>Nhà cung cấp<input name="supplier" maxLength={200} /></label>
        <label>Ngày nhập<input type="date" name="importDate" /></label>
        </div>
        <label>Ghi chú<textarea name="note" maxLength={1000} /></label>
        <button className="app-ui-button app-ui-button--primary" disabled={(newType ? readingImage || !images.length : !sku) || !deviceCode.trim()}>Xác nhận nhập kho</button>
      </fieldset>
    </form> : <InventoryWorkbookImport run={run} busy={busy} onImported={() => setExcelSaved(true)} onSaved={onSaved} />}
    {error && <p role="alert">{error}</p>}
  </ManagementDialog>
}
