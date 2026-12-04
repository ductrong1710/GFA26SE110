import { useContext } from 'react'
import { UNSAFE_DataRouterContext, useBeforeUnload, useBlocker } from 'react-router-dom'
import ManagementDialog from './ManagementDialog'

export default function ConsultationDraftGuard({ isDirty, title }) {
  const router = useContext(UNSAFE_DataRouterContext)
  useBeforeUnload(event => {
    if (!isDirty()) return
    event.preventDefault()
    event.returnValue = ''
  })
  return router ? <DraftRouteGuard isDirty={isDirty} title={title} /> : null
}

function DraftRouteGuard({ isDirty, title }) {
  const blocker = useBlocker(({ currentLocation, nextLocation }) =>
    currentLocation.pathname !== nextLocation.pathname && isDirty())
  if (blocker.state !== 'blocked') return null
  return <ManagementDialog title={title} closeLabel="Đóng cảnh báo" onClose={() => blocker.reset()}>
    <p>Dữ liệu đang nhập sẽ mất nếu bạn rời hồ sơ này.</p>
    <div className="consultation-filters">
      <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => blocker.reset()}>Tiếp tục nhập</button>
      <button type="button" className="app-ui-button" onClick={() => blocker.proceed()}>Rời hồ sơ</button>
    </div>
  </ManagementDialog>
}
