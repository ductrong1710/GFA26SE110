import { Outlet } from 'react-router-dom'
import FloatingContactDock from '../../features/public/components/FloatingContactDock'

export default function PublicLayout() {
  return <><Outlet /><FloatingContactDock /></>
}
