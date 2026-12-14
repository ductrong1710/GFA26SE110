import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { measurementLabels, useInstallationHardware } from '../../installations/api/installationHardware'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from './CatalogProductImage'
import { InventoryCategoryField } from './InventoryCategories'
import FirmwareDriverField from './FirmwareDriverField'
import { root, measurementsList } from '../utils/inventoryCatalog.js'
import { HardwareProfileField } from './HardwareProfileField.jsx'

export function EditInventoryType({ product, onClose, onSaved }) {
  const [removeImage, setRemoveImage] = useState(false)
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
    setRemoveImage(false)
    setFile(candidate)
  }

  async function save(event) {
    event.preventDefault()
    if (pending.current || !title.trim()) return
    if (firmwareDriverId && deploymentRole !== 'SENSOR') {
      setError('Bỏ liên kết trình điều khiển phần mềm thiết bị trước khi đổi sang loại khác.')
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
        ...(fields.has('categoryId') && {
          categoryId: Number(fields.get('categoryId')) || null,
          removeCategory: Boolean(product.categoryId) && fields.get('categoryId') === '',
        }),
        ...(removeImage ? { removeImage: true } : {}),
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
          }} /> : product.hasImage && !removeImage ? <CatalogProductImage inventory product={product} /> : <Icon name="sensor" size={32} />}
        </div>
        <input ref={inputRef} hidden type="file" accept="image/png,image/jpeg" onChange={chooseImage} disabled={saving} />
        <div className="app-ui-actions">
          <button type="button" className="app-ui-button" disabled={saving} onClick={() => inputRef.current.click()}>
            <Icon name="upload" size={16} /> {product.hasImage ? 'Thay đổi ảnh' : 'Tải ảnh lên'}
          </button>
          {product.hasImage && !product.published && !file && <button type="button" className="app-ui-button" disabled={saving}
            onClick={() => setRemoveImage(value => !value)}>{removeImage ? 'Hoàn tác xóa ảnh' : 'Xóa ảnh'}</button>}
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
        <InventoryCategoryField categoryId={product.categoryId} disabled={saving} />
        <label>Loại nghiệp vụ<select name="deploymentRole" value={deploymentRole} onChange={event => setDeploymentRole(event.target.value)} disabled={saving}>
          <option value="">Chưa phân loại</option>
          <option value="UAV">UAV</option>
          <option value="UAV_GATEWAY">Bộ thu trên thiết bị bay</option>
          <option value="SENSOR_GATEWAY">Bộ thu dữ liệu cảm biến</option>
          <option value="SENSOR">Cảm biến</option>
          <option value="OTHER">Thiết bị khác</option>
        </select></label>
        {hardware.error && ['SENSOR', 'SENSOR_GATEWAY'].includes(deploymentRole) && <p role="alert">Chưa tải được catalog phần cứng. <button type="button" onClick={hardware.reload}>Thử lại</button></p>}
        {deploymentRole === 'SENSOR' && <HardwareProfileField label="Trình điều khiển cảm biến" options={drivers} value={driverCode} onChange={setDriverCode} disabled={saving || !drivers.length} />}
        {deploymentRole === 'SENSOR_GATEWAY' && <HardwareProfileField label="Cấu hình bo mạch bộ thu dữ liệu cảm biến" options={boards} value={sensorBoardCode} onChange={setSensorBoardCode} disabled={saving || !boards.length} />}
        {(deploymentRole === 'SENSOR' || firmwareDriverId > 0) && <FirmwareDriverField value={firmwareDriverId}
          current={product.firmwareDriver} onChange={setFirmwareDriverId} compatible={deploymentRole === 'SENSOR'} disabled={saving} />}
        {deploymentRole === 'SENSOR' && driverCode ? <p>Chức năng đo theo trình điều khiển: {(driver?.measurements ?? measurementsList(product.measurementsJson)).map(code => measurementLabels[code] ?? code).join(' · ')}</p> :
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
