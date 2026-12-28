import { useEffect, useState } from 'react'
import { shortIdentifier } from '../utils/deviceIdentifier.js'

export function DeviceIdentifier({ label, value, ambiguous = false, inline = false }) {
  const [status, setStatus] = useState('')
  const copied = status === 'copied'
  const feedback = copied ? 'Đã sao chép.' : status === 'error'
    ? (inline ? 'Hãy chọn và sao chép mã thủ công.' : 'Không thể sao chép tự động. Hãy chọn và sao chép mã bên dưới.')
    : ''
  useEffect(() => {
    if (!inline || !copied) return
    const timer = setTimeout(() => setStatus(''), 2000)
    return () => clearTimeout(timer)
  }, [inline, copied])
  if (!value) return null
  const preview = ambiguous ? value : shortIdentifier(value)
  async function copy() {
    try {
      await navigator.clipboard.writeText(value)
      setStatus('copied')
    } catch {
      setStatus('error')
    }
  }
  if (inline) return <div className="device-identifier-inline">
    <code title={value}>{status === 'error' ? value : preview}</code>
    <button type="button" title={feedback || 'Sao chép ' + label} aria-label={'Sao chép ' + label + ' ' + value} onClick={copy}>
      <svg width="17" height="17" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden="true">
        {copied ? <path d="m4 12 5 5L20 6" /> : <>
          <rect x="8" y="8" width="13" height="13" rx="2" />
          <path d="M15 5V4a1 1 0 0 0-1-1H5a2 2 0 0 0-2 2v9a1 1 0 0 0 1 1h1" />
        </>}
      </svg>
    </button>
    <span role="status" className={copied ? 'sr-only' : undefined}>{feedback}</span>
  </div>
  return <details className="installation-test-identifier" onToggle={event => { if (!event.currentTarget.open) setStatus('') }}>
    <summary aria-label={label + ' ' + value}>{label} <code>{preview}</code></summary>
    <div>
      <code>{value}</code>
      <button type="button" className="app-ui-button" onClick={copy}>Sao chép {label}</button>
      {feedback && <p role="status">{feedback}</p>}
    </div>
  </details>
}
