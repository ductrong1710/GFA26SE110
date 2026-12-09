import { api } from '../../../shared/api'

export async function loadReportProducts(admin, signal) {
  if (!admin) return api.request('/api/consultations/rental-catalog', { signal })
  const products = await api.request('/api/admin/inventory/products', { signal })
  return products.filter(product => product.publicContentId).map(product => ({ ...product, id: product.publicContentId }))
}

export function saveReportDraft(path, body) {
  return api.request(path + '/draft', { method: 'PUT', retry: false, toast: false, body })
}

export function submitSurveyReport(path, body) {
  return api.request(path + '/submit', { method: 'POST', retry: false, toast: false, body })
}

export function reviewSurveyReport(path, body) {
  return api.request(path + '/review', { method: 'POST', retry: false, toast: false, body })
}
