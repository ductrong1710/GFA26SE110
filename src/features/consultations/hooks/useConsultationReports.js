import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'

export function useConsultationReports(id, enabled = true, focusReportId = null) {
  return useApiQuery('online-report:' + id + ':' + (focusReportId ?? ''), signal => api.request('/api/consultations/' + id + '/online-report', { signal, query: focusReportId ? { focusReportId } : undefined }), enabled)
}
