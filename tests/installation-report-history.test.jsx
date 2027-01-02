import { afterEach, expect, it } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { ArchivedFieldReport, ReportVersionList } from '../src/features/installations/components/FieldReportContent.jsx'

afterEach(cleanup)
const createdAt = '2027-01-02T02:30:00Z'
const first = { id: 9, revision: 1, tripId: 1, createdAt, complete: false, status: 'APPROVED', notes: 'Còn thiếu cảm biến' }
const second = { id: 10, revision: 2, tripId: 2, createdAt, complete: true, status: 'PENDING', notes: 'Đã lắp đủ' }

it('shows the trip, result and review state for each report in newest-first order', () => {
  render(<ReportVersionList rows={[first, second]} trips={[{ id: 1, number: 1 }, { id: 2, number: 2 }]}
    action={row => <a href={'/reports/' + row.id}>Xem báo cáo</a>} />)
  const rows = within(screen.getByRole('list', { name: 'Lịch sử báo cáo' })).getAllByRole('listitem')
  expect(rows[0].textContent).toContain('Phiên bản 2')
  expect(rows[0].textContent).toContain('Chuyến 2')
  expect(rows[0].textContent).toContain('Chờ quản trị viên xử lý')
  expect(rows[1].textContent).toContain('Chuyến 1')
  expect(rows[1].textContent).toContain('Chưa hoàn thành')
  expect(rows[1].textContent).toContain('Đã xác nhận')
  expect(within(rows[1]).getByRole('link').getAttribute('href')).toBe('/reports/9')
})

it('shows the selected report snapshot and switches sections without offering edits', () => {
  const data = { report: first, trip: { id: 1, number: 1 }, farmName: 'Farm A', tests: [], wiring: [], devices: [] }
  const { rerender } = render(<ArchivedFieldReport key={first.id} data={data} serverTime={createdAt} />)
  expect(screen.getByText('Phiên bản 1 · Chuyến 1')).toBeTruthy()
  expect(screen.getByText('Còn thiếu cảm biến', { exact: false })).toBeTruthy()
  expect(screen.queryByRole('textbox')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Kết quả kiểm thử' }))
  expect(screen.getByText('Phiên bản báo cáo này chưa có dữ liệu từ lần kiểm thử toàn nông trại.')).toBeTruthy()
  expect(screen.queryByText('Còn thiếu cảm biến', { exact: false })).toBeNull()
  rerender(<ArchivedFieldReport key={second.id} data={{ ...data, report: second, trip: { id: 2, number: 2 } }} serverTime={createdAt} />)
  expect(screen.getByText('Phiên bản 2 · Chuyến 2')).toBeTruthy()
  expect(screen.getByText('Đã lắp đủ', { exact: false })).toBeTruthy()
  expect(screen.queryByText('Còn thiếu cảm biến', { exact: false })).toBeNull()
})
