import { useContext } from 'react'
import { UNSAFE_DataRouterContext, useBeforeUnload, useBlocker } from 'react-router-dom'
import ManagementDialog from './ManagementDialog'

export default function ConsultationDraftGuard({ isDirty, title, message, guardSearch = false, busy = false }) {
  const router = useContext(UNSAFE_DataRouterContext)
  useBeforeUnload(event => {
    if (!isDirty()) return
    event.preventDefault()
    event.returnValue = ''
  })
  return router ? <DraftRouteGuard {...{ isDirty, title, message, guardSearch, busy }} /> : null
}

function DraftRouteGuard({ isDirty, title, message, guardSearch, busy }) {
  const blocker = useBlocker(({ currentLocation, nextLocation }) =>
    (currentLocation.pathname !== nextLocation.pathname || (guardSearch && currentLocation.search !== nextLocation.search)) && isDirty())
  if (blocker.state !== 'blocked') return null
  const Actions = message ? 'footer' : 'div'
  return <ManagementDialog title={title} description={message} closeLabel="Đóng cảnh báo" onClose={() => blocker.reset()}>
    {!message && <p>Dữ liệu đang nhập sẽ mất nếu bạn rời hồ sơ này.</p>}
    <Actions className={message ? undefined : 'consultation-filters'}>
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => blocker.reset()}>Tiếp tục nhập</button>
      <button type="button" className="app-ui-button" disabled={busy} onClick={() => blocker.proceed()}>Rời hồ sơ</button>
    </Actions>
  </ManagementDialog>
}
