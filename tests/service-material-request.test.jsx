import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceMaterialRequests from '../src/features/service-jobs/components/ServiceMaterialRequests'
import { validateDraft } from '../src/features/service-jobs/utils/serviceMaterialDraft'
import { api } from '../src/shared/api'

vi.mock('../src/app/providers/AuthContext', () => ({ useAuth: () => ({ activeRole: 'Technician', canAny: () => true }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })

test.each([
  ['QuantityPending', 'Chờ duyệt số lượng', null],
  ['QuantityReturned', 'Cần sửa số lượng', 'Gửi lại đề nghị'],
  ['QuantityApproved', 'Đã giữ lượng · Chờ khai serial', 'Gửi danh sách serial'],
  ['IssuePending', 'Chờ duyệt xuất kho', null],
  ['IssueReturned', 'Đã giữ lượng · Cần khai lại serial', 'Gửi danh sách serial'],
  ['Issued', 'Đã xuất kho', null],
  ['Cancelled', 'Đã hủy', null],
])('shows the assigned technician the permitted action for %s', async (status, label, action) => {
  const product = { productId: 2, title: 'Cảm biến', sku: 'CB-02' }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/products') ? [product] : {
    id: 1, status, versions: [{ version: 1, reason: 'Kiểm tra thiết bị.', submittedById: 3,
      submittedAt: '2026-12-08T02:00:00Z', lines: [{ ...product, quantity: 1, serials: [] }] }],
  })
  render(<MemoryRouter initialEntries={['/app/service-jobs/9?materials=1']}>
    <ServiceMaterialRequests userId={3} job={{ id: 9, status: 'IN_PROGRESS', farmId: 1, deviceCode: 'GW-09' }}
      parent={{ to: '/app/service-jobs', label: 'Công việc' }} jobUrl="/app/service-jobs/9" /></MemoryRouter>)
  await screen.findByText(label, { exact: true })
  if (action) await screen.findByRole('button', { name: action })
  else expect(screen.queryByRole('button', { name: /Gửi/ })).toBeNull()
  expect(request.mock.calls.some(([path]) => path.endsWith('/products'))).toBe(status === 'QuantityReturned')
})

test('flags duplicate products, invalid counts and duplicate serials across lines', () => {
  const products = [{ productId: 2 }, { productId: 3 }]
  const draft = { reason: 'Kiểm tra.', lines: [{ productId: 2, quantity: 0 }, { productId: 2, quantity: 1 }] }
  expect(Object.keys(validateDraft(draft, products, false))).toEqual(['0', '1'])
  const lines = [{ productId: 2, quantity: 1, codes: 'SN-01' }, { productId: 3, quantity: 1, codes: ' SN-01 ' }]
  expect(validateDraft({ lines }, [], true)[1]).toBe('Mỗi serial chỉ được khai một lần.')
})

const reviewPath = '/api/service-jobs/9/material-requests/1'
const pending = { id: 1, revision: 9, status: 'IssuePending', versions: [{ version: 4, lines: [] }] }
function renderReview() {
  render(<MemoryRouter initialEntries={['/app/service-jobs/9?materials=1']}>
    <ServiceMaterialRequests admin userId={12} job={{ id: 9, status: 'REWORK', farmId: 1 }}
      parent={{ to: '/app/service-jobs', label: 'Công việc' }} jobUrl="/app/service-jobs/9" /></MemoryRouter>)
}

test.each([
  ['IssuePending', 'Trả danh sách serial', 'issue-review', 'IssueReturned'],
  ['QuantityPending', 'Trả đề nghị số lượng', 'quantity-review', 'QuantityReturned'],
])('validates the return and sends only the current version once at %s', async (status, label, endpoint, returned) => {
  const save = Promise.withResolvers()
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce({ ...pending, status }).mockReturnValueOnce(save.promise)
  renderReview()
  const button = await screen.findByRole('button', { name: label })
  expect(screen.queryByRole('button', { name: /Gửi|Lập phiếu/ })).toBeNull()
  expect(screen.getAllByRole('button', { name: /^(Trả|Duyệt)/ })).toHaveLength(2)
  fireEvent.click(button)
  expect(screen.getByRole('alert').textContent).toBe('Nhập lý do trả phiếu.')
  expect(request).toHaveBeenCalledTimes(1)
  fireEvent.change(screen.getByRole('textbox'), { target: { value: '  Kiểm tra lại.  ' } })
  fireEvent.click(button)
  fireEvent.click(button)
  expect(request).toHaveBeenCalledTimes(2)
  expect(request).toHaveBeenLastCalledWith(reviewPath + '/' + endpoint, expect.objectContaining({
    method: 'POST', retry: false, body: { expectedVersion: 4, approve: false, reason: 'Kiểm tra lại.' },
  }))
  save.resolve({ ...pending, status: returned })
  await waitFor(() => expect(screen.queryByRole('button', { name: label })).toBeNull())
})

test('keeps the stock conflict visible after rereading an unchanged request', async () => {
  vi.spyOn(api, 'request').mockResolvedValueOnce(pending)
    .mockRejectedValueOnce(Object.assign(new Error('Serial không còn khả dụng.'), { status: 409 }))
    .mockResolvedValueOnce(pending)
  renderReview()
  const approve = await screen.findByRole('button', { name: 'Duyệt xuất serial' })
  fireEvent.click(approve)
  await screen.findByText('Serial không còn khả dụng.')
  await waitFor(() => expect(approve.matches(':disabled')).toBe(false))
  expect(api.request.mock.calls.map(([path]) => path)).toEqual([reviewPath, reviewPath + '/issue-review', reviewPath])
})

test('blocks another write until the administrator can read the outcome after a network failure', async () => {
  const denied = Object.assign(new Error('Bạn không có quyền truy cập nội dung này.'), { status: 403 })
  const request = vi.spyOn(api, 'request').mockResolvedValueOnce(pending)
    .mockRejectedValueOnce(new Error('Mất kết nối.')).mockRejectedValueOnce(new Error('Mất kết nối.')).mockRejectedValueOnce(denied)
  renderReview()
  const approve = await screen.findByRole('button', { name: 'Duyệt xuất serial' })
  fireEvent.click(approve)
  const reload = await screen.findByRole('button', { name: 'Tải lại phiếu' })
  expect(approve.matches(':disabled')).toBe(true)
  fireEvent.click(reload)
  await screen.findByText(denied.message)
  expect(screen.queryByRole('button', { name: 'Duyệt xuất serial' })).toBeNull()
  expect(request.mock.calls.filter(([, options]) => options?.method === 'POST')).toHaveLength(1)
})

test('preserves read access without re-enabling a denied review', async () => {
  const denied = Object.assign(new Error('Bạn không có quyền duyệt phiếu.'), { status: 403 })
  vi.spyOn(api, 'request').mockResolvedValueOnce(pending).mockRejectedValueOnce(denied).mockResolvedValueOnce(pending)
  renderReview()
  const approve = await screen.findByRole('button', { name: 'Duyệt xuất serial' })
  fireEvent.click(approve)
  await screen.findByText(denied.message)
  await waitFor(() => expect(screen.queryByText('Đang kiểm tra quyết định…')).toBeNull())
  expect(approve.matches(':disabled')).toBe(true)
  expect(api.request.mock.calls.map(([path]) => path)).toEqual([reviewPath, reviewPath + '/issue-review', reviewPath])
})
