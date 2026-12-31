import EvidenceImages from '../../../shared/components/EvidenceImages'

export default function IncidentEvidence({ images = [], onChange, onBusyChange }) {
  const video = images.find(item => item.contentType === 'video/mp4')
  if (video) return <div>
    <video controls preload="metadata" style={{ width: '100%', maxWidth: 560 }} src={'data:video/mp4;base64,' + video.dataBase64} />
    {onChange && <button type="button" className="app-ui-button" onClick={() => onChange([])}>Xóa video</button>}
  </div>
  return <EvidenceImages images={images} onChange={onChange} onBusyChange={onBusyChange}
    allowVideo dropzone={Boolean(onChange)} vietnamese uploadHint="Minh chứng không bắt buộc" />
}
