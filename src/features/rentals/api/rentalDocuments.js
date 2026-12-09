import { api } from '../../../shared/api'

export const loadPdf = (url, signal) => api.request(url, { signal, responseType: 'blob' })
