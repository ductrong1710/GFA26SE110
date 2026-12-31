import { useCallback, useEffect, useLayoutEffect, useRef, useState } from 'react'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { api } from '../../../shared/api/index'
import { session } from '../../../shared/api/session'
import { showToast } from '../../../shared/utils/toast'

const updates = new EventTarget()
const empty = { items: [], cursor: null, loading: true, error: null }

export function useNotifications(userId, role, open = false, { term = "", group } = {}) {
  const identity = `${session.identity()}:${userId}:${role}`
  const summary = useApiQuery(`notifications-summary:${identity}`,
    signal => api.get('/api/notifications', { feed: true, summary: true }, signal), Boolean(userId), 10000)
  const [filter, setFilter] = useState(false)
  const [feed, setFeed] = useState(null)
  const [mutation, setMutation] = useState(null)
  const current = useRef(null)
  const actor = useRef(null)
  const busy = useRef(null)
  const unreadOnly = open && filter
  const key = JSON.stringify([identity, unreadOnly, term, group])
  const visible = open && feed?.key === key ? feed : empty

  useLayoutEffect(() => {
    actor.current = identity
    return () => { actor.current = null }
  }, [identity])

  const loadPage = useCallback(async (state, cursor = null) => {
    if (state.request || current.current !== state) return
    const request = new AbortController()
    state.request = request
    setFeed(previous => ({ ...(cursor && previous?.key === state.key ? previous : empty),
      key: state.key, loading: true, error: null }))
    try {
      const page = await api.get('/api/notifications', {
        feed: true, unreadOnly: state.unreadOnly, term: state.term || undefined, group: state.group, ...cursor,
      }, request.signal)
      if (current.current !== state || request.signal.aborted) return
      if (!Array.isArray(page?.items)) throw new Error('Không thể đọc danh sách thông báo.')
      setFeed(previous => {
        const existing = cursor ? previous.items : []
        const ids = new Set(existing.map(item => item.id))
        const incoming = page.items.filter(item => !ids.has(item.id))
          .map(item => state.statuses.has(item.id) ? { ...item, status: state.statuses.get(item.id) } : item)
          .filter(item => !state.unreadOnly || item.status !== 'READ')
        return { items: [...existing, ...incoming], cursor: page.nextCursor, key: state.key, loading: false, error: null }
      })
    } catch {
      if (current.current === state && !request.signal.aborted)
        setFeed(previous => ({ ...previous, loading: false, error: true }))
    } finally {
      if (state.request === request) state.request = null
    }
  }, [])

  useEffect(() => {
    if (!open) {
      setFilter(false)
      setFeed(null)
      return
    }
    const state = { key, unreadOnly, term, group, request: null, statuses: new Map() }
    current.current = state
    void loadPage(state)
    return () => {
      current.current = null
      state.request?.abort()
    }
  }, [key, open, unreadOnly, term, group, loadPage])

  const { replaceData, reload } = summary
  useEffect(() => {
    function receive({ detail: { identity: changed, id, read, count } }) {
      if (changed !== identity) return
      if (Number.isInteger(count)) replaceData({ unreadCount: count })
      else reload()
      const state = current.current
      if (!state) return
      if (id === 'all' || (!read && state.unreadOnly)) {
        state.request?.abort()
        state.request = null
      }
      if (id === 'all') state.statuses.clear()
      else state.statuses.set(id, read ? 'READ' : 'UNREAD')
      if (!read && state.unreadOnly) {
        void loadPage(state)
        return
      }
      setFeed(previous => {
        if (previous?.key !== state.key) return previous
        if (id === 'all' && state.unreadOnly) return { ...previous, items: [], cursor: null, loading: false, error: null }
        const items = previous.items.map(item =>
          id === 'all' || item.id === id ? { ...item, status: read ? 'READ' : 'UNREAD' } : item)
        return { ...previous, items: state.unreadOnly ? items.filter(item => item.status !== 'READ') : items,
          loading: id === 'all' ? false : previous.loading }
      })
    }
    updates.addEventListener('change', receive)
    return () => updates.removeEventListener('change', receive)
  }, [identity, loadPage, reload, replaceData])

  async function markRead(id = 'all', read = true) {
    if (busy.current === identity) return
    busy.current = identity
    const signedIn = session.identity()
    setMutation({ identity, pending: id, error: '' })
    try {
      const path = id === 'all' ? '/api/notifications/read' : `/api/notifications/${id}/${read ? 'read' : 'unread'}`
      await api.request(path, { method: 'PATCH', toast: false })
      if (session.identity() !== signedIn) return
      const updated = await api.get('/api/notifications', { feed: true, summary: true }).catch(() => null)
      if (session.identity() !== signedIn) return
      updates.dispatchEvent(new CustomEvent('change', { detail: { identity, id, read, count: updated?.unreadCount } }))
      if (actor.current === identity) setMutation({ identity, pending: null, error: '' })
      showToast('success', id === 'all' ? 'Đã đánh dấu tất cả thông báo là đã đọc.'
        : read ? 'Đã đánh dấu thông báo là đã đọc.' : 'Đã đánh dấu thông báo là chưa đọc.')
    } catch (error) {
      if (actor.current === identity) setMutation({ identity, pending: null, error: error.message })
    } finally {
      if (busy.current === identity) busy.current = null
    }
  }

  const unreadCount = summary.data?.unreadCount
  const previousSummary = useRef(null)
  useEffect(() => {
    if (!Number.isInteger(unreadCount)) return
    const previous = previousSummary.current
    previousSummary.current = { identity, unreadCount }
    if (previous?.identity === identity && unreadCount > previous.unreadCount) {
      window.dispatchEvent(new Event('smartfarm:notification'))
    }
  }, [identity, unreadCount])
  return { ...visible, unreadOnly, setUnreadOnly: setFilter, unreadCount,
    hasUnread: unreadCount > 0 || (unreadCount == null && visible.items.some(item => item.status !== 'READ')),
    loadMore: () => { if (current.current && visible.cursor) void loadPage(current.current, visible.cursor) },
    retry: () => { if (current.current) void loadPage(current.current, visible.cursor) },
    markRead, pending: mutation?.identity === identity ? mutation.pending : null,
    mutationError: mutation?.identity === identity ? mutation.error : '' }
}
