import '../styles/app-ui.css'
import { useLocation } from 'react-router-dom'
import { getCurrentNavigationItem, getNavigationForRole } from '../../app/config/navigation'
import { useAuth } from '../../app/providers/AuthContext'
import Breadcrumb from '../components/Breadcrumb'
import PageTitle from './PageTitle'

export default function PageHeader({ title, description, eyebrow, breadcrumbs, actions, className = '', ...props }) {
  const location = useLocation()
  const { activeRole, canAny } = useAuth()
  const currentPage = getCurrentNavigationItem(getNavigationForRole(activeRole, canAny), location.pathname)
  const hasTopbarTitle = currentPage?.label.trim().toLocaleLowerCase() === title?.trim().toLocaleLowerCase()
  return <header {...props} className={`app-ui app-ui-page-header ${className}`}>
    <div className="app-ui-page-heading">
      {breadcrumbs && <Breadcrumb parents={breadcrumbs} current={title} />}
      {eyebrow && <p className="app-ui-eyebrow">{eyebrow}</p>}
      {breadcrumbs ? <PageTitle className="app-ui-sr-only">{title}</PageTitle> : !hasTopbarTitle && <PageTitle>{title}</PageTitle>}
      {description && <p className="app-ui-description">{description}</p>}
    </div>
    {actions && <div className="app-ui-actions">{actions}</div>}
  </header>
}
