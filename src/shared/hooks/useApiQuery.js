import { useCallback, useEffect, useEffectEvent, useRef, useState } from 'react'
import { session } from '../api/session'

export function useApiQuery(key, load, enabled = true, pollInterval = 0, { keepDataOnReload = false, paused = false, stopOnEmptyList = false } = {}) {
  const [result, setResult] = useState({ key: null, data: null, loading: enabled, error: null })
  const [revision, setRevision] = useState(0)
  const resourceKey = `${session.identity()}:${key}:`
  const requestKey = resourceKey + revision
  const matches = previous => previous.key === requestKey ||
    (keepDataOnReload && previous.key?.slice(0, previous.key.lastIndexOf(':') + 1) === resourceKey)
  const run = useEffectEvent(load)
  const reload = useCallback(() => setRevision(value => value + 1), [])
  const replacement = useRef(0)
  const replaceData = useCallback(data => {
    replacement.current++
    setResult(previous => ({
      key: requestKey,
      data: typeof data === 'function' ? data(previous.key === requestKey ? previous.data : null) : data,
      loading: false,
      error: null,
    }))
  }, [requestKey])
  useEffect(() => {
    // Keep the matching snapshot mounted while a hidden tab suspends network activity.
    if (!enabled || paused) return
    const controller = new AbortController()
    let timer
    const fetchData = async () => {
      const before = replacement.current
      const isCurrent = () => !controller.signal.aborted && before === replacement.current
      let poll = pollInterval > 0
      try {
        const data = await run(controller.signal)
        if (isCurrent()) {
          setResult({ key: requestKey, data, loading: false, error: null })
          if (stopOnEmptyList && Array.isArray(data) && !data.length) poll = false
        }
      } catch (error) {
        if (isCurrent()) setResult(previous => ({ key: requestKey,
          data: matches(previous) ? previous.data : null, loading: false, error }))
      } finally {
        if (!controller.signal.aborted && poll) timer = setTimeout(() => {
          // Poll only while visible; preserve the last snapshot during refresh.
          if (document.visibilityState === 'hidden') scheduleVisibleCheck()
          else fetchData()
        }, pollInterval)
      }
    }
    const scheduleVisibleCheck = () => {
      if (controller.signal.aborted) return
      timer = setTimeout(() => {
        if (document.visibilityState === 'hidden') scheduleVisibleCheck()
        else fetchData()
      }, pollInterval)
    }
    fetchData()
    return () => { controller.abort(); clearTimeout(timer) }
    // The serialized key describes the request; caller closures are deliberately not dependencies.
  }, [requestKey, enabled, paused, pollInterval, keepDataOnReload, stopOnEmptyList])
  const { data, loading, error } = enabled && matches(result) ? result : { data: null, loading: enabled, error: null }
  return { data, loading, error, reload, replaceData }
}
