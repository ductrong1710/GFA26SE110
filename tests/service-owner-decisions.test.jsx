import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import ServicePlan from '../src/components/app/ServicePlan'
import ServiceReports from '../src/components/app/ServiceReports'
import { api } from '../src/services/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const job = { id: 8, revision: 7, status: 'IN_PROGRESS' }
const plan = { id: 12, version: 2, status: 'AWAITING_OWNER', totalVnd: 500000, priceLinesJson: '[]', evidenceJson: '{}' }
function quoteSetup(plans = [plan], error) {
  const updated = vi.fn()
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') {
      if (error) throw error
      return [{ ...plan, status: options.body.approve ? 'APPROVED' : 'REJECTED' }]
    }
    if (path.endsWith('/supply-requests')) return []
    if (path === '/api/service-jobs/8') return { ...job, revision: 8 }
    return plans
  })
  render(<ServicePlan job={job} canConfirm onUpdated={updated} />)
  return { request, updated }
}
test.each([[true, "Đồng ý chi phí dịch vụ"], [false, "Từ chối báo giá"]])('owner decides the displayed quote version: %s', async (approve, label) => {
  const { request, updated } = quoteSetup()
  await screen.findByRole('form', { name: "Chủ nông trại duyệt chi phí" })
  expect(screen.getByText(/(?:Đây là bước duyệt chi phí, chưa phải nghiệm thu\. Không thanh toán trực tuyến tại đây\. Báo giá thay đổi cần được duyệt lại\.)/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText("Ghi chú duyệt chi phí"), { target: { value: '  Reviewed this version  ' } })
  fireEvent.click(screen.getByRole('button', { name: label }))
  await vi.waitFor(() => expect(updated).toHaveBeenCalledWith({ ...job, revision: 8 }))
  expect(request).toHaveBeenCalledWith('/api/operations/service-plans/12/owner-decision', { method: 'POST', body: { expectedRevision: 7, approve, note: 'Reviewed this version' } })
  expect(screen.queryByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toBeNull()
})
test.each(['APPROVED', 'REJECTED', 'SUPERSEDED'])('historical %s quotes cannot be approved again', async status => {
  quoteSetup([{ ...plan, status }])
  await screen.findByText(/Phương án #12/)
  expect(screen.queryByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toBeNull()
})
test('zero-cost plan does not request cost consent', async () => {
  quoteSetup([{ ...plan, totalVnd: 0, status: 'APPROVED' }])
  await screen.findByText(/Phương án #12/)
  expect(screen.queryByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toBeNull()
})
test('stale quote freezes the decision, retains note and never resends on reload', async () => {
  const { request } = quoteSetup([plan], Object.assign(new Error('Quote changed'), { status: 409 }))
  fireEvent.change(await screen.findByLabelText("Ghi chú duyệt chi phí"), { target: { value: 'My quote decision' } })
  fireEvent.click(screen.getByRole('button', { name: "Đồng ý chi phí dịch vụ" }))
  await screen.findByText('Quote changed')
  expect(screen.getByLabelText("Ghi chú duyệt chi phí").value).toBe('My quote decision')
  expect(screen.getByRole('button', { name: "Đồng ý chi phí dịch vụ" }).closest('fieldset').disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: "Tải lại công việc và phương án; bỏ bản nháp xét duyệt" }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/service-jobs/8'))
  expect(request.mock.calls.filter(([, o]) => o?.method === 'POST')).toHaveLength(1)
})
const report = { id: 5, revision: 3, planId: 12, cause: 'Connector', work: 'Repaired', testResults: 'Retested', connectivityPassed: true, operationPassed: true }
function reportSetup(status, latestPlan = { id: 12, status: 'EXECUTED' }, error) {
  const updated = vi.fn()
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') {
      if (error) throw error
      return { ...job, status: path.endsWith('request-rework') ? 'REWORK' : 'OWNER_CONFIRMED' }
    }
    return path.endsWith('/5') ? report : { items: [report], pagination: { totalItems: 1 } }
  })
  render(<ServiceReports job={{ ...job, status, latestPlan }} canConfirm onUpdated={updated} />)
  return { request, updated }
}
test.each(['REPORT_SUBMITTED', 'OWNER_CONFIRMED'])('owner requests rework before closure from %s', async status => {
  const { request, updated } = reportSetup(status)
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 3" }))
  fireEvent.change(await screen.findByLabelText("Ghi chú quyết định"), { target: { value: 'Device still fails intermittently' } })
  fireEvent.click(screen.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }))
  await vi.waitFor(() => expect(updated).toHaveBeenCalledWith(expect.objectContaining({ status: 'REWORK' })))
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/request-rework', { method: 'POST', body: { expectedRevision: 7, reportId: 5, note: 'Device still fails intermittently' } })
  expect(screen.queryByRole('button', { name: "Phê duyệt kết quả dịch vụ" })).toBeNull()
})
test('owner confirms matching execution, leaving closure to Admin', async () => {
  const { updated } = reportSetup('REPORT_SUBMITTED')
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 3" }))
  fireEvent.change(await screen.findByLabelText("Ghi chú quyết định"), { target: { value: 'Verified operation' } })
  fireEvent.click(screen.getByRole('button', { name: "Xác nhận nghiệm thu" }))
  await vi.waitFor(() => expect(updated).toHaveBeenCalledWith(expect.objectContaining({ status: 'OWNER_CONFIRMED' })))
})
test('report for an older execution cannot be confirmed, but may be returned', async () => {
  reportSetup('REPORT_SUBMITTED', { id: 13, status: 'APPROVED' })
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 3" }))
  expect((await screen.findByRole('button', { name: "Xác nhận nghiệm thu" })).disabled).toBe(true)
  expect(screen.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }).disabled).toBe(false)
})
test('revoked Owner access freezes report decision without losing the note', async () => {
  reportSetup('REPORT_SUBMITTED', { id: 12, status: 'EXECUTED' }, Object.assign(new Error('Access revoked'), { status: 403 }))
  fireEvent.click(await screen.findByRole('button', { name: "Xem phiên bản báo cáo 3" }))
  fireEvent.change(await screen.findByLabelText("Ghi chú quyết định"), { target: { value: 'Keep my note' } })
  fireEvent.click(screen.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }))
  await screen.findByText('Access revoked')
  expect(screen.getByLabelText("Ghi chú quyết định").value).toBe('Keep my note')
  expect(screen.getByRole('button', { name: "Yêu cầu làm lại dịch vụ" }).closest('fieldset').disabled).toBe(true)
})

test('quote access denied exposes no decision form', async () => {
  vi.spyOn(api, 'request').mockRejectedValue(Object.assign(new Error('Outside your farm'), { status: 403 }))
  render(<ServicePlan job={job} canConfirm onUpdated={vi.fn()} />)
  await screen.findByText('Outside your farm')
  expect(screen.queryByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toBeNull()
})
test('a new quote version clears the previous decision draft', async () => {
  let current = plan
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/supply-requests') ? [] : [current])
  const view = render(<ServicePlan job={job} canConfirm onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Ghi chú duyệt chi phí"), { target: { value: 'For version two only' } })
  current = { ...plan, id: 13, version: 3, totalVnd: 700000 }
  view.rerender(<ServicePlan job={{ ...job, revision: 8 }} canConfirm onUpdated={vi.fn()} />)
  await screen.findByText("Duyệt chi phí cho phiên bản phương án 3")
  expect(screen.getByLabelText("Ghi chú duyệt chi phí").value).toBe('')
  expect(screen.getByRole('button', { name: "Đồng ý chi phí dịch vụ" }).disabled).toBe(true)
})
test('double submit sends a single pending quote decision', async () => {
  let finish
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') return new Promise(resolve => { finish = resolve })
    if (path.endsWith('/supply-requests')) return []
    if (path === '/api/service-jobs/8') return { ...job, revision: 8 }
    return [plan]
  })
  render(<ServicePlan job={job} canConfirm onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Ghi chú duyệt chi phí"), { target: { value: 'Accept quote' } })
  const button = screen.getByRole('button', { name: "Đồng ý chi phí dịch vụ" })
  fireEvent.click(button)
  fireEvent.click(button)
  expect(request.mock.calls.filter(([, o]) => o?.method === 'POST')).toHaveLength(1)
  finish([{ ...plan, status: 'APPROVED' }])
  await vi.waitFor(() => expect(screen.queryByRole('form', { name: "Chủ nông trại duyệt chi phí" })).toBeNull())
})
