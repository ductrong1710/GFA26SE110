import { useState } from 'react'
import { Input } from 'antd'
import { api } from '../../../shared/api'
import Icon from '../../../shared/components/Icon'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DataTable } from '../../../shared/ui'
import { categoryPath, useInventoryCategories } from '../useInventoryCategories'

export function InventoryCategoryField({ categoryId, disabled }) {
  const categories = useInventoryCategories()
  return <>
    <label>Danh mục
      <select name="categoryId" key={categories.data ? 'ready' : 'loading'}
        defaultValue={categoryId ?? ''} disabled={disabled || !categories.data}>
        <option value="">Chưa phân loại</option>
        {categories.data?.map(category => <option key={category.id} value={category.id}>{category.name}</option>)}
      </select>
    </label>
    {categories.error && <button type="button" onClick={categories.reload}>Tải lại danh mục</button>}
  </>
}

function CategoryDialog({ category, onSaved, onClose }) {
  const [saving, setSaving] = useState(false)
  const [error, setError] = useState('')
  const editing = Boolean(category.id)
  const close = () => { if (!saving) onClose() }

  async function save(event) {
    event.preventDefault()
    if (saving) return
    const values = new FormData(event.currentTarget)
    const name = values.get('name').trim()
    const code = values.get('code').trim()
    if (!code || !name) return setError('Vui lòng nhập mã và tên danh mục.')
    setSaving(true)
    setError('')
    try {
      const saved = await api.request(editing ? categoryPath + '/' + category.id : categoryPath, {
        method: editing ? 'PUT' : 'POST', body: editing ? { name } : { code, name }, retry: false, toast: false,
      })
      onSaved(saved)
    } catch (cause) {
      setError(cause.status === 409 ? 'Mã danh mục đã tồn tại. Vui lòng chọn mã khác.' :
        cause.message || 'Không thể lưu danh mục. Vui lòng thử lại.')
      setSaving(false)
    }
  }

  return <ManagementDialog className="inventory-category-dialog" title={editing ? 'Chỉnh sửa danh mục' : 'Thêm danh mục'}
    onClose={close} closeDisabled={saving}>
    <form id="inventory-category-form" className="management-form" onSubmit={save}>
      <label>Mã danh mục<input name="code" required maxLength={64} defaultValue={category.code}
        readOnly={editing} disabled={saving} placeholder="Nhập mã danh mục" /></label>
      <label>Tên danh mục<input name="name" required maxLength={200} defaultValue={category.name}
        disabled={saving} placeholder="Nhập tên danh mục" /></label>
      {error && <p role="alert">{error}</p>}
    </form>
    <footer>
      <button className="app-ui-button" type="button" onClick={close} disabled={saving}>Hủy</button>
      <button className="app-ui-button app-ui-button--primary" form="inventory-category-form"
        type="submit" disabled={saving}>{saving ? 'Đang lưu…' : 'Lưu danh mục'}</button>
    </footer>
  </ManagementDialog>
}

const searchKey = value => value.trim().toLowerCase().normalize('NFD').replace(/\p{M}/gu, '').replaceAll('đ', 'd')

export default function InventoryCategories() {
  const categories = useInventoryCategories()
  const [editing, setEditing] = useState(null)
  const [search, setSearch] = useState('')
  const [notice, setNotice] = useState('')
  const term = searchKey(search)
  const rows = (categories.data ?? []).filter(row => searchKey(row.code).includes(term) || searchKey(row.name).includes(term))
  const open = row => { setNotice(''); setEditing(row) }
  function saved(category) {
    categories.replaceData(previous => [...(previous ?? []).filter(row => row.id !== category.id), category])
    categories.reload()
    setNotice((editing.id ? 'Đã cập nhật danh mục ' : 'Đã thêm danh mục ') + category.name + '.')
    setEditing(null)
    setSearch('')
  }
  return <section className="content-list-panel inventory-categories">
    <header className="inventory-stock-heading">
      <h2>Danh sách danh mục</h2>
      <Input allowClear prefix={<Icon name="search" size={16} />} value={search}
        aria-label="Tìm theo mã hoặc tên danh mục" placeholder="Tìm theo mã hoặc tên danh mục"
        onChange={event => setSearch(event.target.value)} />
      <button className="app-ui-button app-ui-button--primary" type="button" onClick={() => open({})}>
        <Icon name="plus" size={16} /> Thêm danh mục
      </button>
    </header>
    {notice && <p role="status">{notice}</p>}
    <DataTable vietnamese caption="Danh sách danh mục" rows={rows} clientPageSize={10}
      loading={categories.loading} error={categories.error?.message}
      errorAction={<button className="app-ui-button" onClick={categories.reload}>Thử lại</button>}
      columns={[
        { key: 'order', header: 'STT', align: 'center', render: (_, row) => rows.indexOf(row) + 1 },
        { key: 'code', header: 'Mã danh mục' },
        { key: 'name', header: 'Tên danh mục' },
        { key: 'skuCount', header: 'Số lượng SKU', align: 'center' },
        { key: 'actions', header: 'Thao tác', align: 'center', render: (_, row) =>
          <button className="app-ui-button" type="button" title="Chỉnh sửa danh mục"
            aria-label={'Chỉnh sửa danh mục ' + row.code} onClick={() => open(row)}><Icon name="pencil" size={16} /></button> },
      ]} />
    {editing && <CategoryDialog category={editing} onClose={() => setEditing(null)} onSaved={saved} />}
  </section>
}
