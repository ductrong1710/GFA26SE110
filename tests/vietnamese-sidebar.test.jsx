import { afterEach, expect, test } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { AuthContext } from '../src/context/AuthContext'
import AppSidebar from '../src/components/app/AppSidebar'
import { HUMAN_ROLES } from '../src/config/roles'
import { getNavigationForRole } from '../src/config/navigation'
afterEach(cleanup)

test('only the selected sensor data tab is active after navigation', () => {
  render(<MemoryRouter initialEntries={['/app/sensor-data']}><AuthContext.Provider value={{ activeRole: 'ADMINISTRATOR' }}>
    <AppSidebar mobile={false} open onClose={() => {}} />
  </AuthContext.Provider></MemoryRouter>)
  for (const label of ['Dữ liệu cảm biến', 'So sánh khu vực', 'Dữ liệu cảm biến']) {
    const link = screen.getByRole('link', { name: label })
    fireEvent.click(link)
    expect([...document.querySelectorAll('.app-nav-link.is-active')]).toEqual([link])
    expect(link.getAttribute('aria-current')).toBe('page')
  }
})

test.each(HUMAN_ROLES)('sidebar keeps the logo and permitted Vietnamese links for %s', role => {
  render(<MemoryRouter><AuthContext.Provider value={{ activeRole: role }}><AppSidebar mobile={false} open onClose={() => {}} /></AuthContext.Provider></MemoryRouter>)
  expect(screen.getByRole('link', { name: 'Tổng quan Smart Farm' }).querySelector('svg path')).toBeTruthy()
  for (const item of getNavigationForRole(role)) {
    expect(screen.getByRole('link', { name: item.label }).getAttribute('href')).toBe(item.path)
  }
  if (role !== 'ADMINISTRATOR') expect(screen.queryByRole('link', { name: 'Tài khoản và phân quyền' })).toBeNull()
})
