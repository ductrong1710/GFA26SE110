import { useEffect, useRef, useState } from 'react'
import Icon from '../Icon'
import ManagementDialog from './ManagementDialog'
import { showToast } from '../../utils/toast'

const maxBytes = 2 * 1024 * 1024
const imageTypes = ['image/png', 'image/jpeg']

export const canPreview = image => imageTypes.includes(image.contentType) && typeof image.dataBase64 === 'string' &&
  image.dataBase64.length <= Math.ceil(maxBytes / 3) * 4 && /^[A-Za-z0-9+/]+={0,2}$/.test(image.dataBase64)

export default function EvidenceImages({ images = [], maxImages = 5, onChange, onBusyChange, dropzone = false, inventoryPhoto = false, surveyUpload = false, validateSelection }) {
  const [error, setError] = useState('')
  const [preview, setPreview] = useState(null)
  const [reading, setReading] = useState(false)
  const [dragging, setDragging] = useState(false)
  const active = useRef(true)
  const reader = useRef(null)
  useEffect(() => {
    active.current = true
    return () => { active.current = false; reader.current?.abort() }
  }, [])

  async function addFiles(files, replaceIndex = null) {
    files = Array.from(files ?? [])
    if (!files.length || reading) return
    setError('')
    if ((replaceIndex == null && images.length + files.length > maxImages) || (replaceIndex != null && files.length !== 1)) { setError(`Chọn tối đa ${maxImages} ảnh minh chứng.`); return }
    const oversizedFile = files.find(file => file.size > maxBytes)
    if (oversizedFile) {
      const message = `Không thể tải ảnh “${oversizedFile.name}” vì dung lượng vượt quá 2 MiB. Vui lòng chọn ảnh nhẹ hơn.`
      setError(message)
      showToast('error', message)
      return
    }
    if (files.some(file => !imageTypes.includes(file.type) || file.size === 0)) {
      if (surveyUpload) {
        setError('Chỉ hỗ trợ ảnh PNG hoặc JPEG có dung lượng lớn hơn 0.')
        return
      }
      setError('Chọn ảnh PNG hoặc JPEG có dung lượng lớn hơn 0 và tối đa 2 MiB mỗi ảnh.'); return
    }
    setReading(true); onBusyChange?.(true)
    try {
      const added = []
      for (const file of files) {
        const dataBase64 = await new Promise((resolve, reject) => {
          const current = new FileReader()
          reader.current = current
          current.onload = () => resolve(String(current.result).split(',')[1])
          current.onerror = () => reject(new Error('Không thể đọc ảnh. Vui lòng chọn lại.'))
          current.onabort = () => reject(new Error('Đã hủy đọc ảnh.'))
          current.readAsDataURL(file)
        })
        if (!active.current) return
        added.push(dropzone || inventoryPhoto
          ? { contentType: file.type, dataBase64, fileName: file.name, sizeBytes: file.size }
          : { contentType: file.type, dataBase64 })
      }
      const validationError = validateSelection?.(added)
      if (validationError) {
        setError(validationError)
        return
      }
      onChange(replaceIndex == null ? [...images, ...added] : images.map((image, index) => index === replaceIndex ? added[0] : image))
    } catch (err) { if (active.current) setError(err.message) }
    finally { if (active.current) { setReading(false); onBusyChange?.(false) } }
  }

  function add(event) {
    const files = Array.from(event.currentTarget.files ?? [])
    event.currentTarget.value = ''
    void addFiles(files)
  }

  if (!onChange && !images.length) return null
  if (surveyUpload && onChange) {
    const full = images.length >= maxImages
    return <section className="survey-image-upload" aria-label="Ảnh minh chứng khảo sát">
      <div className="survey-image-upload__heading">
        <h3>Ảnh minh chứng khảo sát</h3>
        <span aria-live="polite">{images.length}/{maxImages} ảnh</span>
      </div>
      <div className="survey-image-upload__tiles">
        {!full && <label className="survey-image-upload__picker" data-expanded={!images.length} data-dragging={dragging}
          onDragOver={event => { event.preventDefault(); setDragging(true) }}
          onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget)) setDragging(false) }}
          onDrop={event => { event.preventDefault(); setDragging(false); void addFiles(event.dataTransfer.files) }}>
          <input className="app-ui-sr-only" type="file" accept="image/png,image/jpeg" multiple
            disabled={reading} onChange={add} aria-label="Chọn ảnh minh chứng khảo sát" />
          <Icon name="cloud" size={24} />
          <strong>{images.length ? 'Thêm ảnh' : 'Kéo thả ảnh hoặc nhấn để chọn ảnh'}</strong>
          {!images.length && <small>PNG, JPEG · Tối đa 2 MiB/ảnh</small>}
        </label>}
        {images.map((image, index) => <div className="survey-image-upload__thumbnail" key={index}>
          {canPreview(image)
            ? <button type="button" className="survey-image-upload__view" aria-label={`Xem ảnh minh chứng khảo sát ${index + 1}`}
              onClick={() => setPreview({ image, index })}>
              <img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={`Ảnh minh chứng khảo sát ${index + 1}`} />
            </button>
            : <span>Không có ảnh</span>}
          <button type="button" disabled={reading} aria-label={`Xóa ảnh minh chứng khảo sát ${index + 1}`}
            onClick={() => { setError(''); onChange(images.filter((_, position) => position !== index)) }}>
            <Icon name="trash" size={14} />
          </button>
        </div>)}
      </div>
      {preview && <ManagementDialog title={`Ảnh minh chứng khảo sát ${preview.index + 1}`}
        className="report-review-photo-dialog" closeLabel="Đóng ảnh" onClose={() => setPreview(null)}>
        <img src={`data:${preview.image.contentType};base64,${preview.image.dataBase64}`} alt={`Ảnh minh chứng khảo sát ${preview.index + 1}`} />
      </ManagementDialog>}
      {reading && <p role="status">Đang đọc ảnh…</p>}
      {error && <p role="alert">{error}</p>}
    </section>
  }
  if (inventoryPhoto) {
    const photo = images[0]
    const selectFile = files => void addFiles(files, photo ? 0 : null)
    return <section aria-label="Hình ảnh thiết bị">
      <strong>Hình ảnh thiết bị</strong>
      <div className="inventory-import-photo">
        <label className="inventory-import-drop" data-dragging={dragging}
          onDragOver={event => { event.preventDefault(); setDragging(true) }}
          onDragLeave={() => setDragging(false)}
          onDrop={event => { event.preventDefault(); setDragging(false); selectFile(event.dataTransfer.files) }}>
          <input className="app-ui-sr-only" type="file" accept="image/png,image/jpeg" disabled={reading}
            onChange={event => { selectFile(event.target.files); event.target.value = '' }} />
          <Icon name="cloud" size={28} /><strong>{photo ? 'Chọn ảnh khác' : 'Nhấn để tải ảnh lên'}</strong>
          <small>hoặc kéo thả ảnh vào đây · PNG, JPEG tối đa 2 MiB</small>
        </label>
        <div className="inventory-import-preview">
          {photo ? <><img src={`data:${photo.contentType};base64,${photo.dataBase64}`} alt="Ảnh thiết bị xem trước" />
            <div><small>{photo.fileName}</small> <button type="button" className="app-ui-button" disabled={reading}
              aria-label="Xóa ảnh vừa chọn" onClick={() => { setError(''); onChange([]) }}>×</button></div></> :
            <><Icon name="image" size={26} /><p>Chưa có ảnh</p></>}
        </div>
      </div>
      {reading && <p role="status">Đang đọc ảnh…</p>}{error && <p role="alert">{error}</p>}
    </section>
  }
  return <section aria-label={'Ảnh minh chứng'}>
    {onChange && <>
      {dropzone ? <>
        <label className={`evidence-upload${dragging ? ' is-dragging' : ''}${images.length >= maxImages ? ' is-full' : ''}`} onDragEnter={event => { event.preventDefault(); setDragging(true) }} onDragOver={event => event.preventDefault()} onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget)) setDragging(false) }} onDrop={event => { event.preventDefault(); setDragging(false); void addFiles(event.dataTransfer.files) }}>
          <input className="evidence-upload__input" type="file" accept="image/png,image/jpeg" multiple disabled={reading || images.length >= maxImages} onChange={add} aria-label={'Chọn ảnh minh chứng'} />
          <span className="evidence-upload__icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 16V4m0 0L7 9m5-5 5 5M4 15v4a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-4" /></svg></span>
          <strong>{reading ? 'Đang xử lý ảnh…' : images.length >= maxImages ? 'Đã đủ số lượng ảnh tối đa' : 'Thả ảnh vào đây hoặc chọn ảnh'}</strong>
          <span>{'Cần ít nhất 1 ảnh để bật nút xác nhận đến nơi.'}</span>
          <small>{`PNG hoặc JPEG · tối đa ${maxImages} ảnh · 2 MiB mỗi ảnh`}</small>
        </label>
        <div className="evidence-upload__count" aria-live="polite">{'Đã chọn'} <strong>{images.length}</strong> / {maxImages} {'ảnh'}</div>
      </> : <><label>{'Thêm ảnh minh chứng'}<input type="file" accept="image/png,image/jpeg" multiple disabled={reading || images.length >= maxImages} onChange={add} /></label>
        <p>{`Tối đa ${maxImages} ảnh PNG hoặc JPEG, mỗi ảnh không quá 2 MiB. Ảnh được lưu cùng phiên bản này.`}</p></>}
    </>}
    {reading && <p role="status">{'Đang đọc ảnh…'}</p>}{error && <p role="alert">{error}</p>}
    <div className={dropzone ? 'evidence-upload__previews' : 'management-row-actions'}>{images.map((image, index) => <figure key={index}>
      {canPreview(image)
        ? dropzone
          ? <><img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={image.fileName || `Ảnh minh chứng ${index + 1}`} />
            <figcaption><strong title={image.fileName}>{image.fileName || `Ảnh ${index + 1}`}</strong><span>{image.sizeBytes ? `${(image.sizeBytes / 1024).toFixed(0)} KB` : ''}</span></figcaption>
          </>
          : <a href={`data:${image.contentType};base64,${image.dataBase64}`} download={`evidence-${index + 1}.${image.contentType === 'image/png' ? 'png' : 'jpg'}`} aria-label={`Tải ảnh minh chứng ${index + 1}`}>
            <img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={`Ảnh minh chứng ${index + 1}`} style={{ maxWidth: '100%', width: 240, height: 180, objectFit: 'contain' }} /></a>
        : <p>{'Không có ảnh'}</p>}
      {onChange && <div className="evidence-upload__actions">
        {dropzone && <label className="evidence-upload__replace">{'Thay ảnh'}<input type="file" accept="image/png,image/jpeg" disabled={reading} onChange={event => { const file = event.currentTarget.files?.[0]; event.currentTarget.value = ''; if (file) void addFiles([file], index) }} /></label>}
        <button type="button" disabled={reading} onClick={() => onChange(images.filter((_, i) => i !== index))}>{dropzone ? 'Xóa' : `Xóa ảnh ${index + 1}`}</button>
      </div>}
    </figure>)}</div>
  </section>
}
