import '../styles/evidence-upload.css'
import { useEffect, useRef, useState } from 'react'
import Icon from './Icon'
import ManagementDialog from './ManagementDialog'
import { showToast } from '../utils/toast'

const maxBytes = 2 * 1024 * 1024
const imageTypes = ['image/png', 'image/jpeg']

export const canPreview = image => imageTypes.includes(image.contentType) && typeof image.dataBase64 === 'string' &&
  image.dataBase64.length <= Math.ceil(maxBytes / 3) * 4 && /^[A-Za-z0-9+/]+={0,2}$/.test(image.dataBase64)

export default function EvidenceImages({ images = [], maxImages = 5, onChange, onBusyChange, vietnamese = false, dropzone = false, uploadHint, allowDownload = false, uploadIcon, inventoryPhoto = false, surveyUpload = false, arrivalUpload = false, validateSelection, allowVideo = false }) {
  const label = (vi, en) => vietnamese ? vi : en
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
    if ((replaceIndex == null && images.length + files.length > maxImages) || (replaceIndex != null && files.length !== 1)) { setError(label(`Chọn tối đa ${maxImages} ảnh minh chứng.`, `Chọn tối đa ${maxImages} ảnh minh chứng.`)); return }
    const video = allowVideo && files.some(file => file.type === 'video/mp4')
    if (video && (images.length || files.length !== 1 || replaceIndex != null)) {
      setError('Chọn ảnh hoặc một video MP4. Hãy xóa ảnh trước khi chọn video.')
      return
    }
    if (video && (!files[0].size || files[0].size > 10 * 1024 * 1024)) {
      setError('Chọn video MP4 có dung lượng tối đa 10 MiB.')
      return
    }
    const oversizedFile = files.find(file => file.size > maxBytes)
    if (!video && oversizedFile) {
      const message = label(
        `Không thể tải ảnh “${oversizedFile.name}” vì dung lượng vượt quá 2 MiB. Vui lòng chọn ảnh nhẹ hơn.`,
        `Không thể tải lên “${oversizedFile.name}” vì vượt quá 2 MiB. Hãy chọn ảnh nhỏ hơn.`,
      )
      setError(message)
      if (!arrivalUpload) showToast('error', message)
      return
    }
    if (!video && files.some(file => !imageTypes.includes(file.type) || file.size === 0)) {
      if (surveyUpload) {
        setError('Chỉ hỗ trợ ảnh PNG hoặc JPEG có dung lượng lớn hơn 0.')
        return
      }
      setError(label('Chọn ảnh PNG hoặc JPEG có dung lượng lớn hơn 0 và tối đa 2 MiB mỗi ảnh.', 'Chọn ảnh PNG hoặc JPEG có dung lượng lớn hơn 0 và tối đa 2 MiB mỗi ảnh.')); return
    }
    setReading(true); onBusyChange?.(true)
    try {
      const added = []
      for (const file of files) {
        const dataBase64 = await new Promise((resolve, reject) => {
          const current = new FileReader()
          reader.current = current
          current.onload = () => resolve(String(current.result).split(',')[1])
          current.onerror = () => reject(new Error(label('Không thể đọc ảnh. Vui lòng chọn lại.', 'Không thể đọc ảnh. Vui lòng chọn lại.')))
          current.onabort = () => reject(new Error(label('Đã hủy đọc ảnh.', 'Đã hủy đọc ảnh.')))
          current.readAsDataURL(file)
        })
        if (!active.current) return
        added.push((dropzone && !allowVideo) || inventoryPhoto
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
  if (arrivalUpload || (surveyUpload && onChange)) {
    const full = images.length >= maxImages
    const title = arrivalUpload ? 'Ảnh xác nhận đến trang trại' : 'Ảnh minh chứng khảo sát'
    return <section className="survey-image-upload" aria-label={title}>
      <div className="survey-image-upload__heading">
        <h3>{title}</h3>
        {!arrivalUpload && <span aria-live="polite">{images.length}/{maxImages} ảnh</span>}
      </div>
      <div className="survey-image-upload__tiles">
        {onChange && !full && <label className="survey-image-upload__picker" data-expanded={!images.length} data-dragging={dragging}
          onDragOver={event => { event.preventDefault(); setDragging(true) }}
          onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget)) setDragging(false) }}
          onDrop={event => { event.preventDefault(); setDragging(false); void addFiles(event.dataTransfer.files) }}>
          <input className="app-ui-sr-only" type="file" accept="image/png,image/jpeg" multiple
            disabled={reading} onChange={add} aria-label={arrivalUpload ? 'Tải thêm ảnh xác nhận' : 'Chọn ảnh minh chứng khảo sát'} />
          {arrivalUpload ? <>
            <span className="site-work-progress__upload-icon"><Icon name="imagePlus" size={24} /></span>
            <strong>Nhấn để tải ảnh lên</strong>
            <small>Hoặc kéo thả ảnh vào khu vực này</small>
          </> : <>
            <Icon name="cloud" size={24} />
            <strong>{images.length ? 'Thêm ảnh' : 'Kéo thả ảnh hoặc nhấn để chọn ảnh'}</strong>
            {!images.length && <small>PNG, JPEG · Tối đa 2 MiB/ảnh</small>}
          </>}
        </label>}
        {images.map((image, index) => <div className="survey-image-upload__thumbnail" key={index}>
          {canPreview(image)
            ? <button type="button" className="survey-image-upload__view" aria-label={`Xem ảnh minh chứng khảo sát ${index + 1}`}
              onClick={() => setPreview({ image, index })}>
              <img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={`Ảnh minh chứng khảo sát ${index + 1}`} />
            </button>
            : <span>Không có ảnh</span>}
          {arrivalUpload && canPreview(image) && <span className="site-work-progress__proof-check" aria-hidden="true">✓</span>}
          {arrivalUpload && onChange && <label className="site-work-progress__proof-replace" title="Thay ảnh">
            <input className="app-ui-sr-only" type="file" accept="image/png,image/jpeg" disabled={reading}
              aria-label={`Thay ảnh xác nhận ${index + 1}`} onChange={event => {
                const file = event.currentTarget.files?.[0]
                event.currentTarget.value = ''
                if (file) void addFiles([file], index)
              }} />
            <Icon name="imagePlus" size={14} />
          </label>}
          {onChange && <button type="button" disabled={reading} aria-label={`Xóa ảnh minh chứng khảo sát ${index + 1}`}
            onClick={() => { setError(''); onChange(images.filter((_, position) => position !== index)) }}>
            <Icon name="trash" size={14} />
          </button>}
        </div>)}
      </div>
      {preview && <ManagementDialog title={`${title} ${preview.index + 1}`}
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
  return <section aria-label={label('Ảnh minh chứng', 'Ảnh minh chứng')}>
    {onChange && <>
      {dropzone ? <>
        <label className={`evidence-upload${dragging ? ' is-dragging' : ''}${images.length >= maxImages ? ' is-full' : ''}`} onDragEnter={event => { event.preventDefault(); setDragging(true) }} onDragOver={event => event.preventDefault()} onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget)) setDragging(false) }} onDrop={event => { event.preventDefault(); setDragging(false); void addFiles(event.dataTransfer.files) }}>
          <input className="evidence-upload__input" type="file" accept={allowVideo ? "image/png,image/jpeg,video/mp4" : "image/png,image/jpeg"} multiple disabled={reading || images.length >= maxImages} onChange={add} aria-label={allowVideo ? 'Chọn ảnh hoặc video' : 'Chọn ảnh minh chứng'} />
          {uploadIcon ?? (<span className="evidence-upload__icon"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M12 16V4m0 0L7 9m5-5 5 5M4 15v4a1 1 0 0 0 1 1h14a1 1 0 0 0 1-1v-4" /></svg></span>)}
          <strong>{allowVideo ? (reading ? 'Đang xử lý tệp…' : 'Kéo thả hoặc chọn ảnh, video') : reading ? label('Đang xử lý ảnh…', 'Đang xử lý ảnh…') : images.length >= maxImages ? label('Đã đủ số lượng ảnh tối đa', 'Đã chọn đủ số ảnh tối đa') : label('Thả ảnh vào đây hoặc chọn ảnh', 'Kéo thả hoặc chọn ảnh')}</strong>
          <span>{uploadHint ?? label('Cần ít nhất 1 ảnh để bật nút xác nhận đến nơi.', 'Cần ít nhất một ảnh để xác nhận đã đến nơi.')}</span>
          <small>{allowVideo ? "Tối đa 5 ảnh PNG/JPEG, 2 MiB mỗi ảnh hoặc 1 video MP4 tối đa 10 MiB" : label(`PNG hoặc JPEG · tối đa ${maxImages} ảnh · 2 MiB mỗi ảnh`, `PNG hoặc JPEG · Tối đa ${maxImages} ảnh · 2 MiB mỗi ảnh`)}</small>
        </label>
        <div className="evidence-upload__count" aria-live="polite">{label('Đã chọn', 'Đã chọn')} <strong>{images.length}</strong> / {maxImages} {label('ảnh', 'images')}</div>
      </> : <><label>{label('Thêm ảnh minh chứng', 'Thêm ảnh minh chứng')}<input type="file" accept="image/png,image/jpeg" multiple disabled={reading || images.length >= maxImages} onChange={add} /></label>
        <p>{label(`Tối đa ${maxImages} ảnh PNG hoặc JPEG, mỗi ảnh không quá 2 MiB. Ảnh được lưu cùng phiên bản này.`, `Tối đa ${maxImages} ảnh PNG hoặc JPEG, mỗi ảnh tối đa 2 MiB. Ảnh được lưu cùng phiên bản này.`)}</p></>}
    </>}
    {reading && <p role="status">{label('Đang đọc ảnh…', 'Đang đọc ảnh…')}</p>}{error && <p role="alert">{error}</p>}
    <div className={dropzone ? 'evidence-upload__previews' : 'management-row-actions'}>{images.map((image, index) => <figure key={index}>
      {canPreview(image)
        ? dropzone
          ? <><img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={image.fileName || label(`Ảnh minh chứng ${index + 1}`, `Ảnh minh chứng ${index + 1}`)} />
            <figcaption><strong title={image.fileName}>{allowDownload
              ? <a href={`data:${image.contentType};base64,${image.dataBase64}`} download={`evidence-${index + 1}.${image.contentType === 'image/png' ? 'png' : 'jpg'}`}
                aria-label={`Tải ảnh minh chứng ${index + 1}`}>{image.fileName || `Ảnh ${index + 1}`}</a>
              : image.fileName || label(`Ảnh ${index + 1}`, `Ảnh ${index + 1}`)}</strong><span>{image.sizeBytes ? `${(image.sizeBytes / 1024).toFixed(0)} KB` : ''}</span></figcaption>
          </>
          : <a href={`data:${image.contentType};base64,${image.dataBase64}`} download={`evidence-${index + 1}.${image.contentType === 'image/png' ? 'png' : 'jpg'}`} aria-label={label(`Tải ảnh minh chứng ${index + 1}`, `Tải ảnh minh chứng ${index + 1}`)}>
            <img src={`data:${image.contentType};base64,${image.dataBase64}`} alt={label(`Ảnh minh chứng ${index + 1}`, `Ảnh minh chứng ${index + 1}`)} style={{ maxWidth: '100%', width: 240, height: 180, objectFit: 'contain' }} /></a>
        : <p>{label('Không có ảnh', 'Không có ảnh')}</p>}
      {onChange && <div className="evidence-upload__actions">
        {dropzone && !allowVideo && <label className="evidence-upload__replace">{label('Thay ảnh', 'Thay thế')}<input type="file" accept="image/png,image/jpeg" disabled={reading} onChange={event => { const file = event.currentTarget.files?.[0]; event.currentTarget.value = ''; if (file) void addFiles([file], index) }} /></label>}
        <button type="button" disabled={reading} onClick={() => onChange(images.filter((_, i) => i !== index))}>{dropzone ? label('Xóa', 'Xóa') : label(`Xóa ảnh ${index + 1}`, `Xóa ảnh ${index + 1}`)}</button>
      </div>}
    </figure>)}</div>
  </section>
}
