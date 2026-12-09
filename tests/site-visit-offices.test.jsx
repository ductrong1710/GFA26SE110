import { afterAll, afterEach, beforeAll, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import SiteVisitOfficesPage from '../src/features/consultations/pages/SiteVisitOfficesPage'
import { api } from '../src/shared/api'
import { MemoryRouter } from 'react-router-dom'

const { toast } = vi.hoisted(() => ({ toast: vi.fn() }))
vi.mock('../src/shared/utils/toast', () => ({ showToast: toast }))
afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals(); toast.mockClear() })
const dialogMethods = ['showModal', 'close']
const originalMethods = dialogMethods.map(method => Object.getOwnPropertyDescriptor(HTMLDialogElement.prototype, method))
beforeAll(() => {
  dialogMethods.forEach((method, index) => {
    if (!originalMethods[index]) Object.defineProperty(HTMLDialogElement.prototype, method, {
      configurable: true, value() { this.open = method === 'showModal' },
    })
  })
})
afterAll(() => {
  dialogMethods.forEach((method, index) => {
    if (!originalMethods[index]) delete HTMLDialogElement.prototype[method]
  })
})

const mapsUrl = 'https://maps.app.goo.gl/TestPin'
const nameField = scope => scope.getByRole('textbox', { name: /Tên trụ sở/ })
const mapField = scope => scope.getByRole('textbox', { name: /Liên kết Google Maps của trụ sở/ })
const renderOffices = () => render(<MemoryRouter><SiteVisitOfficesPage /></MemoryRouter>)

it('paginates the office catalog using the shared table controls', async () => {
  const rows = Array.from({ length: 11 }, (_, index) => ({
    id: index + 1, code: 'office-' + index, label: 'Trụ sở ' + (index + 1), mapsUrl,
  }))
  vi.spyOn(api, 'request').mockResolvedValue(rows)
  renderOffices()
  expect(await screen.findByText('1–10 / 11')).toBeTruthy()
  expect(screen.queryByRole('cell', { name: 'Trụ sở 11' })).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Trang tiếp theo' }))
  expect(screen.getByText('11–11 / 11')).toBeTruthy()
  expect(screen.getByRole('cell', { name: 'Trụ sở 11' })).toBeTruthy()
  expect(screen.queryByRole('cell', { name: 'Trụ sở 1' })).toBeNull()
})

it('validates empty fields, pastes without submitting, and adds three offices without remounting', async () => {
  const rows = []
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options) => {
    if (!options?.method) return [...rows]
    const row = { id: rows.length + 1, code: 'office-' + rows.length, label: options.body.name, mapsUrl: options.body.mapsUrl }
    rows.push(row)
    return row
  })
  vi.stubGlobal('navigator', { clipboard: { readText: vi.fn().mockResolvedValue(mapsUrl) } })
  const view = renderOffices()
  await screen.findByText('0 trụ sở')
  const add = screen.getByRole('button', { name: 'Thêm trụ sở' })
  fireEvent.click(add)
  expect(screen.getByText('Nhập tên trụ sở.')).toBeTruthy()
  expect(screen.getByText('Nhập liên kết Google Maps của trụ sở.')).toBeTruthy()
  expect(request).toHaveBeenCalledTimes(1)
  expect(screen.getByRole('link', { name: 'Mở Google Maps' }).target).toBe('_blank')

  for (let index = 1; index <= 3; index++) {
    fireEvent.change(nameField(screen), { target: { value: 'Cơ sở ' + index } })
    fireEvent.click(screen.getByRole('button', { name: 'Dán liên kết' }))
    await waitFor(() => expect(mapField(screen).value).toBe(mapsUrl))
    expect(nameField(screen).value).toBe('Cơ sở ' + index)
    expect(request).toHaveBeenCalledTimes(index)
    fireEvent.click(add)
    await screen.findByText('Cơ sở ' + index)
    expect(nameField(screen).value).toBe('')
    expect(mapField(screen).value).toBe('')
    expect(add.disabled).toBe(false)
  }
  expect(toast).toHaveBeenCalledTimes(3)
  expect(toast).toHaveBeenCalledWith('success', 'Thêm trụ sở thành công', { autoClose: 4000 })
  expect(screen.queryByText('Đã thêm trụ sở.')).toBeNull()
  expect(screen.getByText('3 trụ sở')).toBeTruthy()
  view.unmount()
  renderOffices()
  expect(await screen.findByText('3 trụ sở')).toBeTruthy()
})

it('edits in a separate modal and keeps both drafts after an API error', async () => {
  const row = { id: 1, code: 'office-1', label: 'Nhà văn hóa', mapsUrl }
  let fail = true
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options) => {
    if (!options?.method) return [row]
    if (fail) throw new Error('Không xác định được điểm ghim.')
    return { ...row, label: options.body.name }
  })
  renderOffices()
  await screen.findByText(row.label)
  const addForm = within(screen.getByRole('region', { name: 'Quản lý trụ sở' }))
  fireEvent.change(nameField(addForm), { target: { value: 'Đang nhập trụ sở khác' } })
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa' }))
  const dialog = within(screen.getByRole('dialog'))
  expect(nameField(dialog).value).toBe(row.label)
  expect(mapField(dialog).value).toBe(mapsUrl)
  fireEvent.change(nameField(dialog), { target: { value: 'Tên mới' } })
  const save = dialog.getByRole('button', { name: 'Lưu thay đổi' })
  fireEvent.click(save)
  await dialog.findByText('Không xác định được điểm ghim.')
  expect(nameField(dialog).value).toBe('Tên mới')
  expect(save.disabled).toBe(false)
  fail = false
  fireEvent.click(save)
  await screen.findByText('Tên mới')
  expect(request).toHaveBeenLastCalledWith('/api/site-visit-offices/1', expect.objectContaining({ method: 'PUT' }))
  expect(screen.queryByRole('dialog')).toBeNull()
  expect(nameField(addForm).value).toBe('Đang nhập trụ sở khác')
  expect(screen.getByText('1 trụ sở')).toBeTruthy()
  expect(toast).toHaveBeenCalledWith('success', 'Cập nhật trụ sở thành công', { autoClose: 4000 })
})
