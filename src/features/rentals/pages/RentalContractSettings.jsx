import { useState } from 'react'
import { Link, Navigate, useLocation } from 'react-router-dom'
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
const fields = [...companyFields.map(([key]) => key), 'terms']
const formValues = version => Object.fromEntries(fields.map(key => [key, version?.[key] ?? '']))
const draftCache = new Map()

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
  const draftKey = `${companyPage ? 'company' : 'terms'}:${version?.id ?? 'new'}`
  const [draft, setDraft] = useState(() => draftCache.get(draftKey) ?? formValues(version))
  const [editing, setEditing] = useState(!version || companyPage)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const dirty = fields.some(key => draft[key] !== (version?.[key] ?? ''))
  const update = (key, value) => setDraft(current => {
    const next = { ...current, [key]: value }
    draftCache.set(draftKey, next)
    return next
  })

  async function initialize() {
    if (saving) return
    setSaving(true)
    setError('')
    try {
      await api.request(rentalTermsEndpoint + '/initialize', { method: 'POST', retry: false, toast: false })
      onSaved(await api.request(rentalTermsEndpoint, { retry: false, toast: false }))
    } catch (err) {
      setError(err.message || 'Không thể khởi tạo cấu hình mặc định.')
    } finally {
      setSaving(false)
    }
  }

  async function loadTemplate() {
    if (saving || draft.terms !== (version?.terms ?? '')) return
    setSaving(true)
    setError('')
    try {
      const template = await api.request(rentalTermsEndpoint + '/template', { retry: false, toast: false })
      update('terms', template)
    } catch (err) {
      setError(err.message || 'Không thể tải mẫu điều khoản thuê.')
    } finally {
      setSaving(false)
    }
  }

  async function save(event) {
    event.preventDefault()
    if (saving || !dirty) return
    setSaving(true)
    setError('')
    try {
      const body = Object.fromEntries(fields.map(key => [key, draft[key].trim()]))
      if (fields.some(key => !body[key])) {
        setError('Nhập đầy đủ thông tin doanh nghiệp và nội dung điều khoản đã được phê duyệt.')
        return
      }
      const id = await api.request(rentalTermsEndpoint, { method: 'POST', body: { ...body, expectedVersion: version?.id ?? 0 }, retry: false, toast: false })
      const stored = await api.request(rentalTermsEndpoint, { retry: false, toast: false })
      if (stored?.id !== id) {
        setError('API đã ghi nhận phiên bản. Tải lại trang để xem phiên bản đang áp dụng.')
        return
      }
      draftCache.delete(draftKey)
      onSaved(stored)
    } catch (err) {
      setError(err.message || 'Không thể lưu cấu hình hợp đồng.')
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
      </> : <div className="rental-contract-settings">
        <p>Khởi tạo thông tin doanh nghiệp SmartFarm và mẫu điều khoản thuê hiện hành.</p>
        <div className="app-ui-actions">
          <button type="button" className="app-ui-button app-ui-button--primary" disabled={saving || dirty} onClick={initialize}>
            {saving ? 'Đang xử lý…' : 'Khởi tạo cấu hình mặc định'}
          </button>
        </div>
      </div>}
    </SectionCard>
    {editing ? <form className="rental-contract-settings" onSubmit={save}>
      {(companyPage || !version) && <SectionCard title={<span className="rental-settings-brand">
        <span className="app-brand-mark app-brand-mark-image" aria-hidden="true"><img src="/images/smartfarm-logo.png" alt="" /></span>Thông tin doanh nghiệp</span>}>
        <fieldset disabled={saving} className="rental-settings-fields">
          {companyFields.map(([key, label, wide]) => <label key={key} className={wide ? 'rental-settings-wide' : undefined}>
            {label}<input required maxLength={300} value={draft[key]} onChange={event => update(key, event.target.value)} />
          </label>)}
        </fieldset>
      </SectionCard>}
      {(!companyPage || !version) && <SectionCard title="Nội dung điều khoản" actions={<button type="button" className="app-ui-button"
        disabled={saving || draft.terms !== (version?.terms ?? '')} onClick={loadTemplate}>Nạp mẫu điều khoản thuê</button>}>
        <p>Mẫu được nạp vào bản nháp để quản trị viên rà soát trước khi lưu phiên bản.</p>
        <label className="rental-settings-terms">Điều khoản đã được phê duyệt
          <textarea required rows={14} maxLength={32000} disabled={saving} value={draft.terms} onChange={event => update('terms', event.target.value)} />
        </label>
      </SectionCard>}
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" disabled={saving || companyPage && !dirty} onClick={() => {
          draftCache.delete(draftKey); setDraft(formValues(version)); setError('')
          if (!companyPage && version) setEditing(false)
        }}>Hủy thay đổi</button>
        <button type="submit" className="app-ui-button app-ui-button--primary" disabled={saving || !dirty}>
          {saving ? 'Đang lưu…' : companyPage ? 'Lưu thay đổi' : 'Lưu phiên bản mới'}
        </button>
      </div>
    </form> : <SectionCard title="Nội dung điều khoản" actions={<button type="button" className="app-ui-button app-ui-button--primary"
      onClick={() => setEditing(true)}>Tạo phiên bản mới</button>}>
      <TermsContents text={version.terms} />
    </SectionCard>}
  </>
}

function TermsContents({ text }) {
  const [expanded, setExpanded] = useState(false)
  const normalizedText = String(text ?? '').replace(/\r\n?/gu, '\n').trim()
  const parts = normalizedText.split(/\n(?=\s*điều\s+\d+\b)/iu).map(part => part.trim()).filter(Boolean)
  const intro = /^điều\s+\d+\b/iu.test(parts[0] ?? '') ? null : parts.shift()
  const sections = parts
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
      {sections.map((section, index) => {
        const [title, ...lines] = section.split('\n')
        return <section key={index} className="rental-terms-document-clause">
          <h3>{title}</h3>
          {lines.length > 0 && <div className="rental-terms-document-body">{lines.join('\n').trim()}</div>}
        </section>
      })}
    </div> : sections.map((section, index) => {
      const [title, ...lines] = section.trim().split('\n')
      return <details key={index} className="rental-terms-section">
        <summary>{title}</summary>{lines.length > 0 && <p className="rental-terms-text">{lines.join('\n')}</p>}
      </details>
    })}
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
