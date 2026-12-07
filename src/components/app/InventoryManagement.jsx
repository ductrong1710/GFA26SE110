import { useEffect, useRef, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { measurementLabels, useInstallationHardware } from '../../services/api/installationHardware'
import { formatVnd, displayVietnameseTime } from '../../utils/display'
import { showToast } from '../../utils/toast'
import { DataTable, FilterBar, TablePagination } from './ui'
import Icon from '../Icon'
import Breadcrumb from '../Breadcrumb'
import ManagementDialog from './ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import EvidenceImages from './EvidenceImages'
import FirmwareDriverField from './FirmwareDriverField'
import { DeviceIdentifier } from './InstallationTests'

const root = '/api/admin/inventory'
const statusLabels = { Available: 'Khả dụng', Damaged: 'Lỗi · Chờ kiểm tra', Retired: 'Ngừng sử dụng', Issued: 'Đã xuất kho', WaitingRepair: 'Chờ sửa chữa' }
const statusLabel = value => statusLabels[value] ?? Object.values(statusLabels)[value] ?? '—'
const pageSize = 10
const measurementsList = json => {
  try {
    const values = JSON.parse(json ?? '[]')
    return Array.isArray(values) ? values.filter(value => typeof value === 'string' && value.trim()) : []
  } catch { return [] }
}
const measurementsText = json => measurementsList(json).join(' · ') || '—'

function InventorySpecifications({ text }) {
  const [expanded, setExpanded] = useState(false)
  const lines = text?.split(/\r?\n/).filter(line => line.trim()) ?? []
  const pairs = lines.map(line => line.match(/^\s*(?:[-•]\s+)?([^:]+):\s*(\S.*)$/))
  return <section className="inventory-detail-specs">
    <div className="inventory-detail-specs-heading">
      <h2><Icon name="clipboard" size={17} /> Thông số kỹ thuật</h2>
      <button type="button" className="app-ui-button" aria-expanded={expanded} aria-controls="inventory-specifications"
        onClick={() => setExpanded(value => !value)}>
        {expanded ? 'Thu gọn' : 'Xem thông số'} <Icon name="chevron" size={14} />
      </button>
    </div>
    <div id="inventory-specifications" hidden={!expanded}>
      {lines.length > 0 && pairs.every(Boolean) ? <dl>{pairs.map(([, name, value], index) =>
        <div key={index}><dt>{name.trim()}</dt><dd>{value}</dd></div>)}</dl>
        : <p className="inventory-specifications-text">{text || 'Chưa có thông số kỹ thuật.'}</p>}
    </div>
  </section>
}
const stockCurrency = new Intl.NumberFormat('vi-VN', { style: 'currency', currency: 'VND' })

function AddDeviceDialog({ product, onClose, onSaved }) {
  const serialRef = useRef(null)
  const pending = useRef(false)
  const [busy, setBusy] = useState(false)
  const [errors, setErrors] = useState({})
  const now = new Date()
  const today = [now.getFullYear(), now.getMonth() + 1, now.getDate()].map(value => String(value).padStart(2, '0')).join('-')
  const fields = [
    { name: 'deviceCode', label: 'Mã serial', maxLength: 120, required: true },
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
    if (!deviceCode.trim()) nextErrors.deviceCode = 'Vui lòng nhập mã serial.'
    else if (deviceCode !== deviceCode.trim() || /[\u0000-\u001f\u007f]/.test(deviceCode))
      nextErrors.deviceCode = 'Mã serial không được có khoảng trắng ở đầu, cuối hoặc ký tự điều khiển.'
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
      let message = cause.errors?.find(error => error.message)?.message ?? cause.message
      if (cause.status === 400 && message === 'Validation failed.') {
        const matches = await api.request(root + '/history', {
          query: { search: deviceCode, pageSize: 100 }, toast: false,
        }).catch(() => null)
        message = matches?.items.some(item => item.deviceCode === deviceCode)
          ? 'Mã thiết bị đã có trong kho.'
          : 'Thông tin nhập kho không hợp lệ. Vui lòng kiểm tra mã serial, giá và ngày nhập.'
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

function HardwareProfileField({ label, options, value, onChange, disabled = false }) {
  return <label>{label}<select value={value} onChange={event => onChange(event.target.value)} disabled={disabled}>
    <option value="">Chưa cấu hình</option>
    {options.map(item => <option key={item.code} value={item.code}>{item.label}</option>)}
  </select></label>
}

function ImportDialog({ products, productId, locked = false, onClose, onSaved }) {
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
  const [file, setFile] = useState(null)
  const [preview, setPreview] = useState(null)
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
      setError('Driver firmware chỉ áp dụng cho cảm biến, không áp dụng cho Sensor Gateway.')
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
  const excel = confirm => run(async () => {
    const body = new FormData()
    body.append('file', file)
    const result = await api.request(root + '/imports/excel' + (confirm ? '' : '/preview'), { method: 'POST', body, toast: confirm })
    if (confirm) onSaved()
    else setPreview(result)
  })
  const groups = new Map()
  for (const row of preview ?? []) {
    const entry = row.entry
    if (!entry?.sku) continue
    const sku = entry.sku.trim().toUpperCase()
    const current = products.find(product => product.sku === sku)
    const group = groups.get(sku) ?? { id: sku, current, title: current?.title, measurements: current ? measurementsText(current.measurementsJson) : '',
      imported: 0, value: 0, photo: null }
    group.title ||= entry.title
    group.measurements ||= entry.measurements?.join(' · ')
    group.technicalSpecifications = current ? current.technicalSpecifications : group.technicalSpecifications || entry.technicalSpecifications
    group.photo ||= entry.image
    if (!row.error) { group.imported++; group.value += entry.purchasePrice ?? 0 }
    groups.set(sku, group)
  }
  const download = () => run(async () => {
    const blob = await api.request(root + '/imports/template', { responseType: 'blob' })
    const url = URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = 'NhapKho.xlsx'
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 1000)
  })
  return <ManagementDialog className="inventory-import-dialog" title="Nhập kho" closeLabel="Đóng hộp thoại" closeDisabled={busy} onClose={() => { if (!busy) onClose() }}>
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
          <HardwareProfileField label="Driver cảm biến" options={drivers} value={driverCode} onChange={value => { setDriverCode(value); if (value) setSensorBoardCode('') }} />
          <HardwareProfileField label="Profile board Sensor Gateway" options={boards} value={sensorBoardCode} onChange={value => { setSensorBoardCode(value); if (value) setDriverCode('') }} />
          <FirmwareDriverField value={firmwareDriverId} onChange={setFirmwareDriverId} compatible={!sensorBoardCode} disabled={busy} />
          {driver && <p>Chức năng đo theo driver: {driver.measurements.map(code => measurementLabels[code] ?? code).join(' · ')}</p>}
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
        <label>Mã serial<input required maxLength={120} value={deviceCode} onChange={event => setDeviceCode(event.target.value)} /></label>
        <label>Mã lô<input name="batchCode" maxLength={120} /></label>
        <label>Nhà cung cấp<input name="supplier" maxLength={200} /></label>
        <label>Ngày nhập<input type="date" name="importDate" /></label>
        </div>
        <label>Ghi chú<textarea name="note" maxLength={1000} /></label>
        <button className="app-ui-button app-ui-button--primary" disabled={(newType ? readingImage || !images.length : !sku) || !deviceCode.trim()}>Xác nhận nhập kho</button>
      </fieldset>
    </form> : <div className="management-form">
      <button className="app-ui-button" disabled={busy} onClick={download}>Tải Excel mẫu</button>
      <details><summary>Tra cứu driver firmware cho Excel</summary>
        <FirmwareDriverField value={firmwareDriverId} onChange={setFirmwareDriverId} disabled={busy} />
        <p>Điền ID đã chọn vào cột FirmwareDriverId. SKU có sẵn để trống để kế thừa; không đổi driver theo serial. Các cột driver lắp đặt cũ vẫn giữ riêng.</p>
      </details>
      <p>Mỗi dòng là một thiết bị. Trong Excel, chọn Chèn ảnh → Đặt trên ô (Place over Cells) và đặt góc trên trái của ảnh vào cột A cùng dòng có SKU. Kiểu Đặt trong ô (Place in Cell) chưa được hỗ trợ. Phân cách chức năng đo bằng dấu chấm phẩy. Tối đa 500 dòng và 1,5 MB.</p>
      <label>Tệp Excel<input type="file" accept=".xlsx" disabled={busy} onChange={event => { setFile(event.target.files[0]); setPreview(null) }} /></label>
      <button className="app-ui-button" disabled={!file || busy} onClick={() => excel(false)}>Kiểm tra dữ liệu</button>
      {preview && <>
        <p>{file.name} · {preview.filter(row => !row.error).length} thiết bị hợp lệ · {preview.filter(row => row.error).length} dòng lỗi</p>
        <DataTable vietnamese clientPageSize={10} caption="Tổng hợp theo SKU" rows={[...groups.values()]} columns={[
          { key: 'photo', header: 'Ảnh', render: (photo, row) => row.current?.hasImage ? <CatalogProductImage inventory product={row.current} /> :
            photo && <img alt="" width="56" height="56" src={`data:${photo.contentType};base64,${photo.dataBase64}`} /> },
          { key: 'title', header: 'Thiết bị' }, { key: 'id', header: 'SKU' }, { key: 'measurements', header: 'Chức năng đo' },
          { key: 'technicalSpecifications', header: 'Thông số kỹ thuật', render: value => <span className="inventory-specifications-text">{value || '—'}</span> },
          { key: 'current', header: 'Tồn hiện tại', render: current => current?.total ?? 0 },
          { key: 'imported', header: 'Nhập thêm' },
          { key: 'expected', header: 'Tồn dự kiến', render: (_, row) => (row.current?.total ?? 0) + row.imported },
          { key: 'value', header: 'Giá trị nhập', render: value => formatVnd(value) },
          { key: 'action', header: 'Kết quả', render: (_, row) => row.current ? (row.photo ? 'Cộng dồn · giữ ảnh hiện tại' : 'Cộng dồn') : 'Tạo loại mới' },
        ]} />
        <DataTable vietnamese clientPageSize={10} caption="Xem trước phiếu nhập Excel" rows={preview.map(row => ({ ...row, id: row.row }))}
          columns={[{ key: 'row', header: 'Dòng' }, { key: 'sku', header: 'SKU', render: (_, row) => row.entry?.sku },
            { key: 'code', header: 'Mã thiết bị', render: (_, row) => row.entry?.deviceCode },
            { key: 'firmware', header: 'Driver firmware ID', render: (_, row) => row.entry?.firmwareDriverId ?? 'Kế thừa SKU / chưa cấu hình' },
            { key: 'price', header: 'Giá nhập', render: (_, row) => row.entry?.purchasePrice == null ? '—' : formatVnd(row.entry.purchasePrice) },
            { key: 'batch', header: 'Mã lô', render: (_, row) => row.entry?.batchCode },
            { key: 'supplier', header: 'Nhà cung cấp', render: (_, row) => row.entry?.supplier },
            { key: 'date', header: 'Ngày nhập', render: (_, row) => row.entry?.importDate },
            { key: 'note', header: 'Ghi chú', render: (_, row) => row.entry?.note },
            { key: 'error', header: 'Kết quả', render: (value) => value ?? 'Hợp lệ' }]} />
        <button className="app-ui-button app-ui-button--primary" disabled={busy || !preview.length || preview.some(row => row.error)} onClick={() => excel(true)}>Xác nhận nhập kho</button>
      </>}
    </div>}
    {error && <p role="alert">{error}</p>}
  </ManagementDialog>
}

function EditInventoryType({ product, onClose, onSaved }) {
  const [file, setFile] = useState(null)
  const [preview, setPreview] = useState('')
  const [title, setTitle] = useState(product.title)
  const [deploymentRole, setDeploymentRole] = useState(product.deploymentRole ?? '')
  const [driverCode, setDriverCode] = useState(product.driverCode ?? '')
  const [firmwareDriverId, setFirmwareDriverId] = useState(product.firmwareDriverId ?? 0)
  const [sensorBoardCode, setSensorBoardCode] = useState(product.sensorBoardCode ?? '')
  const hardware = useInstallationHardware()
  const drivers = hardware.data?.drivers ?? []
  const boards = hardware.data?.boards ?? []
  const driver = deploymentRole === 'SENSOR' ? drivers.find(item => item.code === driverCode) : null
  const inputRef = useRef(null)
  const pending = useRef(false)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const [imageError, setImageError] = useState('')

  useEffect(() => {
    if (!file) { setPreview(''); return }
    const url = URL.createObjectURL(file)
    setPreview(url)
    return () => URL.revokeObjectURL(url)
  }, [file])

  function chooseImage(event) {
    const candidate = event.currentTarget.files[0]
    event.currentTarget.value = ''
    if (!candidate) return
    if (!['image/png', 'image/jpeg'].includes(candidate.type) || !candidate.size || candidate.size > 2 * 1024 * 1024) {
      setImageError('Chọn ảnh PNG hoặc JPEG có dung lượng tối đa 2 MiB.')
      return
    }
    setImageError('')
    setFile(candidate)
  }

  async function save(event) {
    event.preventDefault()
    if (pending.current || !title.trim()) return
    if (firmwareDriverId && deploymentRole !== 'SENSOR') {
      setError('Bỏ liên kết driver firmware trước khi đổi sang loại khác.')
      return
    }
    const fields = new FormData(event.currentTarget)
    pending.current = true
    setSaving(true)
    setError('')
    try {
      const image = file ? await new Promise((resolve, reject) => {
        const reader = new FileReader()
        reader.onload = () => resolve({ contentType: file.type, dataBase64: String(reader.result).split(',')[1] })
        reader.onerror = () => reject(new Error('Không thể đọc ảnh. Vui lòng chọn lại.'))
        reader.readAsDataURL(file)
      }) : null
      await api.put(root + '/products/' + product.id, {
        title: title.trim(),
        measurements: driver?.measurements ?? (fields.get('measurements') ?? measurementsList(product.measurementsJson).join(';')).split(';').map(value => value.trim()).filter(Boolean),
        technicalSpecifications: fields.get('technicalSpecifications'),
        deploymentRole,
        driverCode: deploymentRole === 'SENSOR' ? driverCode : '',
        sensorBoardCode: deploymentRole === 'SENSOR_GATEWAY' ? sensorBoardCode : '',
        firmwareDriverId,
        image,
      })
      onSaved()
    } catch (cause) {
      setError(cause.message)
    } finally {
      pending.current = false
      setSaving(false)
    }
  }

  return <ManagementDialog className="inventory-type-dialog" title="Chỉnh sửa loại thiết bị"
    description="Cập nhật thông tin nhận diện thiết bị trong kho" closeLabel="Đóng hộp thoại" closeDisabled={saving}
    onClose={() => { if (!pending.current) onClose() }}>
    <form id="inventory-type-form" className="management-form inventory-type-form" onSubmit={save}>
      <section className="inventory-type-photo" aria-label="Hình ảnh thiết bị">
        <strong>Hình ảnh thiết bị</strong>
        <div className="inventory-type-preview">
          {file && preview ? <img src={preview} alt="Ảnh vừa chọn" onError={() => {
            setFile(null); setImageError('Không thể mở ảnh. Vui lòng chọn tệp PNG hoặc JPEG hợp lệ.')
          }} /> : product.hasImage ? <CatalogProductImage inventory product={product} /> : <Icon name="sensor" size={32} />}
        </div>
        <input ref={inputRef} hidden type="file" accept="image/png,image/jpeg" onChange={chooseImage} disabled={saving} />
        <div className="app-ui-actions">
          <button type="button" className="app-ui-button" disabled={saving} onClick={() => inputRef.current.click()}>
            <Icon name="upload" size={16} /> Thay đổi ảnh
          </button>
          {file && <button type="button" className="app-ui-button" disabled={saving} onClick={() => {
            setFile(null); setImageError('')
          }} aria-label="Xóa ảnh vừa chọn" title="Xóa ảnh vừa chọn"><Icon name="close" size={16} /></button>}
        </div>
        <small>PNG hoặc JPEG, tối đa 2 MiB.</small>
        {imageError && <p role="alert">{imageError}</p>}
      </section>
      <div className="inventory-type-fields">
        <label>Mã loại thiết bị (SKU)<span className="inventory-type-sku">
          <input value={product.sku ?? ''} readOnly /><Icon name="lock" size={16} />
        </span></label>
        <label>Tên thiết bị<input name="title" value={title} onChange={event => setTitle(event.target.value)}
          required maxLength={200} disabled={saving} /></label>
        <label>Loại nghiệp vụ<select name="deploymentRole" value={deploymentRole} onChange={event => setDeploymentRole(event.target.value)} disabled={saving}>
          <option value="">Chưa phân loại</option>
          <option value="UAV">UAV</option>
          <option value="UAV_GATEWAY">UAV Gateway</option>
          <option value="SENSOR_GATEWAY">Sensor Gateway</option>
          <option value="SENSOR">Cảm biến</option>
          <option value="OTHER">Thiết bị khác</option>
        </select></label>
        {hardware.error && ['SENSOR', 'SENSOR_GATEWAY'].includes(deploymentRole) && <p role="alert">Chưa tải được catalog phần cứng. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
        {deploymentRole === 'SENSOR' && <HardwareProfileField label="Driver cảm biến" options={drivers} value={driverCode} onChange={setDriverCode} disabled={saving || !drivers.length} />}
        {deploymentRole === 'SENSOR_GATEWAY' && <HardwareProfileField label="Profile board Sensor Gateway" options={boards} value={sensorBoardCode} onChange={setSensorBoardCode} disabled={saving || !boards.length} />}
        {(deploymentRole === 'SENSOR' || firmwareDriverId > 0) && <FirmwareDriverField value={firmwareDriverId}
          current={product.firmwareDriver} onChange={setFirmwareDriverId} compatible={deploymentRole === 'SENSOR'} disabled={saving} />}
        {deploymentRole === 'SENSOR' && driverCode ? <p>Chức năng đo theo driver: {(driver?.measurements ?? measurementsList(product.measurementsJson)).map(code => measurementLabels[code] ?? code).join(' · ')}</p> :
          <label>Chức năng đo<textarea name="measurements" rows={4} defaultValue={measurementsList(product.measurementsJson).join('; ')}
            placeholder="Ví dụ: Nhiệt độ không khí; Độ ẩm không khí" disabled={saving} /></label>}
        <label>Thông số kỹ thuật<textarea name="technicalSpecifications" rows={4} maxLength={2000}
          defaultValue={product.technicalSpecifications ?? ''} disabled={saving} /></label>
        {error && <p role="alert">{error}</p>}
      </div>
    </form>
    <footer>
      <button type="button" className="app-ui-button" disabled={saving} onClick={onClose}>Hủy</button>
      <button form="inventory-type-form" className="app-ui-button app-ui-button--primary" disabled={saving || !title.trim()}>
        <Icon name="check" size={16} /> {saving ? 'Đang lưu…' : 'Lưu thay đổi'}
      </button>
    </footer>
  </ManagementDialog>
}

export default function InventoryManagement({ stock, historyOnly = false, typeId }) {
  const selected = typeId ? Number(typeId) : null
  const [params, setParams] = useSearchParams()
  const listing = !typeId && !historyOnly
  const [localPage, setLocalPage] = useState(1)
  const [localSearch, setLocalSearch] = useState('')
  const page = listing ? Math.max(1, Number(params.get('page')) || 1) : localPage
  const search = listing ? params.get('q') ?? '' : localSearch
  const updateParams = (name, value) => setParams(previous => {
    const next = new URLSearchParams(previous)
    if (value) next.set(name, value)
    else next.delete(name)
    if (name === 'q') next.delete('page')
    return next
  }, { replace: true })
  const setPage = value => listing ? updateParams('page', value === 1 ? '' : String(value)) : setLocalPage(value)
  const setSearch = value => listing ? updateParams('q', value) : setLocalSearch(value)
  const back = '/app/inventory' + (params.size ? '?' + params.toString() : '')
  const [status, setStatus] = useState('')
  const [batch, setBatch] = useState('')
  const [date, setDate] = useState('')
  const [advancedOpen, setAdvancedOpen] = useState(false)
  const advancedCount = Number(Boolean(batch)) + Number(Boolean(date))
  const [importing, setImporting] = useState(false)
  const [importProduct, setImportProduct] = useState(null)
  const [editing, setEditing] = useState(null)
  const [editingType, setEditingType] = useState(null)
  const [receiptId, setReceiptId] = useState(null)
  const [historySerial, setHistorySerial] = useState(null)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const query = { page, pageSize, search, status, batch, date }
  const list = useApiQuery(JSON.stringify(['inventory', selected, historyOnly, query]), signal =>
    api.request(root + (historyOnly ? '/imports' : '/products/' + selected + '/devices'), { query, signal }),
  historyOnly || Boolean(selected))
  const receipt = useApiQuery('stock-receipt:' + receiptId, signal =>
    api.request(root + '/imports/' + receiptId, { signal }), Boolean(receiptId))
  const deviceHistory = useApiQuery('stock-movements:' + historySerial, signal =>
    api.request(root + '/history', { query: { search: historySerial, pageSize: 20 }, signal }), Boolean(historySerial))
  const products = stock.data ?? []
  const product = products.find(entry => entry.id === selected)
  const totals = products.reduce((sum, entry) => ({
    total: sum.total + entry.total, available: sum.available + entry.availableQuantity,
    damaged: sum.damaged + entry.damaged, retired: sum.retired + entry.retired,
  }), { total: 0, available: 0, damaged: 0, retired: 0 })
  const visible = products.filter(entry => [entry.title, entry.sku, measurementsText(entry.measurementsJson)].some(value => value?.toLowerCase().includes(search.toLowerCase())))
    .filter(entry => !status || selected || historyOnly || (status === 'in-stock' ? entry.availableQuantity > 0 : entry.availableQuantity === 0))
  const reload = () => { stock.reload(); list.reload() }
  async function changeStatus(event) {
    event.preventDefault()
    const values = new FormData(event.currentTarget)
    setSaving(true); setError('')
    try {
      await api.put(root + '/devices/' + editing.id + '/status', {
        expectedStatus: typeof editing.status === 'number' ? editing.status : Object.keys(statusLabels).indexOf(editing.status),
        status: Number(values.get('status')), reason: values.get('reason'),
        inspectionPassed: values.get('inspectionPassed') === 'on',
      })
      setEditing(null); reload()
    } catch (cause) { setError(cause.message) }
    finally { setSaving(false) }
  }
  const deviceActions = row => <div className="app-ui-actions">
    {![statusLabels.Retired, statusLabels.Issued].includes(statusLabel(row.status)) &&
      <button className="app-ui-button" onClick={() => setEditing(row)}>{[statusLabels.Damaged, statusLabels.WaitingRepair].includes(statusLabel(row.status)) ? 'Xử lý thiết bị lỗi' : 'Đổi trạng thái'}</button>}
    <button className="app-ui-button" onClick={() => setHistorySerial(row.deviceCode)}>Lịch sử</button>
  </div>
  const columns = historyOnly ? [
    { key: 'id', header: 'Phiếu nhập', render: id => '#' + id },
    { key: 'createdAt', header: 'Thời gian', render: value => displayVietnameseTime(value) },
    { key: 'actorId', header: 'Người thực hiện' },
    { key: 'sourceFile', header: 'Hình thức', render: value => value ? 'Excel' : 'Thủ công' },
    { key: 'quantity', header: 'Số lượng' },
    { key: 'purchaseTotal', header: 'Giá trị nhập', render: value => value == null ? '—' : formatVnd(value) },
    { key: 'actions', header: 'Thao tác', render: (_, row) =>
      <button type="button" className="app-ui-button" onClick={() => setReceiptId(row.id)}>Xem chi tiết</button> },
  ] : selected ? [
    { key: 'order', header: 'STT', render: (_, row) => (page - 1) * pageSize + (list.data?.items ?? []).indexOf(row) + 1 },
    { key: 'deviceCode', header: 'Mã serial' }, { key: 'purchasePrice', header: 'Giá nhập', render: value => value == null ? '—' : formatVnd(value) },
    { key: 'batchCode', header: 'Mã lô' }, { key: 'supplier', header: 'Nhà cung cấp' }, { key: 'importDate', header: 'Ngày nhập' },
    { key: 'status', header: 'Trạng thái', render: statusLabel }, { key: 'note', header: 'Ghi chú' },
    { key: 'actions', header: 'Thao tác', render: (_, row) => deviceActions(row) },
  ] : [
    { key: 'order', header: 'STT', align: 'center', render: (_, row) => visible.indexOf(row) + 1 },
    { key: 'title', header: 'Thiết bị', render: (title, row) => <div className="inventory-stock-device">
      <span className="inventory-stock-image"><Icon name="sensor" size={20} /><CatalogProductImage inventory product={row} /></span>
      <div className="inventory-stock-identity"><strong>{title}</strong><small title={row.sku}>{row.sku || '—'}</small></div>
    </div> },
    { key: 'measurementsJson', header: 'Chức năng đo', render: measurementsText },
    { key: 'total', header: 'Tổng số lượng', align: 'center' },
    { key: 'heldQuantity', header: 'Đang giữ', align: 'center', render: value => value ?? 0 },
    { key: 'availableQuantity', header: 'Khả dụng', align: 'center' },
    { key: 'purchaseTotal', header: 'Giá trị nhập', align: 'end', render: value => value == null ? '—' : stockCurrency.format(value) },
    { key: 'published', header: 'Công khai', render: (_, row) => <span className="inventory-stock-publication" data-published={row.published}>
      {row.published ? 'Đã công khai' : row.publicContentId ? 'Nháp hoặc ẩn' : 'Chưa đăng'}
    </span> },
    { key: 'actions', header: 'Thao tác', align: 'center', render: (_, row) => <div className="inventory-stock-actions">
      <Link className="app-ui-button" aria-label="Xem chi tiết" title="Xem chi tiết"
        to={'/app/inventory/' + row.id + (params.size ? '?' + params.toString() : '')}><Icon name="eye" size={16} /></Link>
      <button type="button" className="app-ui-button" aria-label="Chỉnh sửa" title="Chỉnh sửa"
        onClick={() => setEditingType(row)}><Icon name="pencil" size={16} /></button>
    </div> },
  ]
  return <section className={typeId ? 'content-list-panel inventory-detail' : listing ? 'content-list-panel inventory-stock' : 'content-list-panel'}>
    {typeId && <Breadcrumb parents={[{ to: back, label: 'Quản lý kho' }]} current={product?.title ?? 'Chi tiết loại thiết bị'} />}
    {typeId && stock.loading && <p role="status">Đang tải thông tin tồn kho…</p>}
    {typeId && !product && !stock.loading && <p role="status">{stock.error?.message ?? 'Không tìm thấy loại thiết bị.'}</p>}
    {(!typeId || product) && <>
    {product ? <>
      <header className="inventory-detail-heading">
        <div className="inventory-detail-identity">
          {product.hasImage && <div className="inventory-detail-image"><CatalogProductImage inventory product={product} /></div>}
          <div><h1 className="app-ui-sr-only">{product.title}</h1><p><strong>SKU</strong> {product.sku || '—'}</p>
            <ul className="inventory-detail-measurements" aria-label="Chức năng đo">
              {measurementsList(product.measurementsJson).map((measurement, index) => <li key={index}>{measurement}</li>)}
            </ul></div>
        </div>
        <div className="content-table-actions">
          <button className="app-ui-button" onClick={() => setEditingType(product)}>Chỉnh sửa</button>
          <button className="app-ui-button app-ui-button--primary" disabled={!product.sku} onClick={() => {
            setImportProduct(selected); setImporting(true)
          }}>Nhập thêm thiết bị</button>
        </div>
      </header>
      <InventorySpecifications key={product.id} text={product.technicalSpecifications} />
      <p>Driver firmware của SKU: {product.firmwareDriver
        ? `${product.firmwareDriver.driverCode} · ${product.firmwareDriver.boardType} · FW ${product.firmwareDriver.firmwareVersion} / driver ${product.firmwareDriver.driverVersion} · ${product.firmwareDriver.status === 'DEPRECATED' ? 'Ngừng chọn mới' : 'Đã phát hành'}`
        : 'Chưa cấu hình'}.</p>
      <dl className="inventory-detail-stats">
        <div><dt>Tổng thiết bị</dt><dd>{product.total}</dd></div>
        <div><dt>Đang giữ</dt><dd>{product.heldQuantity ?? 0}</dd></div>
        <div><dt>Khả dụng</dt><dd>{product.availableQuantity}</dd></div>
        <div><dt>Không khả dụng</dt><dd>{product.total - product.availableQuantity}</dd></div>
        <div><dt>Giá trị nhập</dt><dd>{product.purchaseTotal == null ? '—' : formatVnd(product.purchaseTotal)}</dd></div>
      </dl>
    </> : listing && <>
      <dl className="inventory-detail-stats inventory-stock-stats">
        <div><dt>Loại thiết bị</dt><dd>{stock.data ? products.length : '—'}</dd></div>
        <div><dt>Tổng thiết bị</dt><dd>{stock.data ? totals.total : '—'}</dd></div>
        <div><dt>Khả dụng</dt><dd>{stock.data ? totals.available : '—'}</dd></div>
        <div><dt>Không khả dụng</dt><dd>{stock.data ? totals.total - totals.available : '—'}</dd></div>
      </dl>
      <header className="inventory-stock-heading">
        <h2>Danh sách thiết bị</h2>
        <button className="app-ui-button app-ui-button--primary" onClick={() => {
          setImportProduct(null); setImporting(true)
        }}>Nhập kho</button>
      </header>
      <FilterBar label="Lọc tồn kho thiết bị" className="inventory-stock-filters">
        <label className="inventory-stock-search">
          <Icon name="search" size={17} />
          <input type="search" aria-label="Tìm theo SKU, tên hoặc chức năng đo"
            placeholder="Tìm tên thiết bị, SKU, chức năng đo..." value={search}
            onChange={event => setSearch(event.target.value)} />
        </label>
        <label className="inventory-stock-select">
          <select aria-label="Tình trạng kho" value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}>
            <option value="">Tất cả tình trạng kho</option>
            <option value="in-stock">Có thiết bị khả dụng</option>
            <option value="out-of-stock">Hết thiết bị khả dụng</option>
          </select>
        </label>
        {(search || status) && <button type="button" className="app-ui-button" onClick={() => {
          setSearch(''); setStatus('')
        }}>Xóa bộ lọc</button>}
      </FilterBar>
    </>}
    {historyOnly && <label className="content-catalog-search">Tìm theo mã serial
      <input value={search} onChange={event => { setSearch(event.target.value); setPage(1) }} /></label>}
    {product && <>
      <h2 className="inventory-detail-list-title">Danh sách thiết bị vật lý</h2>
      <div className="management-form inventory-detail-filters">
        <label>Tìm theo mã serial<input type="search" placeholder="Nhập mã serial" value={search}
          onChange={event => { setSearch(event.target.value); setPage(1) }} /></label>
        <label>Trạng thái<select aria-label="Trạng thái" value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}>
          <option value="">Tất cả trạng thái</option>{Object.entries(statusLabels).map(([key, label]) => <option key={key} value={key}>{label}</option>)}
        </select></label>
        <button type="button" className="app-ui-button" aria-expanded={advancedOpen} aria-controls="inventory-advanced-filters"
          onClick={() => setAdvancedOpen(open => !open)}>Bộ lọc{advancedCount > 0 && ` (${advancedCount})`}</button>
        {(search || status || advancedCount > 0) && <button type="button" className="app-ui-button" onClick={() => {
          setSearch(''); setStatus(''); setBatch(''); setDate(''); setPage(1)
        }}>Xóa bộ lọc</button>}
      </div>
      <div id="inventory-advanced-filters" hidden={!advancedOpen} className="management-form inventory-detail-filters inventory-detail-advanced">
        <label>Mã lô<input value={batch} onChange={event => { setBatch(event.target.value); setPage(1) }} /></label>
        <label>Ngày nhập<input type="date" value={date} onChange={event => { setDate(event.target.value); setPage(1) }} /></label>
      </div>
    </>}
    <div className={selected ? 'inventory-physical-table' : undefined}><DataTable vietnamese className={listing ? 'inventory-stock-table' : undefined}
      caption={historyOnly ? 'Lịch sử kho' : selected ? 'Thiết bị vật lý' : 'Tồn kho thiết bị'} columns={columns}
      rows={historyOnly || selected ? list.data?.items ?? [] : visible.slice((page - 1) * pageSize, page * pageSize)}
      loading={(historyOnly || selected ? list : stock).loading} error={(historyOnly || selected ? list : stock).error?.message}
      errorAction={<button className="app-ui-button" onClick={reload}>Thử lại</button>} /></div>
    {selected && <div className="inventory-physical-cards">
      {list.loading ? <p role="status">Đang tải thiết bị…</p> : list.error ? <div role="alert">
        <p>{list.error.message}</p><button className="app-ui-button" onClick={reload}>Thử lại</button>
      </div> : !list.data?.items.length ? <p>Không tìm thấy thiết bị.</p> : list.data.items.map(row =>
        <article key={row.id} aria-label={row.deviceCode}>
          <strong>{product?.title}</strong>
          <DeviceIdentifier label="Serial" value={row.deviceCode} />
          <p><span>{statusLabel(row.status)}</span> · Ngày nhập {row.importDate || '—'}</p>
          {deviceActions(row)}
        </article>)}
    </div>}
    <TablePagination page={page} totalItems={historyOnly || selected ? list.data?.pagination.totalItems ?? 0 : visible.length}
      totalPages={historyOnly || selected ? list.data?.pagination.totalPages ?? 1 : Math.ceil(visible.length / pageSize)}
      pageSize={pageSize} onPageChange={setPage} itemLabel={listing ? 'loại thiết bị' : undefined} />
    {importing && product && <AddDeviceDialog product={product} onClose={() => setImporting(false)}
      onSaved={() => { setImporting(false); reload() }} />}
    {importing && !product && <ImportDialog products={products} productId={importProduct} onClose={() => setImporting(false)}
      onSaved={() => { setImporting(false); reload() }} />}
    {editingType && <EditInventoryType product={editingType} onClose={() => setEditingType(null)}
      onSaved={() => { setEditingType(null); reload() }} />}
    {receiptId && <ManagementDialog title={'Phiếu nhập #' + receiptId} onClose={() => setReceiptId(null)}>
      {receipt.data && <p>{receipt.data.sourceFile ? 'Excel · ' + receipt.data.sourceFile : 'Nhập thủ công'} ·
        {' '}{receipt.data.quantity} thiết bị · {displayVietnameseTime(receipt.data.createdAt)} · Người nhập #{receipt.data.actorId}
        {receipt.data.purchaseTotal != null && ' · ' + formatVnd(receipt.data.purchaseTotal)}</p>}
      <DataTable vietnamese caption="Thiết bị trong phiếu nhập" loading={receipt.loading} error={receipt.error?.message}
        rows={receipt.data?.devices ?? []} clientPageSize={10}
        columns={[{ key: 'deviceCode', header: 'Mã thiết bị' }, { key: 'batchCode', header: 'Mã lô' },
          { key: 'purchasePrice', header: 'Giá nhập', render: value => value == null ? '—' : formatVnd(value) }]} />
    </ManagementDialog>}
    {historySerial && <ManagementDialog title="Lịch sử thiết bị" onClose={() => setHistorySerial(null)}>
      <DeviceIdentifier label="Serial" value={historySerial} />
      <DataTable vietnamese rows={(deviceHistory.data?.items ?? []).filter(row => row.deviceCode === historySerial)}
        loading={deviceHistory.loading} error={deviceHistory.error?.message} columns={[
          { key: 'createdAt', header: 'Thời điểm', render: value => displayVietnameseTime(value) },
          { key: 'status', header: 'Trạng thái', render: statusLabel },
          { key: 'reason', header: 'Nội dung' },
          { key: 'source', header: 'Nơi sử dụng và nguyên nhân', render: (_, row) =>
            <>{[row.farmName, row.zoneName].filter(Boolean).join(' · ')}{row.faultReason && <p>{row.faultReason}</p>}</> },
          { key: 'installationJobId', header: 'Nhiệm vụ', render: value => value == null ? '—' :
            <Link to={'/app/installation-jobs/' + value}>Nhiệm vụ #{value}</Link> },
        ]} />
    </ManagementDialog>}
    {editing && <ManagementDialog title="Xử lý trạng thái thiết bị" onClose={() => { if (!saving) { setEditing(null); setError('') } }}>
      <DeviceIdentifier label="Serial" value={editing.deviceCode} />
      <form className="management-form" onSubmit={changeStatus}>
        <fieldset className="management-form" disabled={saving}><legend>Trạng thái mới</legend>
          <label>Trạng thái<select name="status" required defaultValue="">
            <option value="">Chọn trạng thái</option>{Object.values(statusLabels).map((label, index) =>
              label !== statusLabel(editing.status) && label !== statusLabels.Issued &&
              (label !== statusLabels.WaitingRepair || statusLabel(editing.status) === statusLabels.Damaged) &&
              <option key={label} value={index}>{index === 0 ? 'Xác nhận kiểm tra đạt' : index === 4 ? 'Chuyển sửa chữa' : label}</option>)}
          </select></label>
          <label>Kết quả kiểm tra hoặc nội dung xử lý<textarea name="reason" required maxLength={970} /></label>
          {[statusLabels.Damaged, statusLabels.WaitingRepair].includes(statusLabel(editing.status)) &&
            <label style={{ display: 'flex', alignItems: 'baseline', gap: 8 }}><input type="checkbox" name="inspectionPassed" /> Đã kiểm tra thiết bị và xác nhận hoạt động tốt</label>}
          {error && <p role="alert">{error}</p>}
          <button className="app-ui-button app-ui-button--primary">Lưu trạng thái</button>
        </fieldset>
      </form>
    </ManagementDialog>}
    </>}
  </section>
}
