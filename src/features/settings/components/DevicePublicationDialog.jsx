import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { Link } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DataTable, FilterBar, TablePagination } from '../../../shared/ui'

const endpoint = '/api/admin/public-devices'
const pageSize = 5
const searchKey = value => (value ?? '').toLowerCase().normalize('NFD').replace(/\p{M}/gu, '')
  .replaceAll('đ', 'd').trim().replace(/\s+/g, ' ')
const formatRent = digits => digits.replace(/\B(?=(\d{3})+(?!\d))/g, '.')
const matchesKeyword = (product, keyword, measureLabels) =>
  [product.title, product.sku, measureLabels(product.measurementsJson)].some(value => searchKey(value).includes(keyword))

function RentInput({ value, onChange, disabled }) {
  const formatted = formatRent(value)

  function update(input, next, caret, rejected = false) {
    const digits = next.replace(/\D/g, '')
    const amount = digits.replace(/^0+(?=\d)/, '')
    const retainValue = rejected || amount.length > 16
    const display = retainValue ? formatted : formatRent(amount)
    const digitOffset = next.slice(0, caret).replace(/\D/g, '').length
    let remaining = Math.max(0, digitOffset - (retainValue ? 0 : digits.length - amount.length))
    let position = 0
    while (remaining && position < display.length) {
      if (display[position++] !== '.') remaining--
    }
    input.value = display
    input.setSelectionRange(position, position)
    if (!retainValue) onChange(amount)
  }

  return <span className="device-publish-rent">
    <input name="rent" type="text" inputMode="numeric" placeholder="Nhập giá thuê" required
      pattern="[1-9][0-9]{0,2}(?:\.[0-9]{3})*" title="Nhập giá thuê là số nguyên dương"
      disabled={disabled} value={formatted} onChange={event => {
        const input = event.currentTarget
        const inserted = event.nativeEvent.data
        update(input, input.value, input.selectionStart,
          /[^0-9.]/.test(input.value) || (inserted != null && /\D/.test(inserted)))
      }} onPaste={event => {
        event.preventDefault()
        const text = event.clipboardData.getData('text').trim().replace(/\s*VNĐ$/i, '')
        if (!/^(?:\d+|\d{1,3}(?:\.\d{3})+)$/.test(text)) return
        const input = event.currentTarget
        const start = input.selectionStart
        const pasted = text.replaceAll('.', '')
        update(input, formatted.slice(0, start) + pasted + formatted.slice(input.selectionEnd), start + pasted.length)
      }} onKeyDown={event => {
        const input = event.currentTarget
        const { selectionStart: start, selectionEnd: end } = input
        if (start !== end || event.ctrlKey || event.altKey || event.metaKey) return
        if (event.key === 'Backspace' && formatted[start - 1] === '.') input.setSelectionRange(start - 2, start)
        if (event.key === 'Delete' && formatted[start] === '.') input.setSelectionRange(start, start + 2)
      }} />
    <span aria-hidden="true">VNĐ</span>
  </span>
}

export default function DevicePublicationDialog({ entry, stock, measureLabels, onSaved, onDraftSaved, onClose }) {
  const [step, setStep] = useState(entry ? 2 : 1)
  const [typeId, setTypeId] = useState(null)
  const [search, setSearch] = useState('')
  const [keyword, setKeyword] = useState('')
  const [page, setPage] = useState(1)
  const [rent, setRent] = useState(() => String(entry?.estimatedMonthlyRentVnd ?? ''))
  const [description, setDescription] = useState(entry?.body ?? '')
  const [saved, setSaved] = useState(entry)
  const [error, setError] = useState('')
  const [saving, setSaving] = useState(false)
  const [confirmedSpecs, setConfirmedSpecs] = useState(null)
  const pending = useRef(false)
  const candidates = useApiQuery('inventory-publication-candidates', signal =>
    api.request('/api/admin/inventory/publication-candidates', { signal, toast: false }), !saved, 15000)
  const products = candidates.data ?? []
  const matches = products.filter(product => matchesKeyword(product, keyword, measureLabels))
  const choice = matches.find(product => product.id === typeId)
  const selected = saved ? stock.data?.find(product => product.publicContentId === saved.id || product.id === typeId) : choice
  const pageCount = Math.max(1, Math.ceil(matches.length / pageSize))
  const currentPage = Math.min(page, pageCount)
  const specifications = selected?.technicalSpecifications?.trim()
  const needsMeasurements = !['UAV', 'UAV_GATEWAY', 'SENSOR_GATEWAY'].includes(selected?.deploymentRole)
  const hasMeasurements = Boolean(selected && measureLabels(selected.measurementsJson) !== '—')
  const missingTechnicalData = [needsMeasurements && !hasMeasurements && 'chức năng đo', !specifications && 'thông số kỹ thuật'].filter(Boolean).join(' và ')
  const hasTechnicalData = !missingTechnicalData
  const canPublish = Boolean(selected?.hasImage && selected.availableQuantity > 0 && hasTechnicalData && confirmedSpecs === specifications)
  const close = () => { if (!pending.current) onClose() }

  useEffect(() => {
    if (!saved && candidates.data && typeId !== null && !candidates.data.some(product => product.id === typeId)) setTypeId(null)
  }, [saved, candidates.data, typeId])

  function choose(product) {
    setTypeId(current => current === product.id ? null : product.id)
    setRent('')
    setDescription('')
    setConfirmedSpecs(null)
    setError('')
  }

  function clearSearch() {
    setSearch('')
    setKeyword('')
    setPage(1)
  }

  async function save(event) {
    event.preventDefault()
    if (pending.current || !selected) return
    const publish = event.nativeEvent.submitter?.value === 'publish'
    if (publish && !canPublish) return
    if (!description.trim()) { setError('Nhập mô tả giới thiệu sản phẩm.'); return }
    pending.current = true
    setSaving(true)
    setError('')
    let current
    try {
      current = await api.request(saved ? endpoint + '/' + saved.id : endpoint, {
        method: saved ? 'PUT' : 'POST',
        body: { kind: 'DEVICE', title: selected.title, inventoryDeviceTypeId: selected.id,
          body: description.trim(), estimatedMonthlyRentVnd: Number(rent), expectedRevision: saved?.revision ?? 0,
        },
      })
      setSaved(current)
      if (publish) await api.post(endpoint + '/' + current.id + '/publish', { expectedRevision: current.revision, confirmSpecifications: true })
      onSaved()
    } catch (cause) {
      if (current) onDraftSaved()
      else if (!saved && cause.status === 409) {
        candidates.reload()
        setStep(1)
      }
      setError(current ? 'Đã lưu bản nháp. Chưa thể công khai sản phẩm. ' + cause.message : cause.message)
    } finally {
      pending.current = false
      setSaving(false)
    }
  }

  const columns = [
    { key: 'select', header: 'Chọn', align: 'center', render: (_, product) =>
      <input type="radio" name="inventory-type" aria-label={'Chọn ' + product.sku}
        checked={typeId === product.id} readOnly onClick={() => choose(product)} /> },
    { key: 'title', header: 'Thiết bị', render: (_, product) => <div className="device-publish-identity">
      <span className="device-publish-image"><CatalogProductImage inventory product={product} /></span>
      <div><strong>{product.title}</strong><small>{product.sku}</small></div>
    </div> },
    { key: 'measurementsJson', header: 'Chức năng đo', render: value =>
      <span className="device-publish-measure" title={measureLabels(value)}>{measureLabels(value)}</span> },
    { key: 'availableQuantity', header: 'Khả dụng', align: 'center', render: value => value || 'Hết hàng' },
  ]

  return <ManagementDialog className="device-publication-dialog" title={entry ? 'Chỉnh sửa sản phẩm' : 'Đăng sản phẩm cho thuê'}
    closeLabel="Đóng hộp thoại" closeDisabled={saving} onClose={close}>
    {!entry && <ol className="device-publish-steps" aria-label="Các bước đăng sản phẩm">
      <li aria-current={step === 1 ? 'step' : undefined}>1. Chọn thiết bị</li>
      <li aria-current={step === 2 ? 'step' : undefined}>2. Thông tin sản phẩm</li>
    </ol>}
    {step === 1 ? <>
      <div className="device-publish-body device-publish-selection-body"
        style={{ '--device-picker-height': `${Math.max(168, 44 + Math.min(products.length, pageSize) * 60)}px` }}>
        <FilterBar className="device-publish-search" label="Lọc thiết bị trong kho" onSubmit={() => {
          const next = searchKey(search)
          setKeyword(next)
          if (choice && !matchesKeyword(choice, next, measureLabels)) setTypeId(null)
          setPage(1)
        }}>
          <div className="device-publish-search-field">
            <Icon name="search" size={18} />
            <input type="search" aria-label="Tìm thiết bị trong kho" value={search}
              placeholder="Tên thiết bị, SKU, chức năng đo..." onChange={event => setSearch(event.target.value)} />
            {(search || keyword) && <button type="button" aria-label="Xóa từ khóa" title="Xóa từ khóa" onClick={clearSearch}>
              <Icon name="close" size={16} />
            </button>}
          </div>
          <button type="submit" className="app-ui-button app-ui-button--primary">Tìm kiếm</button>
        </FilterBar>
        <DataTable vietnamese className="device-publish-picker" caption="Thiết bị trong kho"
          columns={columns} rows={matches.slice((currentPage - 1) * pageSize, currentPage * pageSize)}
          loading={candidates.loading} error={candidates.error?.message}
          errorAction={<button className="app-ui-button" type="button" onClick={candidates.reload}>Thử lại</button>}
          emptyState={keyword && products.length > 0 ? <div className="device-publish-empty">
            <Icon name="search" size={24} /><strong>Không tìm thấy thiết bị phù hợp.</strong>
            <span>Thử tìm kiếm bằng tên hoặc SKU khác.</span>
            <button type="button" className="app-ui-button" onClick={clearSearch}>Xóa bộ lọc</button>
          </div> : <div className="device-publish-empty">
            <strong>Không có thiết bị đủ điều kiện để đăng sản phẩm mới.</strong>
            <span>Bạn có thể nhập thêm loại thiết bị mới vào kho hoặc quản lý các bài đăng hiện có.</span>
            <Link className="app-ui-button" to="/app/inventory" onClick={close}>Đến quản lý kho</Link>
          </div>} />
        <TablePagination page={currentPage} totalPages={pageCount} totalItems={matches.length}
          pageSize={pageSize} onPageChange={setPage} itemLabel="loại thiết bị" />
        {error && <p role="alert">{error}</p>}
      </div>
      <footer><span className="device-publish-selection">{selected?.title ?? 'Chưa chọn thiết bị'}</span>
        <button className="app-ui-button" type="button" onClick={close}>Hủy</button>
        <button className="app-ui-button app-ui-button--primary" type="button" disabled={!selected || Boolean(selected.publicContentId)}
          onClick={() => setStep(2)}>Tiếp tục</button>
      </footer>
    </> : <>
      <form id="device-publication-form" className="management-form device-publish-body" onSubmit={save}>
        {selected ? <div className="device-publish-summary">
          <div className="device-publish-identity">
            <span className="device-publish-image"><CatalogProductImage inventory product={selected} /></span>
            <div><strong>{selected.title}</strong><small>{selected.sku}</small><small>{measureLabels(selected.measurementsJson)}</small></div>
          </div>
          <strong>{selected.availableQuantity} khả dụng</strong>
        </div> : <p role="status">{stock.loading ? 'Đang tải thông tin kho…' : 'Không tìm thấy loại thiết bị liên kết trong kho.'}</p>}
        {selected && !hasTechnicalData && <p className="content-form-help">
          Thiết bị còn thiếu {missingTechnicalData}. {saving ? 'Đang lưu…' :
            <Link to={`/app/inventory/${selected.id}`} onClick={close}>Mở thiết bị trong Quản lý kho</Link>}
        </p>}
        {selected && hasTechnicalData && <details><summary>Thông số kỹ thuật</summary>
          <p className="inventory-specifications-text">{specifications}</p>
        </details>}
        {hasTechnicalData && !saved?.published && <label className="management-check">
          <input type="checkbox" checked={confirmedSpecs === specifications} disabled={saving}
            onChange={event => setConfirmedSpecs(event.target.checked ? specifications : null)} />
          Đã đối chiếu thông số với tài liệu kỹ thuật của nhà cung cấp.
        </label>}
        {selected && (!selected.hasImage || selected.availableQuantity < 1) && !saved?.published && <p className="content-form-help">
          {selected.availableQuantity < 1 ? 'Thiết bị đang hết hàng. Có thể lưu bản nháp.' : 'Thêm ảnh thiết bị trong Quản lý kho trước khi công khai.'}
        </p>}
        <label>Giá thuê mỗi thiết bị/tháng (VNĐ)<RentInput value={rent} onChange={setRent} disabled={saving} /></label>
        <label>Mô tả giới thiệu sản phẩm<textarea name="body" rows={4} required maxLength={4000}
          disabled={saving} value={description} onChange={event => setDescription(event.target.value)} /></label>
        {error && <p role="alert">{error}</p>}
      </form>
      <footer>
        <button className="app-ui-button" type="button" disabled={saving} onClick={saved ? close : () => setStep(1)}>Quay lại</button>
        <button className="app-ui-button" form="device-publication-form" type="submit" value="save" disabled={saving || !selected}>
          {saved?.published ? 'Lưu thay đổi' : 'Lưu bản nháp'}
        </button>
        {!saved?.published && <button className="app-ui-button app-ui-button--primary" form="device-publication-form"
          type="submit" value="publish" disabled={saving || !canPublish}>Công khai sản phẩm</button>}
      </footer>
    </>}
  </ManagementDialog>
}
