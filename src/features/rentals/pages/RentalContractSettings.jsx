import { useState } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'
import ApiState from '../../../shared/components/ApiState'
import { PageHeader, SectionCard, StatusBadge } from '../../../shared/ui'
import { useAuth } from '../../../app/providers/AuthContext'
import { ROLES } from '../../../app/config/roles'
import { companySettingsPath, rentalTermsEndpoint, termsSettingsPath } from '../constants/rentalContractSettings'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime } from '../../../shared/utils/display'
import '../styles/rental-contract-settings.css'

const companyFields = [
  ['company', 'Tên doanh nghiệp', true], ['address', 'Địa chỉ đăng ký', true],
  ['taxId', 'Mã số thuế'], ['representative', 'Người đại diện và chức vụ'],
  ['contact', 'Thông tin liên hệ (email, số điện thoại)'],
]
const fieldLabels = { ...Object.fromEntries(companyFields), terms: 'Nội dung điều khoản', expectedVersion: 'Phiên bản điều khoản' }
const fields = [...companyFields.map(([key]) => key), 'terms']
const termsLimit = 32000
const companyLimit = 300
function formValues(version, mode) {
  const values = Object.fromEntries(fields.map(key => [key, version?.[key] ?? '']))
  if (mode === 'create') values.terms = ''
  return values
}
const draftCache = new Map()

function validateDraft(body) {
  for (const key of fields) {
    const label = fieldLabels[key]
    if (!body[key]) return 'Cần nhập ' + label.toLowerCase() + '.'
    const limit = key === 'terms' ? termsLimit : companyLimit
    if (body[key].length > limit) return label + ' tối đa ' + limit.toLocaleString('vi-VN') + ' ký tự.'
  }
  return ''
}

function saveError(error) {
  if (Array.isArray(error.errors) && error.errors.length) {
    const reasons = error.errors.map(({ field, message }) => {
      const key = field?.replace(/^\$\./, '')
      return message === 'Giá trị trong yêu cầu chưa hợp lệ.' && fieldLabels[key]
        ? fieldLabels[key] + ' có định dạng không hợp lệ.' : message
    }).filter(Boolean)
    if (reasons.length) return [...new Set(reasons)].join(' ')
  }
  return error.message || 'Không thể lưu cấu hình hợp đồng.'
}

export default function RentalContractSettings() {
  const { pathname } = useLocation()
  const { activeRole } = useAuth()
  const admin = activeRole === ROLES.ADMINISTRATOR
  const companyPage = pathname === companySettingsPath
  const query = useApiQuery(rentalTermsEndpoint, signal => api.request(rentalTermsEndpoint, { signal }), admin)
  const [savedId, setSavedId] = useState(null)
  if (!admin) return <p role="alert">Chỉ quản trị viên được truy cập cấu hình hợp đồng.</p>
  if (pathname !== companySettingsPath && pathname !== termsSettingsPath) return <Navigate to={companySettingsPath} replace />
  return <div className="app-ui rental-contract-settings" data-ui>
    <PageHeader title={companyPage ? 'Thông tin doanh nghiệp' : 'Điều khoản hợp đồng'}
      description={companyPage ? 'Quản lý thông tin pháp lý và liên hệ của đơn vị cung cấp dịch vụ.' : 'Quản lý nội dung điều khoản áp dụng cho hợp đồng thuê.'} />
    <ApiState vietnamese {...query} />
    {!query.loading && !query.error && <>
      {savedId !== null && savedId === query.data?.id && <p role="status">Đã lưu phiên bản #{savedId}.</p>}
      <SettingsNavigation companyPage={companyPage} />
      <SettingsForm key={pathname + ':' + (query.data?.id ?? 'new')} version={query.data} companyPage={companyPage}
        onSaved={stored => { setSavedId(stored.id); query.replaceData(stored) }} />
      {query.data && <VersionHistory currentId={query.data.id} companyPage={companyPage} />}
    </>}
  </div>
}

function SettingsNavigation({ companyPage }) {
  return <nav className="rental-settings-navigation" aria-label="Cấu hình hợp đồng">
    <Link to={companySettingsPath} aria-current={companyPage ? 'page' : undefined}
      className={`rental-settings-navigation-link${companyPage ? ' is-active' : ''}`}>
      <span>Thông tin doanh nghiệp</span><small>Thông tin pháp lý, địa chỉ và liên hệ</small>
    </Link>
    <Link to={termsSettingsPath} aria-current={!companyPage ? 'page' : undefined}
      className={`rental-settings-navigation-link${!companyPage ? ' is-active' : ''}`}>
      <span>Điều khoản hợp đồng</span><small>Nội dung áp dụng cho hợp đồng thuê</small>
    </Link>
  </nav>
}

function SettingsForm({ version, companyPage, onSaved }) {
  const { user } = useAuth()
  const scope = `${user.id}:${version?.id ?? 'new'}`
  const [mode, setMode] = useState(() => {
    if (companyPage) return 'view'
    if (!version || draftCache.has(scope + ':create')) return 'create'
    return draftCache.has(scope + ':edit') ? 'edit' : 'view'
  })
  const draftKey = scope + ':' + mode
  const initial = formValues(version, mode)
  const [draft, setDraft] = useState(() => draftCache.get(draftKey) ?? initial)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const dirty = fields.some(key => draft[key] !== initial[key])

  function openEditor(nextMode) {
    setDraft(draftCache.get(scope + ':' + nextMode) ?? formValues(version, nextMode))
    setMode(nextMode)
  }

  function update(key, value) {
    const next = { ...draft, [key]: value }
    if (fields.some(field => next[field] !== initial[field])) draftCache.set(draftKey, next)
    else draftCache.delete(draftKey)
    setDraft(next)
    setError('')
  }

  function cancel() {
    if (dirty && !window.confirm('Bỏ bản nháp chưa lưu? Các thay đổi sẽ bị mất.')) return
    draftCache.delete(draftKey)
    setDraft(initial)
    setError('')
    if (companyPage || version) setMode('view')
  }

  async function save(event) {
    event.preventDefault()
    if (mode === 'view' || saving || !dirty) return
    const body = Object.fromEntries(fields.map(key => [key, draft[key].trim()]))
    const invalid = validateDraft(body)
    if (invalid) {
      setError(invalid)
      return
    }
    setSaving(true)
    setError('')
    try {
      const id = await api.request(rentalTermsEndpoint, { method: 'POST', body: { ...body, expectedVersion: version?.id ?? 0 }, retry: false, toast: false })
      const stored = await api.request(rentalTermsEndpoint, { retry: false, toast: false })
      if (stored?.id !== id) {
        setError('API đã ghi nhận phiên bản. Tải lại trang để xem phiên bản đang áp dụng.')
        return
      }
      draftCache.delete(draftKey)
      onSaved(stored)
    } catch (err) {
      setError(saveError(err))
    } finally {
      setSaving(false)
    }
  }

  return <>
    <SectionCard title="Phiên bản hiện hành" actions={<StatusBadge status={version ? 'SUCCESS' : 'WARNING'}
      label={version ? 'Đang áp dụng' : 'Chưa cấu hình'} />}>
      {version ? <>
        <p>Phiên bản #{version.id} · {displayVietnameseTime(version.createdAt)} · Tài khoản cập nhật #{version.authorId}</p>
        <p>Mỗi lần lưu tạo một phiên bản cho lần phát hành tiếp theo. PDF đã phát hành giữ nguyên phiên bản của mình.</p>
        {!companyPage && mode === 'view' && <div className="rental-terms-actions">
          <button type="button" className="app-ui-button" onClick={() => openEditor('edit')}>
            <Icon name="pencil" size={16} />Chỉnh sửa
          </button>
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => openEditor('create')}>
            <Icon name="plus" size={16} />Tạo phiên bản mới
          </button>
        </div>}
      </> : <p>Nhập thông tin bên cho thuê và nội dung điều khoản để lưu phiên bản đầu tiên.</p>}
    </SectionCard>
    {companyPage || mode !== 'view' ? <form className="rental-contract-settings" onSubmit={save} noValidate>
      {(companyPage || !version || companyFields.some(([key]) => !initial[key].trim())) && <SectionCard title={<span className="rental-settings-brand">
        <img src="/favicon.svg?v=3" width="26" height="26" alt="" />Thông tin doanh nghiệp</span>}>
        <fieldset disabled={saving} className="rental-settings-fields">
          {companyFields.map(([key, label, wide]) => <label key={key} className={wide ? 'rental-settings-wide' : undefined}>
            {label}<input required readOnly={mode === 'view'} value={draft[key]}
              onChange={event => update(key, event.target.value)} />
          </label>)}
        </fieldset>
      </SectionCard>}
      {(!companyPage || !version) && <SectionCard title={mode === 'edit' ? 'Chỉnh sửa điều khoản hiện hành' : 'Tạo phiên bản điều khoản mới'}>
        {mode === 'edit' && <p>Nội dung sau khi chỉnh sửa sẽ được lưu thành phiên bản mới. Các hợp đồng đã phát hành không bị ảnh hưởng.</p>}
        <p>Dùng tiêu đề dạng “Điều 1. Tên điều khoản”, tiếp theo là nội dung. Đánh số các điều liên tục.</p>
        <label className="rental-settings-terms">Điều khoản đã được phê duyệt
          <textarea required aria-describedby="terms-count" rows={16} readOnly={mode === 'view'} disabled={saving} value={draft.terms} onChange={event => update('terms', event.target.value)} />
        </label>
        <p id="terms-count" className={'rental-terms-count' + (draft.terms.length > termsLimit ? ' is-over' : '')}>
          {draft.terms.length.toLocaleString('vi-VN')} / {termsLimit.toLocaleString('vi-VN')} ký tự
        </p>
      </SectionCard>}
      {error && <p role="alert" className="management-error">{error}</p>}
      <div className="app-ui-actions">
        {mode === 'view' ? (
          <button type="button" className="app-ui-button app-ui-button--primary" onClick={() => openEditor('company')}>
            <Icon name="pencil" size={16} />Chỉnh sửa
          </button>
        ) : <>
          <button type="button" className="app-ui-button" disabled={saving} onClick={cancel}>{companyPage ? 'Hủy thay đổi' : 'Hủy'}</button>
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={saving || !dirty}>
            {saving ? 'Đang lưu…' : companyPage ? 'Lưu thay đổi' : 'Lưu phiên bản mới'}
          </button>
        </>}
      </div>
    </form> : <SectionCard title="Nội dung điều khoản">
      <TermsContents text={version.terms} />
    </SectionCard>}
  </>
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

function VersionHistory({ currentId, companyPage }) {
  const [selected, setSelected] = useState(null)
  const [page, setPage] = useState(1)
  const history = useApiQuery(rentalTermsEndpoint + '/history:' + currentId,
    signal => api.request(rentalTermsEndpoint + '/history', { signal }))
  const detail = useApiQuery(rentalTermsEndpoint + '/' + selected,
    signal => api.request(rentalTermsEndpoint + '/' + selected, { signal }), selected !== null)
  const pageSize = 5
  const versions = history.data ?? []
  const pageCount = Math.max(1, Math.ceil(versions.length / pageSize))
  const currentPage = Math.min(page, pageCount)
  const pageVersions = versions.slice((currentPage - 1) * pageSize, currentPage * pageSize)
  const firstVisible = versions.length ? (currentPage - 1) * pageSize + 1 : 0
  const lastVisible = Math.min(currentPage * pageSize, versions.length)
  const title = companyPage ? 'Lịch sử thông tin doanh nghiệp' : 'Lịch sử điều khoản hợp đồng'
  return <SectionCard title={title} description={companyPage
    ? 'Mỗi bản lưu giữ nguyên thông tin doanh nghiệp tại thời điểm cập nhật.'
    : 'Mỗi bản lưu giữ nguyên nội dung điều khoản tại thời điểm cập nhật.'}>
    <ApiState vietnamese {...history} />
    {!history.loading && !history.error && !history.data?.length && <p className="rental-history-empty">Chưa có lịch sử phiên bản.</p>}
    {!!versions.length && <>
      <div className="rental-history-table-wrap">
        <table className="rental-history-table" aria-label={title}>
          <thead><tr><th scope="col">Phiên bản</th><th scope="col">Thời điểm cập nhật</th>
            <th scope="col">Tài khoản cập nhật</th><th scope="col">Trạng thái</th><th scope="col">Nội dung</th></tr></thead>
          <tbody>{pageVersions.map(item => <tr key={item.id}>
            <th scope="row">#{item.id}</th>
            <td>{displayVietnameseTime(item.createdAt)}</td>
            <td>Tài khoản #{item.authorId}</td>
            <td>{item.id === currentId ? <StatusBadge status="SUCCESS" label="Đang áp dụng" /> : 'Đã lưu'}</td>
            <td>{item.id === currentId ? <span className="rental-history-current">Phiên bản hiện hành</span> :
              <button type="button" className="app-ui-button" aria-expanded={selected === item.id}
                onClick={() => setSelected(selected === item.id ? null : item.id)}>
                {selected === item.id ? 'Đóng nội dung' : `Xem ${companyPage ? 'thông tin' : 'điều khoản'}`}
              </button>}</td>
          </tr>)}</tbody>
        </table>
      </div>
      <div className="rental-history-pagination" aria-label="Phân trang lịch sử">
        <span>Hiển thị {firstVisible}–{lastVisible} trong {versions.length} phiên bản</span>
        <div className="rental-history-page-controls">
          <button type="button" className="app-ui-button" disabled={currentPage <= 1}
            onClick={() => { setSelected(null); setPage(currentPage - 1) }}>Trước</button>
          <span>Trang {currentPage} / {pageCount}</span>
          <button type="button" className="app-ui-button" disabled={currentPage >= pageCount}
            onClick={() => { setSelected(null); setPage(currentPage + 1) }}>Tiếp</button>
        </div>
      </div>
    </>}
    {selected !== null && <ApiState vietnamese {...detail} />}
    {detail.data && <div className="rental-history-detail" key={detail.data.id}>
      <div className="rental-history-detail-heading">
        <h3>{companyPage ? 'Thông tin doanh nghiệp' : 'Nội dung điều khoản'} · Phiên bản #{detail.data.id}</h3>
        <span>{displayVietnameseTime(detail.data.createdAt)}</span>
      </div>
      {companyPage ? <dl className="rental-company-snapshot">
        {companyFields.map(([key, label]) => <div key={key}>
          <dt>{label}</dt><dd>{detail.data[key] || '—'}</dd>
        </div>)}
      </dl> : <TermsContents text={detail.data.terms} />}
    </div>}
  </SectionCard>
}
