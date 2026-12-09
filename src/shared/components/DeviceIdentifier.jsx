import { useState } from 'react'
import { shortIdentifier } from '../utils/deviceIdentifier.js'

export function DeviceIdentifier({ label, value, ambiguous = false }) {
  const [feedback, setFeedback] = useState('')
  if (!value) return null
  const preview = ambiguous ? value : shortIdentifier(value)
  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setFeedback('Đã sao chép.')
    } catch {
      setFeedback('Không thể sao chép tự động. Hãy chọn và sao chép mã bên dưới.')
    }
  }
  return <details className="installation-test-identifier" onToggle={event => { if (!event.currentTarget.open) setFeedback('') }}>
    <summary aria-label={label + ' ' + value}>{label} <code>{preview}</code></summary>
    <div>
      <code>{value}</code>
      <button type="button" className="app-ui-button" onClick={copy}>Sao chép {label}</button>
      {feedback && <p role="status">{feedback}</p>}
    </div>
  </details>
}
