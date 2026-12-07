import { useEffect, useState } from 'react'
import Breadcrumb from '../../components/Breadcrumb'
import NotificationsPanel from '../../components/app/NotificationsPanel'
import { PERMISSIONS as P } from '../../config/permissions'
import { useAuth } from '../../context/AuthContext'
import { useNotifications } from '../../services/api/useNotifications'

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
      canViewAcceptance={canAny([P.INSTALLATION_ACCEPTANCE_VIEW])} />
  </section>
}
