import { expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import SiteVisitCalendarPage from '../src/features/consultations/pages/SiteVisitCalendarPage'

vi.mock('../src/shared/hooks/useApiQuery', () => ({ useApiQuery: () => ({ data: visits }) }))

const visits = [
  { consultationId: 2, customerName: 'Khách hôm trước', status: 'COMPLETED', appointment: '2026-12-07T14:00Z', start: '2026-12-07T10:00Z', end: '2026-12-07T17:46Z', returnedAt: '2026-12-07T17:46Z' },
  { consultationId: 1, customerName: 'Khách hôm nay', status: 'AFFECTED', appointment: '2026-12-08T02:00Z', start: '2026-12-07T20:33Z', end: '2026-12-08T05:58Z', expectedReturnAt: '2026-12-08T05:58Z' },
]

it('groups overnight visits by Vietnam appointment date and marks the affected day', () => {
  vi.useFakeTimers({ toFake: ['Date'] })
  vi.setSystemTime(new Date('2026-12-15T04:00Z'))
  vi.stubGlobal('matchMedia', () => ({ matches: false, addEventListener() {}, removeEventListener() {} }))
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
  try {
    render(<MemoryRouter><SiteVisitCalendarPage /></MemoryRouter>)
    const affected = screen.getByRole('button', { name: '8 Bị ảnh hưởng' })
    expect(affected.dataset.affected).toBe('true')
    fireEvent.click(affected)
    expect(screen.getByText('Khách hôm nay')).toBeTruthy()
    expect(screen.queryByText('Khách hôm trước')).toBeNull()
    expect(screen.queryByText('Đóng')).toBeNull()
    fireEvent.click(screen.getByLabelText('Đóng hộp thoại'))
    fireEvent.click(screen.getByRole('button', { name: '7 Khảo sát' }))
    expect(screen.getByText('Khách hôm trước')).toBeTruthy()
    expect(screen.queryByText('Khách hôm nay')).toBeNull()
    expect(screen.getByText('00:46')).toBeTruthy()
  } finally {
    cleanup()
    vi.useRealTimers()
    vi.unstubAllGlobals()
  }
})
