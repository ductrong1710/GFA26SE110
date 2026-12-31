import { useState } from 'react'
import EvidenceImages from '../../../shared/components/EvidenceImages'

export default function IncidentEvidence({ images = [], onChange, onBusyChange }) {
  const [error, setError] = useState('')
  const video = images.find(item => item.contentType === 'video/mp4')
  async function upload(file) {
    if (!file) return
    setError('')
    if (file.type !== 'video/mp4' || !file.size || file.size > 10 * 1024 * 1024) {
      setError('Chọn video MP4 có dung lượng tối đa 10 MiB.')
      return
    }
    onBusyChange(true)
    try {
      const dataBase64 = await new Promise((resolve, reject) => {
        const reader = new FileReader()
        reader.onload = () => resolve(reader.result.split(',')[1])
        reader.onerror = reader.onabort = reject
        reader.readAsDataURL(file)
      })
      onChange([{ contentType: 'video/mp4', dataBase64 }])
    } catch {
      setError('Không đọc được video. Vui lòng chọn lại.')
    } finally { onBusyChange(false) }
  }
  if (video) return <div>
    <video controls preload="metadata" style={{ width: '100%', maxWidth: 560 }} src={'data:video/mp4;base64,' + video.dataBase64} />
    {onChange && <button type="button" className="app-ui-button" onClick={() => onChange([])}>Xóa video</button>}
  </div>
  return <>
    {onChange && <p>Minh chứng (không bắt buộc) · Tối đa 5 ảnh PNG/JPEG, mỗi ảnh 2 MiB hoặc một video MP4 tối đa 10 MiB.</p>}
    <EvidenceImages images={images} onChange={onChange} onBusyChange={onBusyChange} />
    {onChange && !images.length && <label>Thêm video MP4<input type="file" accept="video/mp4"
      onChange={event => { const file = event.target.files?.[0]; event.target.value = ''; void upload(file) }} /></label>}
    {error && !images.length && <p role="alert">{error}</p>}
  </>
}
