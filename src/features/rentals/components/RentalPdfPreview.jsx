import { useEffect, useState } from 'react'
import ManagementDialog from '../../../shared/components/ManagementDialog'

export default function RentalPdfPreview({ url, load, download, onClose }) {
  const [state, setState] = useState({})
  const [downloadError, setDownloadError] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    let objectUrl
    async function open() {
      try {
        const blob = await load(url, controller.signal)
        if (controller.signal.aborted) return
        if (!(blob instanceof Blob) || blob.size === 0) throw new Error('PDF response is empty')
        objectUrl = URL.createObjectURL(blob)
        setState({ previewUrl: objectUrl })
      } catch {
        if (!controller.signal.aborted) setState({ error: true })
      }
    }
    open()
    return () => {
      controller.abort()
      if (objectUrl) URL.revokeObjectURL(objectUrl)
    }
  }, [url, load])

  return <ManagementDialog title="Bản PDF hợp đồng" closeLabel="Đóng" onClose={onClose} className="rental-pdf-dialog">
    <div className="rental-pdf-viewer">
      <div className="rental-pdf-toolbar" aria-label="Điều khiển tài liệu">
        {state.previewUrl && <a className="app-ui-button" href={state.previewUrl} target="_blank" rel="noreferrer">Mở trong tab mới</a>}
        <button className="app-ui-button app-ui-button--primary" type="button" onClick={() => { setDownloadError(''); download(setDownloadError) }}>Tải PDF</button>
      </div>
      {downloadError && <p className="rental-pdf-download-error" role="alert">Không thể tải PDF. {downloadError}</p>}
      <div className="rental-pdf-stage" aria-busy={!state.error && !state.previewUrl}>
        {state.error ? <div className="rental-pdf-state" role="alert">
          <h3>Chưa thể tải hợp đồng</h3>
          <p>Không nhận được nội dung PDF từ máy chủ. Hãy thử đóng và mở lại, hoặc tải PDF nếu tệp đã sẵn sàng.</p>
        </div> : !state.previewUrl && <div className="rental-pdf-state" role="status">
          <h3>Đang mở hợp đồng</h3>
          <p>Nội dung PDF sẽ xuất hiện tại đây.</p>
        </div>}
        {state.previewUrl && <iframe className="rental-pdf-frame" src={state.previewUrl} title="Nội dung hợp đồng PDF" />}
      </div>
    </div>
  </ManagementDialog>
}
