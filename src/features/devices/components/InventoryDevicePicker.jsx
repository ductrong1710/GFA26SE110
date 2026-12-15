import { useEffect, useId, useState } from 'react'
import { Select } from 'antd'
import { api } from '../../../shared/api'

export default function InventoryDevicePicker({ role, selected, onSelect, disabled }) {
  const id = useId()
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [retry, setRetry] = useState(0)
  const [result, setResult] = useState({ items: [], loading: true })
  useEffect(() => {
    const controller = new AbortController()
    const timer = setTimeout(async () => {
      try {
        const { items, pagination } = await api.get('/api/admin/inventory/registration-candidates',
          { deploymentRole: role, search: search.trim(), page, pageSize: 20 }, controller.signal)
        if (controller.signal.aborted) return
        setResult(previous => ({ items: page === 1 ? items : [...previous.items, ...items],
          more: page < pagination.totalPages }))
        if (!search && page === 1 && pagination.totalItems === 1 && items.length === 1) onSelect(items[0])
      } catch (error) {
        if (!controller.signal.aborted) setResult({ items: [], error: error.message || 'Không thể tải thiết bị từ kho.' })
      }
    }, search ? 250 : 0)
    return () => { clearTimeout(timer); controller.abort() }
  }, [role, search, page, retry, onSelect])
  const find = value => {
    if (value === search) return
    setSearch(value)
    setPage(1)
    setResult({ items: [], loading: true })
  }
  const { items, more, loading, error } = result
  const status = loading ? 'Đang tìm thiết bị…' : 'Không có thiết bị chưa đăng ký phù hợp.'
  return <div className="inventory-device-picker">
    <label htmlFor={id}>Chọn thiết bị từ kho</label>
    <Select id={id} aria-label="Chọn thiết bị từ kho" aria-required="true" size="large" disabled={disabled}
      value={selected ? { value: selected.inventoryDeviceId, label: selected.deviceCode } : undefined}
      labelInValue loading={!!loading} placeholder="Tìm sê-ri, SKU, tên hoặc mã lô"
      showSearch={{ filterOption: false, onSearch: find }} onOpenChange={open => { if (!open) find('') }}
      getPopupContainer={node => node.closest('.inventory-device-picker')} notFoundContent={error || status}
      options={items.map(item => ({ value: item.inventoryDeviceId, label: item.deviceCode, item }))}
      optionRender={({ data: { item } }) => <div style={{ whiteSpace: 'normal', overflowWrap: 'anywhere' }}>
        <strong>{item.deviceCode}</strong> · {item.title}
        <div>{item.sku} · {item.issued ? 'Đã cấp phát' : 'Trong kho'} · Chưa đăng ký</div>
      </div>}
      virtual={false} onChange={(_, option) => onSelect(option.item)}
      onPopupScroll={({ currentTarget: list }) => {
        if (more && !loading && list.scrollTop + list.clientHeight >= list.scrollHeight - 12) {
          setResult({ items, loading: true })
          setPage(page + 1)
        }
      }} />
    {error ? <div role="alert">{error} <button type="button" className="app-ui-button"
      onClick={() => { setResult({ items: [], loading: true }); setPage(1); setRetry(retry + 1) }}>Thử lại</button></div>
      : (loading || !items.length) && <small role="status">{status}</small>}
    {selected && <div className="management-note">
      <strong>{selected.title}</strong> · SKU {selected.sku}
      <div>Sê-ri kho {selected.deviceCode} · {selected.issued ? 'Đã cấp phát' : 'Trong kho'}</div>
      <div>{selected.batchCode && 'Lô ' + selected.batchCode + ' · '}Ngày nhập {selected.importDate.split('-').reverse().join('/')}</div>
      {selected.boardProfile && <div>Bo mạch {selected.boardProfile}</div>}
      {selected.technicalSpecifications && <div>Thông số kỹ thuật · {selected.technicalSpecifications}</div>}
    </div>}
  </div>
}
