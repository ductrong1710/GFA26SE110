import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { endpoint } from '../utils/zoneExpansion.js'

export function useConsultationExpansion(id) {
  const path = endpoint + '/consultations/' + id
  return useApiQuery(path, signal => api.request(path, { signal, toast: false }), Boolean(id))
}
