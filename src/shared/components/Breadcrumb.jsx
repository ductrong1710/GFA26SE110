import { Link } from 'react-router-dom'
import { createContext, useContext } from 'react'
import { createPortal } from 'react-dom'
import Icon from './Icon'
import '../styles/breadcrumb.css'

export const BreadcrumbTarget = createContext(null)

export default function Breadcrumb({ parents = [], current, inline = false }) {
  const target = useContext(BreadcrumbTarget)
  const trail = <nav className="smartfarm-breadcrumb" aria-label="Đường dẫn">
    <ol>
      {parents.map(({ to, label, accessibleLabel, state }) => <li key={to}>
        <Link to={to} state={state} title={label} aria-label={accessibleLabel}>{label}</Link>
        <span aria-hidden="true"><Icon name="chevron" size={12} /></span>
      </li>)}
      <li aria-current="page" title={typeof current === 'string' ? current : undefined}><span>{current}</span></li>
    </ol>
  </nav>
  return !inline && target ? createPortal(trail, target) : trail
}
