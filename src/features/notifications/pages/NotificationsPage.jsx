import { useEffect, useState } from 'react'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import NotificationsPanel from '../components/NotificationsPanel'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { useAuth } from '../../../app/providers/AuthContext'
import { useNotifications } from '../hooks/useNotifications'

export default function NotificationsPage() {
  const { user, activeRole, canAny } = useAuth()
  const [search, setSearch] = useState('')
  const [term, setTerm] = useState('')
  const [group, setGroup] = useState()
  useEffect(() => {
    const timer = setTimeout(() => setTerm(search.trim()), 300)
    return () => clearTimeout(timer)
  }, [search])

  const notifications = useNotifications(user.id, activeRole, true, { term, group })
  return <section className="notification-page">
    <Breadcrumb current="Thông báo" />
    <NotificationsPanel notifications={notifications} page={{ search, setSearch, group, setGroup }}
      canViewInstallations={canAny([P.INSTALLATIONS_VIEW])}
      canReviewReports={canAny([P.INSTALLATIONS_REVIEW])} canViewAlerts={canAny([P.ALERTS_VIEW, P.ALERTS_VIEW_RELATED])}
      canWorkOnJobs={canAny([P.INSTALLATIONS_WORK]) && canAny([P.INSTALLATION_JOBS_VIEW])}
      canViewAcceptance={canAny([P.INSTALLATION_ACCEPTANCE_VIEW])} />
  </section>
}
