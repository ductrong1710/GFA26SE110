import { useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import ApiState from '../../components/app/ApiState'
import { PageHeader, SectionCard, StatusBadge } from '../../components/app/ui'
import { useAuth } from '../../context/AuthContext'
import { ROLES } from '../../config/roles'
import { companySettingsPath, rentalTermsEndpoint, termsSettingsPath } from '../../config/rentalContractSettings'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import { displayVietnameseTime } from '../../utils/display'
import '../../styles/rental-contract-settings.css'

const companyFields = [
  ['company', 'Tên doanh nghiệp', true], ['address', 'Địa chỉ đăng ký', true],
  ['taxId', 'Mã số thuế'], ['representative', 'Người đại diện và chức vụ'],
  ['contact', 'Thông tin liên hệ (email, số điện thoại)'],
]
const fields = [...companyFields.map(([key]) => key), 'terms']
const formValues = version => Object.fromEntries(fields.map(key => [key, version?.[key] ?? '']))

export default function RentalContractSettings() {
  const { pathname } = useLocation()
  const { activeRole } = useAuth()
  const admin = activeRole === ROLES.ADMINISTRATOR
  const companyPage = pathname === companySettingsPath
  const query = useApiQuery(rentalTermsEndpoint, signal => api.request(rentalTermsEndpoint, { signal }), admin)
  const [savedId, setSavedId] = useState(null)
  if (!admin) return <p role="alert">Chỉ quản trị viên được truy cập cấu hình hợp đồng.</p>
  return <div className="app-ui rental-contract-settings" data-ui>
    <PageHeader title={companyPage ? 'Thông tin doanh nghiệp' : 'Điều khoản hợp đồng'}
      description={companyPage ? 'Quản lý thông tin pháp lý và liên hệ của đơn vị cung cấp dịch vụ.' : 'Quản lý nội dung điều khoản áp dụng cho hợp đồng thuê.'} />
    <ApiState vietnamese {...query} />
    {!query.loading && !query.error && <>
      {savedId !== null && savedId === query.data?.id && <p role="status">Đã lưu phiên bản #{savedId}.</p>}
      <SettingsForm key={pathname + ':' + (query.data?.id ?? 'new')} version={query.data} companyPage={companyPage}
        onSaved={stored => { setSavedId(stored.id); query.replaceData(stored) }} />
      {!companyPage && query.data && <TermsHistory currentId={query.data.id} />}
    </>}
  </div>
}

function SettingsForm({ version, companyPage, onSaved }) {
  const [draft, setDraft] = useState(() => formValues(version))
  const [editing, setEditing] = useState(!version || companyPage)
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const dirty = fields.some(key => draft[key] !== (version?.[key] ?? ''))
  const update = (key, value) => setDraft(current => ({ ...current, [key]: value }))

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
      const current = await api.request(rentalTermsEndpoint, { retry: false, toast: false })
      if ((current?.id ?? null) !== (version?.id ?? null)) {
        setError('Một phiên bản mới đã được lưu. Tải lại trang để đối chiếu trước khi gửi lại.')
        return
      }
      const id = await api.request(rentalTermsEndpoint, { method: 'POST', body, retry: false, toast: false })
      const stored = await api.request(rentalTermsEndpoint, { retry: false, toast: false })
      if (stored?.id !== id) {
        setError('API đã ghi nhận phiên bản. Tải lại trang để xem phiên bản đang áp dụng.')
        return
      }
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
        <p>Khởi tạo thông tin doanh nghiệp SmartFarm và bộ 19 điều khoản MF01 V1.0.</p>
        <div className="app-ui-actions">
          <button type="button" className="app-ui-button app-ui-button--primary" disabled={saving || dirty} onClick={initialize}>
            {saving ? 'Đang xử lý…' : 'Khởi tạo cấu hình mặc định'}
          </button>
        </div>
      </div>}
      <Link to={companyPage ? termsSettingsPath : companySettingsPath}>{companyPage ? 'Xem điều khoản hợp đồng' : 'Xem thông tin doanh nghiệp'}</Link>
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
      {(!companyPage || !version) && <SectionCard title="Nội dung điều khoản">
        <label className="rental-settings-terms">Điều khoản đã được phê duyệt
          <textarea required rows={14} maxLength={32000} disabled={saving} value={draft.terms} onChange={event => update('terms', event.target.value)} />
        </label>
      </SectionCard>}
      {error && <p role="alert">{error}</p>}
      <div className="app-ui-actions">
        <button type="button" className="app-ui-button" disabled={saving || companyPage && !dirty} onClick={() => {
          setDraft(formValues(version)); setError('')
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

function TermsHistory({ currentId }) {
  const [selected, setSelected] = useState(null)
  const history = useApiQuery(rentalTermsEndpoint + '/history:' + currentId,
    signal => api.request(rentalTermsEndpoint + '/history', { signal }))
  const detail = useApiQuery(rentalTermsEndpoint + '/' + selected,
    signal => api.request(rentalTermsEndpoint + '/' + selected, { signal }), selected !== null)
  return <SectionCard title="Lịch sử phiên bản">
    <ApiState vietnamese {...history} />
    <ul>{history.data?.map(item => <li key={item.id}>
      Phiên bản #{item.id} · {displayVietnameseTime(item.createdAt)} · Tài khoản #{item.authorId}{' '}
      {item.id === currentId ? <strong>Đang áp dụng</strong> : <button type="button" className="app-ui-button"
        aria-expanded={selected === item.id} onClick={() => setSelected(selected === item.id ? null : item.id)}>
        {selected === item.id ? 'Đóng' : 'Xem phiên bản'}
      </button>}
    </li>)}</ul>
    {selected !== null && <ApiState vietnamese {...detail} />}
    {detail.data && <div className="rental-terms-section" key={detail.data.id}>
      <h3>Phiên bản #{detail.data.id}</h3>
      <p>{detail.data.company} · {detail.data.address} · {detail.data.taxId}</p>
      <p>{detail.data.representative} · {detail.data.contact}</p>
      <TermsContents text={detail.data.terms} />
    </div>}
  </SectionCard>
}
