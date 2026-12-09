import { useId, useState } from 'react'
import Icon from './Icon'
import '../../features/consultations/styles/site-visit-offices.css'

const mapsHome = 'https://www.google.com/maps/@?api=1&map_action=map'

export function OpenGoogleMaps({ href = mapsHome }) {
  return <a className="office-map-link" href={href} target="_blank" rel="noopener noreferrer">
    <Icon name="mapPin" size={15} />Mở Google Maps<Icon name="arrow" size={12} />
  </a>
}

export default function GoogleMapLinkInput({ label, value, onChange, error, disabled, office = false }) {
  const inputId = useId()
  const errorId = useId()
  const [hint, setHint] = useState('')
  async function paste() {
    try {
      onChange(await navigator.clipboard.readText())
      setHint('')
    } catch {
      setHint('Hãy chọn ô liên kết và nhấn Ctrl + V để dán thủ công.')
    }
  }
  return <div className="office-map-field">
    <label htmlFor={inputId}>{label}{office && ' *'}</label>
    <div className="office-map-row">
      <input id={inputId} required maxLength={2048} value={value ?? ''} disabled={disabled} placeholder="https://maps.app.goo.gl/..."
        aria-invalid={Boolean(error)} aria-describedby={error ? errorId : undefined} onChange={event => { setHint(''); onChange(event.target.value) }} />
      <button type="button" className="app-ui-button" disabled={disabled} onClick={paste}><Icon name="clipboard" size={15} />Dán liên kết</button>
    </div>
    {error && <p id={errorId} role="alert">{error}</p>}
    <OpenGoogleMaps />
    <small>{office
      ? 'Chọn hoặc thả ghim vị trí trụ sở trên Google Maps, sao chép liên kết và dán vào đây. Hệ thống sẽ tự động xác định tọa độ.'
      : 'Chọn hoặc thả ghim, sao chép liên kết chia sẻ rồi dán vào đây.'}</small>
    {hint && <p role="status">{hint}</p>}
  </div>
}
