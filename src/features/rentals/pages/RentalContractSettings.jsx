import { useState } from 'react'
import { Button, Drawer, Pagination } from 'antd'
import WordImport from '../components/WordImport'
import ApiState from '../../../shared/components/ApiState'
import { PageHeader, SectionCard } from '../../../shared/ui'
import { rentalTermsEndpoint } from '../constants/rentalContractSettings'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import '../styles/rental-contract-settings.css'

const fields = [
  ['company', 'Tên doanh nghiệp'], ['taxId', 'Mã số thuế'], ['address', 'Địa chỉ đăng ký'],
  ['representative', 'Người đại diện và chức vụ'], ['contact', 'Thông tin liên hệ'],
]
const rate = value => value == null ? 'Chưa xác minh' : (value / 100).toLocaleString('vi-VN') + '%'

export default function RentalContractSettings() {
  const query = useApiQuery(rentalTermsEndpoint, signal => api.request(rentalTermsEndpoint, { signal }))
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [message, setMessage] = useState('')
  const version = query.data

  async function download() {
    setBusy(true)
    setError('')
    try {
      const blob = await api.request(rentalTermsEndpoint + '/import/template', { responseType: 'blob' })
      const link = document.createElement('a')
      link.href = URL.createObjectURL(blob)
      link.download = 'Mau_hop_dong_SmartFarm.docx'
      link.click()
      setTimeout(() => URL.revokeObjectURL(link.href), 30000)
    } catch (e) {
      setError(e.message || 'Không thể tải mẫu Word.')
    } finally {
      setBusy(false)
    }
  }

  return <div className="app-ui rental-contract-settings" data-ui>
    <PageHeader title="Mẫu hợp đồng điện tử"
      description={version ? 'Phiên bản #' + version.id + ' · Phát hành ' + displayVietnameseTime(version.createdAt) : undefined}
      actions={<>
        <Button loading={busy} onClick={download}>Tải mẫu Word</Button>
        <WordImport current={version} renderDetails={(data, changes, previous) =>
          <TemplateDetails version={data} changed={changes} previous={previous} />}
          onPublished={result => {
            setMessage(result.published ? 'Đã phát hành phiên bản #' + result.termsVersionId + '.' : 'Không có thay đổi.')
            query.reload()
          }} />
      </>} />
    {error && <p role="alert" className="management-error">{error}</p>}
    {message && <p role="status" className="sf-success">{message}</p>}
    <ApiState {...query} />
    {!query.loading && !query.error && (version ? <>
      <TemplateDetails key={version.id} version={version} />
      <VersionHistory key={'history-' + version.id} currentId={version.id} />
    </> : <SectionCard title="Chưa có mẫu hợp đồng">
      <p>Tải mẫu Word, thay các ô [Nhập thông tin] bằng thông tin doanh nghiệp, sau đó nhập tệp để xem trước và phát hành.</p>
    </SectionCard>)}
  </div>
}

function TemplateDetails({ version, changed = [], previous }) {
  return <>
    <SectionCard title="Thông tin doanh nghiệp" actions={<span className="sf-rate">Đặt cọc · {previous && changed.includes('rateBps') && rate(previous.rateBps) + ' → '}{rate(version.rateBps)}</span>}>
      <dl className="sf-company">{fields.map(([key, label]) =>
        <div key={key}><dt>{label}{changed.includes(key) && ' · Đã đổi'}</dt><dd>
          {previous && changed.includes(key) && <del>{previous[key]}</del>}{version[key]}</dd></div>)}</dl>
    </SectionCard>
    <SectionCard title={changed.includes('terms') ? 'Điều khoản hợp đồng · Đã đổi' : 'Điều khoản hợp đồng'}>
      {previous && changed.includes('terms') && <details className="rental-terms-section">
        <summary>Đối chiếu với điều khoản trước khi thay đổi</summary>
        <p className="rental-terms-text">{previous.terms}</p>
      </details>}
      <TermsContents text={version.terms} />
    </SectionCard>
  </>
}

function VersionHistory({ currentId }) {
  const [selected, setSelected] = useState(null)
  const [page, setPage] = useState(1)
  const history = useApiQuery(rentalTermsEndpoint + '/history:' + currentId,
    signal => api.request(rentalTermsEndpoint + '/history', { signal }))
  const path = rentalTermsEndpoint + '/' + selected
  const detail = useApiQuery(path, signal => api.request(path, { signal }), selected !== null)
  const versions = history.data ?? []
  const size = 5
  return <SectionCard title="Lịch sử phiên bản">
    <ApiState {...history} />
    {versions.slice((page - 1) * size, page * size).map(item =>
      <div className="sf-version" key={item.id}>
        <strong>#{item.id}{item.id === currentId && ' · Hiện hành'}</strong>
        <span>{displayVietnameseTime(item.createdAt)} · Tài khoản #{item.authorId}</span>
        <span>Đặt cọc · {rate(item.rateBps)}</span>
        <Button onClick={() => setSelected(item.id)}>Xem bản #{item.id}</Button>
      </div>)}
    <Pagination current={page} total={versions.length} onChange={setPage} pageSize={size} hideOnSinglePage showSizeChanger={false} />
    <Drawer open={selected !== null} title={'Phiên bản #' + selected} onClose={() => setSelected(null)} size="large">
      <div className="app-ui rental-contract-settings" data-ui>
        <ApiState {...detail} />
        {detail.data && <TemplateDetails key={selected} version={detail.data} />}
      </div>
    </Drawer>
  </SectionCard>
}

function TermsContents({ text }) {
  const [expanded, setExpanded] = useState(false)
  const normalizedText = String(text ?? '').replace(/\r\n?/gu, '\n').trim()
  const headings = [...normalizedText.matchAll(/^[ \t]*(?:#{1,6}[ \t]+)?(Điều[ \t]+[0-9]+\.[ \t]+\S[^\n]*)/gimu)]
  const intro = normalizedText.slice(0, headings[0]?.index ?? normalizedText.length).trim()
  const sections = headings.map((heading, index) => ({
    title: heading[1].trimEnd(),
    body: normalizedText.slice(heading.index + heading[0].length, headings[index + 1]?.index ?? normalizedText.length).trim(),
  }))
  return <>
    {intro && !expanded && <p className="rental-terms-text">{intro}</p>}
    {sections.length > 1 && <div className="rental-terms-toggle">
      <button type="button" className="app-ui-button app-ui-button--primary" aria-expanded={expanded}
        onClick={() => setExpanded(!expanded)}>
        {expanded ? 'Xem theo từng điều' : 'Xem toàn bộ nội dung'}
      </button>
    </div>}
    {expanded ? <div className="rental-terms-document">
      {intro && <p className="rental-terms-document-intro">{intro}</p>}
      {sections.map(({ title, body }, index) => <section key={index} className="rental-terms-document-clause">
        <h3>{title}</h3>
        <div className="rental-terms-document-body">{body}</div>
      </section>)}
    </div> : sections.map(({ title, body }, index) => <details key={index} className="rental-terms-section">
      <summary>{title}</summary>{body && <p className="rental-terms-text">{body}</p>}
    </details>)}
  </>
}
