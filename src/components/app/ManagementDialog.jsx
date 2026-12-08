import { useEffect, useId, useRef } from 'react'
import '../../styles/management.css'

export default function ManagementDialog({ title, description, onClose, children, drawer = false, className = '',
  initialFocusRef, fallbackFocusRef, closeDisabled = false, closeLabel = 'Đóng hộp thoại', closeIcon = '×',
  'aria-describedby': describedBy }) {
  const ref = useRef(null)
  const titleId = useId()
  useEffect(() => {
    const dialog = ref.current
    const previous = document.activeElement
    const fallback = fallbackFocusRef?.current
    dialog.showModal()
    initialFocusRef?.current?.focus()
    return () => {
      dialog.close()
      if (previous?.isConnected && previous !== document.body) previous.focus({ preventScroll: true })
      else if (fallback?.isConnected) fallback.focus()
    }
  }, [initialFocusRef, fallbackFocusRef])
  return <dialog ref={ref} className={`app-ui management-dialog${drawer ? ' management-drawer' : ''} ${className}`}
    aria-labelledby={titleId} aria-describedby={describedBy}
    onCancel={(event) => { event.preventDefault(); onClose() }}>
    <header>{description ? <div><h2 id={titleId}>{title}</h2><p>{description}</p></div> : <h2 id={titleId}>{title}</h2>}
      <button className="app-ui-button" type="button" onClick={onClose} disabled={closeDisabled} aria-label={closeLabel}>{closeIcon}</button>
    </header>
    {children}
  </dialog>
}

