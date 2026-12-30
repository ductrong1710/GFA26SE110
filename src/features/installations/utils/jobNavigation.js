// Only list filters belong on the queue. Work area and zone belong to the job.
export function jobSearch(params, { work, zone } = {}) {
  const next = new URLSearchParams()
  for (const key of ['page', 'search', 'group', 'status']) {
    if (params.has(key)) next.set(key, params.get(key))
  }
  if (work) next.set('work', work)
  if (zone) next.set('zone', zone)
  return next.size ? '?' + next : ''
}
