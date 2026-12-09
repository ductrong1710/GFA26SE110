import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import MissionNoteImages from '../src/features/missions/components/MissionNoteImages'
import { api } from '../src/shared/api'

vi.mock('../src/shared/api', () => ({ api: { get: vi.fn() } }))
afterEach(() => { cleanup(); vi.resetAllMocks() })

test('mission evidence is loaded only when opened and rendered read-only', async () => {
  api.get.mockResolvedValue([{ contentType: 'image/png', dataBase64: btoa('photo') }])
  render(<MissionNoteImages missionId={7} noteId={11} count={1} />)
  expect(api.get).not.toHaveBeenCalled()
  fireEvent.click(screen.getByRole('button', { name: 'Xem 1 ảnh minh chứng' }))
  expect(await screen.findByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(api.get.mock.calls[0][0]).toBe('/api/missions/7/notes/11/images')
  expect(screen.queryByLabelText('Thêm ảnh minh chứng')).toBeNull()
})

test('failed evidence loads expose an error instead of fabricated images', async () => {
  api.get.mockRejectedValue(Object.assign(new Error('Access denied'), { status: 403 }))
  render(<MissionNoteImages missionId={7} noteId={11} count={1} />)
  fireEvent.click(screen.getByRole('button', { name: 'Xem 1 ảnh minh chứng' }))
  expect(await screen.findByText('Bạn không có quyền truy cập.')).toBeTruthy()
  expect(screen.queryByRole('img')).toBeNull()
})
