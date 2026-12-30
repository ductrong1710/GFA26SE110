import { positiveRouteNumber } from '../../../shared/utils/routeParams'

const root = '/app/farms'

function contextQuery(params, keys) {
  const query = new URLSearchParams()
  for (const key of keys) {
    const value = positiveRouteNumber(params.get(key))
    if (value && (key === 'zoneId' || value > 1)) query.set(key, value)
  }
  return query
}

export function farmListCrumb(params) {
  const query = contextQuery(params, ['page'])
  return { to: root + (query.size ? '?' + query : ''), label: 'Nông trại và khu vực' }
}

export function farmCrumb(id, name, params) {
  const query = new URLSearchParams({ farmId: id })
  for (const [key, value] of contextQuery(params, ['page', 'zoneId', 'surveyPage'])) query.set(key, value)
  return { to: root + '?' + query, label: name || 'Nông trại #' + id }
}

export function farmSurveyPath(farmId, consultationId, params) {
  const query = contextQuery(params, ['page', 'zoneId', 'surveyPage'])
  return root + '/' + farmId + '/surveys/' + consultationId + (query.size ? '?' + query : '')
}
