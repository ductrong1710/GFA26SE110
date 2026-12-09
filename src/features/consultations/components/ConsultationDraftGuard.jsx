import { createContext, useContext, useLayoutEffect, useState } from 'react'
import { UNSAFE_DataRouterContext, useBeforeUnload, useBlocker } from 'react-router-dom'
import ManagementDialog from '../../../shared/components/ManagementDialog'

const GroupContext = createContext(null)

export function DraftGuardGroup({ children }) {
  const [drafts, setDrafts] = useState(() => new Set())
  const active = [...drafts]
  return <GroupContext.Provider value={setDrafts}>
    {active.length > 0 && <NavigationGuard isDirty={() => true} busy={active.some(draft => draft.busy)}
      title={active.length === 1 ? active[0].title : 'Công việc có thay đổi chưa lưu'} guardSearch />}
    {children}
  </GroupContext.Provider>
}

function GroupedGuard({ register, dirty, busy, title }) {
  useLayoutEffect(() => {
    if (!dirty) return
    const entry = { busy, title }
    register(previous => new Set(previous).add(entry))
    return () => register(previous => {
      const next = new Set(previous)
      next.delete(entry)
      return next
    })
  }, [register, dirty, busy, title])
  return null
}

export default function ConsultationDraftGuard(props) {
  const group = useContext(GroupContext)
  return group ? <GroupedGuard register={group} dirty={props.isDirty()} busy={props.busy} title={props.title} />
    : <NavigationGuard {...props} />
}

function NavigationGuard({ isDirty, title, message, guardSearch = false, busy = false }) {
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
