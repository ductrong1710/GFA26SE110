import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import ServiceReportForm from '../src/features/service-jobs/components/ServiceReportForm'
import ServiceReports from '../src/features/service-jobs/components/ServiceReports'
import { toast } from 'react-toastify'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

test('submits explicit checks with the job revision and retains the draft on failure', async () => {
  const request = vi.spyOn(api, 'request').mockRejectedValue(new Error('Job changed. Reload the latest revision.'))
  render(<ServiceReportForm job={{ id: 8, revision: 4 }} onSaved={vi.fn()} />)
  for (const [label, value] of [['Nguyên nhân', 'Loose connector'], ['Công việc đã thực hiện', 'Reconnected cable'], ['Linh kiện đã sử dụng', 'None'], ['Kết quả kiểm tra', 'Power restored'], ['Ghi chú', 'Operation still fails']])
    fireEvent.change(screen.getByLabelText(label), { target: { value } })
  fireEvent.change(screen.getByLabelText('Kết nối'), { target: { value: 'true' } })
  fireEvent.change(screen.getByLabelText('Vận hành'), { target: { value: 'false' } })
  const handover = within(screen.getByRole('group', { name: 'Biên bản bàn giao dịch vụ đã ký' }))
  fireEvent.change(handover.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
  await handover.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo dịch vụ' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Job changed'))
  expect(screen.getByLabelText('Nguyên nhân').value).toBe('Loose connector')
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reports', { method: 'POST', toastMessage: 'Đã gửi báo cáo dịch vụ.', body: {
    expectedRevision: 4, cause: 'Loose connector', work: 'Reconnected cable', components: 'None', testResults: 'Power restored',
    notes: 'Operation still fails', connectivityPassed: true, operationPassed: false, images: [], signedHandover: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }],
  } })
})

const report = { id: 5, revision: 2, cause: 'Loose connector', work: 'Reconnected cable', components: 'None', testResults: 'Reading received',
  notes: 'Retested', connectivityPassed: true, operationPassed: true, images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] }

test('owner must reopen the latest report after a conflict and notes stay with their version', async () => {
  let reports = [report]
  const job = { id: 8, revision: 5, status: 'REPORT_SUBMITTED' }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') {
      reports = [{ ...report, id: 6, revision: 3 }, report]
      throw Object.assign(new Error('Job changed. Reload the latest revision.'), { status: 409 })
    }
    if (path === '/api/service-jobs/8') return { ...job, revision: 6 }
    return reports.find(row => path.endsWith('/' + row.id)) ?? { items: reports, pagination: { totalItems: reports.length } }
  })
  const view = render(<ServiceReports job={job} canConfirm onUpdated={updated =>
    view.rerender(<ServiceReports job={updated} canConfirm onUpdated={vi.fn()} />)} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 2' }))
  await screen.findByText('Reading received')
  expect(screen.getByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(screen.queryByLabelText('Thêm ảnh minh chứng')).toBeNull()
  fireEvent.change(screen.getByLabelText('Ghi chú quyết định'), { target: { value: 'Đã xác nhận nghiệm thu' } })
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận nghiệm thu' }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Job changed'))
  expect(screen.getByLabelText('Ghi chú quyết định').value).toBe('Đã xác nhận nghiệm thu')
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/confirm-operation', { method: 'POST', body: { expectedRevision: 5, reportId: 5, note: 'Đã xác nhận nghiệm thu' } })
  expect(screen.getByLabelText('Ghi chú quyết định').matches(':disabled')).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: 'Đọc lại công việc và danh sách báo cáo' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 3' }))
  expect((await screen.findByLabelText('Ghi chú quyết định')).value).toBe('')
  fireEvent.click(screen.getByRole('button', { name: 'Xem phiên bản báo cáo 2' }))
  expect(await screen.findByText('Ghi chú nháp của phiên bản này: Đã xác nhận nghiệm thu')).toBeTruthy()
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1)
})

test('administrator can return failed checks but cannot approve them or review an older report', async () => {
  const failed = { ...report, operationPassed: false }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/5') ? failed : path.endsWith('/4') ? { ...failed, id: 4, revision: 1 }
    : { items: [failed, { id: 4, revision: 1 }], pagination: { totalItems: 2 } })
  render(<ServiceReports job={{ id: 8, revision: 6, status: 'OWNER_CONFIRMED' }} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 2' }))
  expect((await screen.findByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).disabled).toBe(true)
  expect(screen.getByRole('button', { name: 'Yêu cầu làm lại dịch vụ' }).disabled).toBe(false)
  expect(screen.getByText('Thiếu biên bản bàn giao đã ký.')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Xem phiên bản báo cáo 1' }))
  await screen.findByRole('heading', { name: 'Phiên bản báo cáo 1' })
  expect(screen.queryByRole('button', { name: 'Yêu cầu thực hiện lại dịch vụ' })).toBeNull()
})


test.each([[true, 'Đã ghi nhận thay thế thiết bị.'], [false, 'Đã ghi nhận quyết định xử lý.']])(
  'approval uses the committed replacement history (replacement added: %s)', async (added, message) => {
    const job = { id: 8, revision: 6, status: 'OWNER_CONFIRMED', replacements: [{ id: 2 }] }
    const notify = vi.spyOn(toast, 'success').mockImplementation(() => {})
    vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
      if (options.method === 'POST') {
        expect(options.toastMessage).toBe('')
        return { ...job, replacements: added ? [...job.replacements, { id: 3 }] : job.replacements }
      }
      return path.endsWith('/5') ? { ...report, paperworkJson: JSON.stringify(report.images) } : { items: [report], pagination: { totalItems: 1 } }
    })
    render(<ServiceReports job={job} canReview onUpdated={vi.fn()} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 2' }))
    fireEvent.change(await screen.findByLabelText('Ghi chú quyết định'), { target: { value: 'Approved' } })
    fireEvent.click(screen.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' }))
    await vi.waitFor(() => expect(notify).toHaveBeenCalledWith(message))
  })
