import { expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import TechnicianCalendarPage from '../src/features/installations/pages/TechnicianCalendarPage'

vi.mock('../src/shared/hooks/useApiQuery', () => ({ useApiQuery: () => ({ data: calendar }) }))
const calendar = { fieldTrips: [
  { key: 'trip:1', id: 12, type: 'INSTALLATION', farmName: 'Farm A', number: 1, status: 'COMPLETED',
    scheduledAt: '2027-01-10T02:00Z', tripStartAt: '2027-01-10T00:00Z', tripEndAt: '2027-01-11T00:00Z', returnedAt: '2027-01-11T00:00Z' },
  { key: 'proposal:2', id: 12, type: 'INSTALLATION', farmName: 'Farm A', number: 2, status: 'waitingStock',
    scheduledAt: '2027-01-12T02:00Z', tripStartAt: '2027-01-12T00:00Z', tripEndAt: '2027-01-12T08:00Z' },
  { key: 'trip:3', id: 14, type: 'RETRIEVAL', farmName: 'Farm B', number: 1, status: 'OVERDUE_RETURN',
    scheduledAt: '2027-01-13T02:00Z', tripStartAt: '2027-01-13T00:00Z', tripEndAt: '2027-01-15T04:00Z' },
] }

it('opens trip information, distinguishes proposed schedules and navigates to the associated job', () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2027-01-15T04:00Z'))
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }))
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  try {
    render(<MemoryRouter><TechnicianCalendarPage /></MemoryRouter>)
    expect(screen.getByRole('button', { name: '2027-01-10 · 1 công tác' })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: '2027-01-11 · 1 công tác' }))
    expect(screen.getByText('Đã về trụ sở')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Xem công việc' }).getAttribute('href')).toBe('/app/installation-jobs/12')
    fireEvent.click(screen.getByLabelText('Đóng hộp thoại'))
    fireEvent.click(screen.getByRole('button', { name: '2027-01-12 · 1 công tác' }))
    expect(screen.getByText('Chờ bổ sung thiết bị')).toBeTruthy()
    fireEvent.click(screen.getByLabelText('Đóng hộp thoại'))
    const overdue = screen.getByRole('button', { name: '2027-01-15 · 1 công tác' })
    expect(overdue.dataset.affected).toBe('true')
    fireEvent.click(overdue)
    expect(screen.getByRole('link', { name: 'Xem công việc' }).getAttribute('href')).toBe('/app/rental-retrievals/14')
    fireEvent.click(screen.getByLabelText('Đóng hộp thoại'))
    fireEvent.click(screen.getByRole('button', { name: '2027-01-16 · Không có lịch' }))
    expect(screen.getByText(/Hệ thống vẫn kiểm tra điều kiện/)).toBeTruthy()
  } finally {
    cleanup()
    vi.useRealTimers()
    vi.unstubAllGlobals()
  }
})
