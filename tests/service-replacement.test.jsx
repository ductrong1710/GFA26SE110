import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import ServiceReports from '../src/features/service-jobs/components/ServiceReports'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
test('reopening historical reports shows the replacement recorded at each approval', async () => {
  const first = { id: 5, revision: 1, approved: true, images: [], connectivityPassed: true, operationPassed: true,
    replacement: { id: 3, oldDeviceCode: 'UAV-OLD', newDeviceCode: 'UAV-FIRST', technicianId: 2, createdAt: '2026-10-30T01:00:00Z', note: 'Đã thay lần đầu.' } }
  const latest = { ...first, id: 6, revision: 2,
    replacement: { ...first.replacement, id: 4, oldDeviceCode: 'UAV-FIRST', newDeviceCode: 'UAV-SECOND', note: 'Đã thay lần hai.' } }
  const reports = [latest, first]
  vi.spyOn(api, 'request').mockImplementation(async path => reports.find(row => path.endsWith('/' + row.id))
    ?? { items: reports, pagination: { totalItems: 2 } })
  render(<ServiceReports job={{ id: 8, revision: 19, status: 'CLOSED', currentDeviceCode: 'UAV-SECOND' }} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản báo cáo 2' }))
  expect(await screen.findByText('UAV-FIRST → UAV-SECOND')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Xem phiên bản báo cáo 1' }))
  expect(await screen.findByText('UAV-OLD → UAV-FIRST')).toBeTruthy()
  expect(screen.getByText('Bản lịch sử')).toBeTruthy()
  expect(screen.queryByText(/UAV-SECOND/)).toBeNull()
  expect(screen.queryByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toBeNull()
})
