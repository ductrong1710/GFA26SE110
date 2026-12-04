import { useState } from 'react'
import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import EvidenceImages from '../src/components/app/EvidenceImages'
import { toast, ToastContainer } from 'react-toastify'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
function Editor(props) {
  const [images, setImages] = useState([])
  return <EvidenceImages images={images} onChange={setImages} {...props} />
}

it('validates survey files, stops at five images and reopens the picker after removal', async () => {
  render(<Editor surveyUpload vietnamese />)
  const input = () => screen.getByLabelText('Chọn ảnh minh chứng khảo sát')
  fireEvent.change(input(), { target: { files: [new File(['animated'], 'survey.gif', { type: 'image/gif' })] } })
  expect(screen.getByRole('alert').textContent).toContain('Chỉ hỗ trợ ảnh PNG hoặc JPEG')
  fireEvent.change(input(), { target: { files: [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'survey.png', { type: 'image/png' })] } })
  expect(screen.getByRole('alert').textContent).toContain('vượt quá 2 MiB')
  const files = Array.from({ length: 5 }, (_, index) => new File(['photo'], `survey-${index}.jpg`, { type: 'image/jpeg' }))
  fireEvent.change(input(), { target: { files } })
  expect(await screen.findByText('5/5 ảnh')).toBeTruthy()
  expect(screen.queryByLabelText('Chọn ảnh minh chứng khảo sát')).toBeNull()
  fireEvent.click(screen.getByRole('button', { name: 'Xóa ảnh minh chứng khảo sát 1' }))
  expect(screen.getByText('4/5 ảnh')).toBeTruthy()
  expect(input()).toBeTruthy()
})
it('rejects unsupported, empty, oversized and excessive selections before reading', () => {
  const read = vi.spyOn(FileReader.prototype, 'readAsDataURL')
  render(<Editor />)
  for (const files of [
    [new File(['<svg/>'], 'image.svg', { type: 'image/svg+xml' })],
    [new File([], 'empty.png', { type: 'image/png' })],
    [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'large.png', { type: 'image/png' })],
    Array.from({ length: 6 }, () => new File(['image'], 'image.png', { type: 'image/png' })),
  ]) {
    fireEvent.change(screen.getByLabelText('Add evidence images'), { target: { files } })
    expect(screen.getByRole('alert')).toBeTruthy()
  }
  expect(read).not.toHaveBeenCalled()
})
it('previews selected evidence and removes it from the draft', async () => {
  render(<Editor />)
  fireEvent.change(screen.getByLabelText('Add evidence images'), { target: { files: [new File(['photo'], 'image.jpg', { type: 'image/jpeg' })] } })
  expect((await screen.findByAltText('Evidence image 1')).getAttribute('src')).toBe(`data:image/jpeg;base64,${btoa('photo')}`)
  fireEvent.click(screen.getByRole('button', { name: 'Remove image 1' }))
  expect(screen.queryByAltText('Evidence image 1')).toBeNull()
})

it('shows an upload error toast for an oversized farm image', async () => {
  const onChange = vi.fn()
  render(<><ToastContainer /><EvidenceImages onChange={onChange} dropzone vietnamese /></>)
  fireEvent.change(screen.getByLabelText('Chọn ảnh minh chứng'), {
    target: { files: [new File([new Uint8Array(2 * 1024 * 1024 + 1)], 'vuon.png', { type: 'image/png' })] },
  })
  const notifications = screen.getByLabelText('Notifications Alt+T')
  expect(await screen.findByText(
    'Không thể tải ảnh “vuon.png” vì dung lượng vượt quá 2 MiB. Vui lòng chọn ảnh nhẹ hơn.',
    { selector: '.Toastify__toast' },
  )).toBeTruthy()
  expect(notifications.querySelector('.Toastify__toast--error')).toBeTruthy()
  expect(onChange).not.toHaveBeenCalled()
  toast.dismiss()
})
it('renders saved evidence without editing and refuses active content types', () => {
  render(<EvidenceImages images={[{ contentType: 'image/png', dataBase64: btoa('photo') }, { contentType: 'image/svg+xml', dataBase64: btoa('<svg/>') }]} />)
  expect(screen.getAllByRole('img')).toHaveLength(1)
  expect(screen.getByRole('link', { name: 'Download evidence image 1' }).getAttribute('download')).toBe('evidence-1.png')
  expect(screen.queryByLabelText('Add evidence images')).toBeNull()
  expect(screen.queryByRole('button')).toBeNull()
  expect(screen.getByText('Image unavailable')).toBeTruthy()
})

it('supports a dropzone with file metadata, count, replacement and removal', async () => {
  function DropzoneEditor() {
    const [images, setImages] = useState([])
    return <EvidenceImages images={images} onChange={setImages} dropzone vietnamese />
  }
  render(<DropzoneEditor />)
  expect(screen.getByText('Cần ít nhất 1 ảnh để bật nút xác nhận đến nơi.')).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Chọn ảnh minh chứng'), {
    target: { files: [new File(['photo'], 'farm-front.jpg', { type: 'image/jpeg' })] },
  })
  expect(await screen.findByAltText('farm-front.jpg')).toBeTruthy()
  expect(screen.getByText('farm-front.jpg')).toBeTruthy()
  expect(document.querySelector('.evidence-upload__count').textContent).toContain('1 / 5 ảnh')
  fireEvent.change(screen.getByLabelText('Thay ảnh'), {
    target: { files: [new File(['new photo'], 'farm-updated.jpg', { type: 'image/jpeg' })] },
  })
  expect(await screen.findByAltText('farm-updated.jpg')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Xóa' }))
  expect(screen.queryByAltText('farm-updated.jpg')).toBeNull()
  fireEvent.drop(screen.getByText('Thả ảnh vào đây hoặc chọn ảnh'), {
    dataTransfer: { files: [new File(['dropped'], 'farm-drop.png', { type: 'image/png' })] },
  })
  expect(await screen.findByAltText('farm-drop.png')).toBeTruthy()
})
