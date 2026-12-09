import { useRef } from 'react'
import Icon from '../../../shared/components/Icon'

export function ConsultationTools({ tools, activeTool, onSelect }) {
  const details = useRef(null)
  const trigger = useRef(null)
  function select(value) {
    details.current.open = false
    trigger.current.focus()
    onSelect(value)
  }
  return <details className="consultation-more" ref={details} onBlur={event => {
    if (event.relatedTarget && !event.currentTarget.contains(event.relatedTarget)) event.currentTarget.open = false
  }} onKeyDown={event => {
    if (event.key === 'Escape' && details.current.open) {
      event.preventDefault()
      details.current.open = false
      trigger.current.focus()
    }
  }}>
    <summary className="app-ui-button" ref={trigger}><Icon name="more" size={16} /> Thao tác khác</summary>
    <ul>{tools.map(option => <li key={option.value}>
      <button type="button" onClick={() => select(activeTool === option.value ? '' : option.value)}
        aria-pressed={activeTool === option.value}>{option.label}</button>
    </li>)}</ul>
  </details>
}

const consultationPhases = ['Phân công', 'Tư vấn', 'Khảo sát', 'Phương án', 'Hồ sơ lắp đặt']

export function ConsultationProgress({ admin, phase, approved, closed, depositComplete }) {
  const phases = admin ? [...consultationPhases.slice(0, 4), 'Đặt cọc', consultationPhases[4]] : consultationPhases
  return <ol className={`consultation-dashboard__progress${admin ? ' consultation-dashboard__progress--admin' : ''}`} aria-label="Tiến độ tư vấn">
    {phases.map((label, index) => {
      const complete = admin && index === 4 ? depositComplete : index < phase || (index === phase && approved)
      const current = index === phase && !complete && !closed
      return <li key={label} data-state={complete ? 'complete' : current ? 'current' : 'upcoming'}
        aria-current={current ? 'step' : undefined}>
        <span className="consultation-dashboard__step" aria-hidden="true">{complete ? '✓' : index + 1}</span>
        {label}
        {complete && <span className="sr-only"> (đã qua)</span>}
      </li>
    })}
  </ol>
}
