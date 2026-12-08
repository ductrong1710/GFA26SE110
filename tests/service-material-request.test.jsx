import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceMaterialRequests from '../src/components/app/ServiceMaterialRequests'
import { validateDraft } from '../src/components/app/serviceMaterialDraft'
import { api } from '../src/services/api'

vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ activeRole: 'Technician', canAny: () => true }) }))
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
