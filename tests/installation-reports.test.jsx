import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import InstallationReports from '../src/features/installations/components/InstallationReports'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
it.each([
  ['Duyệt kết quả lắp đặt', 'approve', 'Đã duyệt kết quả lắp đặt.'],
  ['Yêu cầu thực hiện lại lắp đặt', 'return', undefined],
])('uses approval feedback only for %s', async (label, action, toastMessage) => {
  const report = { id: 5, revision: 1, notes: 'Đã kiểm tra', devices: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') return { id: 3, revision: 6 }
    return path.endsWith('/5') ? report : { items: [report], pagination: { totalItems: 1 } }
  })
  const updated = vi.fn()
  render(<InstallationReports job={{ id: 3, revision: 5, status: 'OWNER_CONFIRMED' }} canReview onUpdated={updated} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 1' }))
  fireEvent.change(await screen.findByLabelText('Ghi chú quyết định'), { target: { value: 'Reviewed results' } })
  fireEvent.click(screen.getByRole('button', { name: label }))
  await screen.findByText('Đã lưu quyết định về lắp đặt.')
  const options = request.mock.calls.find(([path]) => path.endsWith('/' + action))[1]
  expect(options.toastMessage).toBe(toastMessage)
  expect(updated).toHaveBeenCalledWith({ id: 3, revision: 6 })
})
it('confirms the displayed report and current job revision, preserving evidence on failure', async () => {
  const row = { id: 5, revision: 1, notes: 'Devices tested', images: [{ contentType: 'image/png', dataBase64: btoa('photo') }], devices: [{ proposalLineId: 8, sensorNodeId: 2, installationLocation: 'North', accessoriesChecked: true, connectivityPassed: true, operationPassed: true, testResults: 'Reading received' }] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') throw new Error('Job changed. Reload the latest revision.')
    return path.endsWith('/5') ? row : { items: [row], pagination: { totalItems: 1 } }
  })
  render(<InstallationReports job={{ id: 3, revision: 5, status: 'REPORT_SUBMITTED' }} canConfirm onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 1' }))
  await screen.findByText('Reading received')
  expect(screen.getByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(screen.queryByLabelText('Thêm ảnh minh chứng')).toBeNull()
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'Handover received' } })
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận bàn giao' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Job changed'))
  expect(screen.getByLabelText('Ghi chú quyết định').value).toBe('Handover received')
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/confirm-handover', { method: 'POST', body: { expectedRevision: 5, reportId: 5, note: 'Handover received' } })
})
