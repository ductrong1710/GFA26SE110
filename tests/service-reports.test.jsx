import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import ServiceReportForm from '../src/components/app/ServiceReportForm'
import ServiceReports from '../src/components/app/ServiceReports'
import { toast } from 'react-toastify'
import { api } from '../src/services/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

test('submits explicit checks with the job revision and retains the draft on failure', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options = {}) => { if (options.method === 'POST') throw Object.assign(new Error('Job changed. Reload the latest revision.'), { status: 409 }); return [] })
  render(<ServiceReportForm job={{ id: 8, revision: 4, status: 'IN_PROGRESS' }} plan={{ id: 12, version: 2, status: 'EXECUTED' }} onSaved={vi.fn()} />)
  for (const [label, value] of [["Nguyên nhân", 'Loose connector'], ["Công việc đã thực hiện", 'Reconnected cable'], ["Linh kiện đã sử dụng", 'None'], ["Kết quả kiểm tra", 'Power restored'], ["Ghi chú", 'Operation still fails']])
    fireEvent.change(screen.getByLabelText(label), { target: { value } })
  fireEvent.change(screen.getByLabelText("Kết nối"), { target: { value: 'true' } })
  fireEvent.change(screen.getByLabelText("Vận hành"), { target: { value: 'false' } })
  const handover = within(screen.getByRole('group', { name: "Biên bản bàn giao dịch vụ đã ký" }))
  fireEvent.change(handover.getByLabelText("Thêm ảnh bằng chứng"), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
  await handover.findByAltText("Ảnh bằng chứng 1")
  await vi.waitFor(() => expect(screen.getByRole('button', { name: "Gửi báo cáo dịch vụ" }).closest('fieldset').disabled).toBe(false))
  fireEvent.click(screen.getByRole('button', { name: "Gửi báo cáo dịch vụ" }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Job changed'))
  expect(screen.getByLabelText("Nguyên nhân").value).toBe('Loose connector')
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reports', { method: 'POST', toastMessage: "Đã gửi báo cáo dịch vụ.", body: {
    expectedRevision: 4, planId: 12, workKind: 'DOCUMENTATION', cause: 'Loose connector', work: 'Reconnected cable', components: 'None', testResults: 'Power restored',
    notes: 'Operation still fails', connectivityPassed: true, operationPassed: false, images: [], signedHandover: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }],
  } })
})

const report = { planId: 12, confirmedAt: '2026-11-18T00:00:00Z', id: 5, revision: 2, cause: 'Loose connector', work: 'Reconnected cable', components: 'None', testResults: 'Reading received',
  notes: 'Retested', connectivityPassed: true, operationPassed: true, images: [{ contentType: 'image/png', dataBase64: btoa('photo') }] }

test('owner confirms the displayed latest report and preserves evidence and note on conflict', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') throw Object.assign(new Error('Job changed. Reload the latest revision.'), { status: 409 })
    return path.endsWith('/5') ? report : { items: [report], pagination: { totalItems: 1 } }
  })
  render(<ServiceReports job={{ id: 8, revision: 5, status: 'REPORT_SUBMITTED', latestPlan: { id: 12, status: 'EXECUTED' } }} canConfirm onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 2" }))
  await screen.findByText('Reading received')
  expect(screen.getByAltText("Ảnh bằng chứng 1")).toBeTruthy()
  expect(screen.queryByLabelText("Thêm ảnh bằng chứng")).toBeNull()
  fireEvent.change(screen.getByLabelText("Ghi chú quyết định"), { target: { value: "Đã xác nhận nghiệm thu" } })
  fireEvent.click(screen.getByRole('button', { name: "Xác nhận nghiệm thu" }))
  expect(await screen.findByRole('alert')).toHaveProperty('textContent', expect.stringContaining('Job changed'))
  expect(screen.getByLabelText("Ghi chú quyết định").value).toBe("Đã xác nhận nghiệm thu")
  expect(screen.getByRole('button', { name: "Xác nhận nghiệm thu" }).closest('fieldset').disabled).toBe(true)
  expect(screen.getByRole('button', { name: "Tải lại công việc và báo cáo mới nhất; bỏ bản nháp quyết định" })).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/confirm-operation', { method: 'POST', body: { expectedRevision: 5, reportId: 5, note: "Đã xác nhận nghiệm thu" } })
})

test('administrator can return failed checks but cannot approve them or review an older report', async () => {
  const failed = { ...report, operationPassed: false }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/5') ? failed : path.endsWith('/4') ? { ...failed, id: 4, revision: 1 }
    : { items: [failed, { id: 4, revision: 1 }], pagination: { totalItems: 2 } })
  render(<ServiceReports job={{ id: 8, revision: 6, status: 'OWNER_CONFIRMED', latestPlan: { id: 12, status: 'EXECUTED' } }} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 2" }))
  expect((await screen.findByRole('button', { name: "Phê duyệt kết quả dịch vụ" })).disabled).toBe(true)
  expect(screen.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }).disabled).toBe(false)
  fireEvent.click(screen.getByRole('button', { name: "Xem phiên bản báo cáo 1" }))
  await screen.findByRole('heading', { name: 'Phiên bản báo cáo 1' })
  expect(screen.queryByRole('button', { name: "Yêu cầu làm lại dịch vụ" })).toBeNull()
})


test.each([[true, "Đã ghi nhận quyết định dịch vụ."], [false, "Đã ghi nhận quyết định dịch vụ."]])(
  'approval only records acceptance; replacement was applied during execution (legacy extra history: %s)', async (added, message) => {
    const job = { id: 8, revision: 6, status: 'OWNER_CONFIRMED', latestPlan: { id: 12, status: 'EXECUTED' }, replacements: [{ id: 2 }] }
    const notify = vi.spyOn(toast, 'success').mockImplementation(() => {})
    vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
      if (options.method === 'POST') {
        expect(options.toastMessage).toBe('')
        return { ...job, replacements: added ? [...job.replacements, { id: 3 }] : job.replacements }
      }
      return path.endsWith('/5') ? report : { items: [report], pagination: { totalItems: 1 } }
    })
    render(<ServiceReports job={job} canReview onUpdated={vi.fn()} />)
    fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 2" }))
    fireEvent.change(await screen.findByLabelText("Ghi chú quyết định"), { target: { value: "Đã duyệt" } })
    fireEvent.click(screen.getByRole('button', { name: "Phê duyệt kết quả dịch vụ" }))
    await vi.waitFor(() => expect(notify).toHaveBeenCalledWith(message))
  })
