const pending = new Map()
export function workflowRequestKey(path, method, body, actor) {
  if (!['POST', 'PUT'].includes(method.toUpperCase()) || !(/^\/api\/(service-jobs\/|device-incidents|maintenance-schedules|operations\/service-)/.test(path) || path.includes('/reschedule-requests'))) return null
  const text = JSON.stringify([actor, path, method, body])
  let hash = 2166136261
  for (let i = 0; i < text.length; i++) hash = Math.imul(hash ^ text.charCodeAt(i), 16777619)
  const storage = `mf03-command:${actor}:${hash >>> 0}:${text.length}`
  let key = pending.get(storage)
  try { key ||= sessionStorage.getItem(storage) } catch { /* Storage can be disabled. */ }
  key ||= globalThis.crypto?.randomUUID?.() ?? `command-${Date.now()}-${Math.random().toString(36).slice(2)}`
  pending.set(storage, key)
  try { sessionStorage.setItem(storage, key) } catch { /* Only opaque keys, never evidence or credentials. */ }
  return { key, storage }
}
export function completeWorkflowRequest(command) {
  pending.delete(command.storage)
  try { sessionStorage.removeItem(command.storage) } catch { /* Optional persistence. */ }
}
