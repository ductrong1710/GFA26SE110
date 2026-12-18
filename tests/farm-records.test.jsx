import { afterEach, expect, test, vi } from 'vitest'
import { act, cleanup, fireEvent, render, renderHook, screen } from '@testing-library/react'
import { useFarmWorkspace } from '../src/features/farms/hooks/useFarmWorkspace'
import InstallationBoundaryEditor from '../src/features/installations/components/InstallationBoundaries'
import { calculatePolygonCentroid } from '../src/shared/utils/geo'
import { api } from '../src/shared/api/index'

vi.mock('../src/app/providers/AuthContext', () => ({
  useAuth: () => ({ user: { id: 1 }, activeRole: 'ADMINISTRATOR' }),
}))
vi.mock('../src/shared/api/index', () => ({ api: { put: vi.fn() } }))
vi.mock('../src/shared/api/resources', () => ({ listAll: async () => [] }))
vi.mock('../src/shared/components/BoundaryEditorMap', () => ({
  default: ({ onValidityChange, onChange }) => <>
    <button type="button" onClick={() => onValidityChange(false)}>Invalid boundary</button>
    <button type="button" onClick={() => { onValidityChange(true); onChange({ type: 'Polygon', coordinates: [[[106, 10], [107, 10], [107, 11], [106, 11], [106, 10]]] }) }}>Valid boundary</button>
  </>,
}))
afterEach(() => { cleanup(); vi.unstubAllGlobals() })

test('saving an existing farm preserves its center without inventing a boundary', async () => {
  const { result } = renderHook(() => useFarmWorkspace(false))
  const values = { name: 'Nông trại', latitude: 10, longitude: 106 }
  await act(async () => {
    await result.current.changeFarmRecord({ kind: 'farm', id: 4, values })
  })
  expect(api.put).toHaveBeenCalledExactlyOnceWith('/api/farms/4', { ...values, description: null, boundary: null })
})

test('invalid boundary blocks saving and the saved manual polygon has the correct center', () => {
  vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} })
  const save = vi.fn()
  const surveyGeometry = { farmId: 4, farmName: 'Nông trại', zones: [] }
  render(<InstallationBoundaryEditor view={{ surveyGeometry, devices: [] }} onSave={save} />)
  fireEvent.change(screen.getByLabelText('Phương thức thiết lập'), { target: { value: 'MANUAL' } })
  const button = screen.getByRole('button', { name: 'Lưu nháp ranh giới' })
  fireEvent.click(screen.getByText('Invalid boundary'))
  expect(button.disabled).toBe(true)
  fireEvent.submit(button.form)
  expect(save).not.toHaveBeenCalled()
  fireEvent.click(screen.getByText('Valid boundary'))
  fireEvent.click(screen.getByRole('checkbox', { name: /đã kiểm tra và xác nhận ranh giới/ }))
  fireEvent.click(button)
  expect(save).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({
    farmId: 4, zones: [], farm: expect.objectContaining({
      method: 'MANUAL', confirmedOnSite: true, boundary: expect.objectContaining({ type: 'Polygon' }),
    }),
  }))
  expect(calculatePolygonCentroid(save.mock.calls[0][0].farm.boundary)).toMatchObject({ latitude: 10.5, longitude: 106.5 })
})
