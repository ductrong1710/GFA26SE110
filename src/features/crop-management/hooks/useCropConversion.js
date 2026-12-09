import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { endpoint } from '../constants/cropConversion.js'

export function useCropConversion(id) {
  const path = endpoint + '/' + id
  return useApiQuery(path, signal => api.request(path, { signal }), Boolean(id))
}
