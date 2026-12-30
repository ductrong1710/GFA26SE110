import { afterEach, expect, test, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import WordImport from '../src/features/rentals/components/WordImport'
import { api } from '../src/shared/api'

vi.mock('../src/shared/api', () => ({ api: { request: vi.fn() } }))

afterEach(() => {
  cleanup()
  vi.resetAllMocks()
  vi.unstubAllGlobals()
})

test('requires a reason for a changed deposit and invalidates a stale Word preview', async () => {
  // jsdom does not implement the layout observer used by the Ant Design drawer.
  vi.stubGlobal('ResizeObserver', class {
    observe() {}
    unobserve() {}
    disconnect() {}
  })
  const onPublished = vi.fn()
  const file = new File(['test'], 'template.docx')
  const preview = { currentTermsVersionId: 4, currentDepositPolicyVersionId: 2, sourceSha256: 'hash',
    hasChanges: true, articleCount: 20, changedFields: ['rateBps'], content: { nonPaymentForfeiture: true } }
  api.request.mockResolvedValueOnce(preview)
    .mockRejectedValueOnce({ status: 409, message: 'Hãy xem trước lại mẫu Word.' })
    .mockResolvedValueOnce({ ...preview, hasChanges: false, changedFields: [] })
  render(<WordImport onPublished={onPublished} renderDetails={() => null} />)
  fireEvent.change(screen.getByLabelText('Chọn tệp Word'), { target: { files: [file] } })
  const reason = await screen.findByRole('textbox')
  const confirm = () => screen.getByText('Xác nhận phát hành').closest('button')
  expect(confirm().disabled).toBe(true)
  fireEvent.change(reason, { target: { value: ' Điều chỉnh tỷ lệ ' } })
  fireEvent.click(confirm())
  await screen.findByText('Hãy xem trước lại mẫu Word.')
  const form = api.request.mock.calls[1][1].body
  expect(form.get('expectedTermsVersionId')).toBe('4')
  expect(form.get('expectedDepositPolicyVersionId')).toBe('2')
  expect(form.get('sourceSha256')).toBe('hash')
  expect(form.get('changeReason')).toBe('Điều chỉnh tỷ lệ')
  expect(confirm().disabled).toBe(true)
  fireEvent.click(screen.getByText('Xem trước lại'))
  await waitFor(() => expect(screen.getByText('Không có thay đổi so với mẫu hiện hành.')).toBeTruthy())
  expect(confirm().disabled).toBe(true)
  expect(onPublished).not.toHaveBeenCalled()
})
