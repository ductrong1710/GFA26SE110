import { useEffect, useRef, useState } from 'react'
import ManagementDialog from '../../components/app/ManagementDialog'

export default function RentalPdfPreview({ url, load, download, onClose }) {
  const canvas = useRef(null)
  const [state, setState] = useState({})
  const [page, setPage] = useState(1)
  const [zoom, setZoom] = useState(false)
  const [painted, setPainted] = useState(false)
  const [renderFailed, setRenderFailed] = useState(false)
  const [downloadError, setDownloadError] = useState('')

  useEffect(() => {
    const controller = new AbortController()
    let task
    async function open() {
      try {
        const [pdf, worker, blob] = await Promise.all([
          import('pdfjs-dist'), import('pdfjs-dist/build/pdf.worker.min.mjs?url'), load(url, controller.signal),
        ])
        const data = new Uint8Array(await blob.arrayBuffer())
        if (controller.signal.aborted) return
        pdf.GlobalWorkerOptions.workerSrc = worker.default
        task = pdf.getDocument({ data, isEvalSupported: false, useSystemFonts: true })
        const document = await task.promise
        if (!controller.signal.aborted) setState({ document })
      } catch {
        if (!controller.signal.aborted) setState({ error: true })
      }
    }
    open()
    return () => {
      controller.abort()
      task?.destroy().catch(() => {})
    }
  }, [url, load])

  useEffect(() => {
    if (!state.document) return
    let cancelled = false
    let render
    async function draw() {
      try {
        const pdfPage = await state.document.getPage(page)
        if (cancelled) return
        const surface = canvas.current
        const viewport = pdfPage.getViewport({ scale: 2 })
        surface.width = Math.ceil(viewport.width)
        surface.height = Math.ceil(viewport.height)
        render = pdfPage.render({ canvas: surface, viewport })
        await render.promise
        if (!cancelled) setPainted(true)
      } catch {
        if (!cancelled) setRenderFailed(true)
      }
    }
    draw()
    return () => { cancelled = true; render?.cancel() }
  }, [state.document, page])

  function turn(number) {
    setPainted(false)
    setRenderFailed(false)
    setPage(number)
  }

  return <ManagementDialog title="Bản PDF hợp đồng" closeLabel="Đóng" onClose={onClose} className="rental-pdf-dialog">
    <div className="rental-pdf-toolbar">
      {state.document && <>
        <button className="app-ui-button" type="button" disabled={page <= 1} onClick={() => turn(page - 1)}>Trang trước</button>
        <span aria-live="polite">Trang {page}/{state.document.numPages}</span>
        <button className="app-ui-button" type="button" disabled={page >= state.document.numPages} onClick={() => turn(page + 1)}>Trang sau</button>
      </>}
      {painted && <button className="app-ui-button" type="button" aria-pressed={zoom} onClick={() => setZoom(!zoom)}>{zoom ? 'Vừa khung' : 'Phóng to'}</button>}
      <button className="app-ui-button" type="button" onClick={() => { setDownloadError(''); download(setDownloadError) }}>Tải PDF</button>
    </div>
    {downloadError && <p role="alert">Không thể tải PDF. {downloadError}</p>}
    {(state.error || renderFailed) ? <p role="alert">Không thể hiển thị PDF. Hãy thử tải tệp để đọc trên thiết bị.</p>
      : !painted && <p role="status">Đang tải nội dung PDF…</p>}
    <div className="rental-pdf-scroll" data-zoom={zoom}>
      <canvas key={page} ref={canvas} className="rental-pdf-page" hidden={!painted} role="img" aria-label={'Nội dung PDF trang ' + page} />
    </div>
  </ManagementDialog>
}
