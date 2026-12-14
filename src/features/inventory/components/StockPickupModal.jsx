import { useState } from 'react'
import { Alert, Button, Checkbox, Empty, Input, Modal, Select, Tag } from 'antd'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { fieldKey } from '../utils/stockPreparation.js'

export function StockSerialSelect({ path, typeId, proposalLineId, value, seen, disabled, label, invalid, onChange }) {
  const [open, setOpen] = useState(false)
  const [search, setSearch] = useState('')
  const query = useApiQuery(JSON.stringify([path, typeId, proposalLineId, search]), signal =>
    api.request(path + '/serials', { signal, toast: false, query: { typeId, proposalLineId: proposalLineId ?? undefined, search } }),
  open && !disabled)
  const options = (query.data ?? []).map(serial => ({
    value: serial, label: serial, disabled: serial !== value && seen.has(serial),
  }))
  if (value && !options.some(option => option.value === value)) options.unshift({ value, label: value })
  return <Select aria-label={label} status={invalid ? 'error' : undefined} value={value || undefined}
    style={{ width: '100%' }} disabled={disabled} allowClear showSearch={{ filterOption: false, onSearch: setSearch }} loading={query.loading}
    placeholder="Chọn thiết bị trong kho" options={options}
    notFoundContent={query.error?.message || (query.loading ? 'Đang tải serial…' : 'Không có serial khả dụng.')}
    onOpenChange={next => { setOpen(next); if (!next) setSearch('') }}
    onChange={onChange} />
}

export function StockPickupModal({ group, path, usedElsewhere, disabled, onApply, onClose }) {
  const [search, setSearch] = useState('')
  const [scan, setScan] = useState('')
  const [selected, setSelected] = useState(() => [...new Set(group.entries.flatMap(entry => entry.serials).filter(Boolean))])
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const first = group.entries[0]
  const query = useApiQuery(JSON.stringify([path, group.id, search]), signal =>
    api.request(path + '/serials', { signal, toast: false,
      query: { typeId: group.id, proposalLineId: first.proposalLineId ?? undefined, search } }), !disabled)
  const capacity = group.entries.reduce((sum, entry) => sum + entry.serials.length, 0)
  const options = [...new Set([...selected, ...(query.data ?? [])])].filter(serial =>
    selected.includes(serial) || !usedElsewhere.has(serial))

  async function scanSerial(event) {
    event.preventDefault()
    const serial = scan.trim()
    if (!serial || disabled || busy) return
    if (usedElsewhere.has(serial) || selected.includes(serial)) return setError('Serial đã được chọn.')
    if (selected.length >= capacity) return setError('Đã đủ số lượng. Bỏ một mã trước khi thay thế.')
    setBusy(true)
    setError('')
    try {
      const result = await api.request(path + '/check-serial', { method: 'POST', retry: false, toast: false,
        body: { typeId: group.id, proposalLineId: first.proposalLineId, serial } })
      if (!result.valid) return setError(result.message)
      setSelected(previous => [...previous, serial])
      setScan('')
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  async function apply() {
    if (disabled || busy || selected.length > capacity) return
    const retained = new Set()
    const next = group.entries.map(entry => ({ ...entry, serials: entry.serials.map(serial => {
      if (!serial || !selected.includes(serial) || retained.has(serial)) return ''
      retained.add(serial)
      return serial
    }) }))
    const added = selected.filter(serial => !retained.has(serial))
    for (const entry of next) entry.serials = entry.serials.map(serial => serial || added.shift() || '')
    setBusy(true)
    setError('')
    try {
      const verified = {}
      for (const entry of next) {
        for (const [index, serial] of entry.serials.entries()) {
          if (!serial) continue
          const result = await api.request(path + '/check-serial', { method: 'POST', retry: false, toast: false,
            body: { typeId: entry.typeId, proposalLineId: entry.proposalLineId, serial } })
          if (!result.valid) throw new Error(serial + ' · ' + result.message)
          verified[fieldKey(entry, index)] = { ...result, serial }
        }
      }
      onApply(next, verified)
    } catch (err) {
      setError(err.message)
    } finally {
      setBusy(false)
    }
  }

  return <Modal title="Chọn thiết bị từ kho" open width={880} onCancel={onClose}
    closable={!busy} keyboard={!busy} mask={{ closable: false }}
    footer={<><Button disabled={busy} onClick={onClose}>Hủy</Button>
      <Button type="primary" className="stock-pickup-confirm" loading={busy}
        disabled={disabled || selected.length > capacity} onClick={apply}>Xác nhận lựa chọn</Button></>}>
    <div className="stock-pickup-modal">
      <div className="stock-pickup-heading"><strong>{group.name} · {group.sku || 'Chưa có SKU'}</strong>
        <Tag>Đã chọn {selected.length}/{capacity}</Tag></div>
      <Input aria-label="Quét mã thiết bị" placeholder="Quét mã hoặc nhập serial rồi nhấn Enter"
        maxLength={120} value={scan} readOnly={busy || disabled} onPressEnter={scanSerial}
        onChange={event => setScan(event.target.value)} />
      <Input.Search placeholder="Tìm theo mã serial" aria-label="Tìm theo mã serial" maxLength={120}
        allowClear loading={query.loading} disabled={busy || disabled}
        onSearch={setSearch} onChange={event => { if (!event.target.value) setSearch('') }} />
      {error && <Alert type="error" showIcon title={error} />}
      {query.error && <Alert type="warning" showIcon title={query.error.message}
        action={<Button size="small" onClick={query.reload}>Thử lại</Button>} />}
      <div className="stock-pickup-options" aria-busy={query.loading}>
        {options.map(serial => {
          const checked = selected.includes(serial)
          return <div key={serial} className="stock-pickup-option">
            <Checkbox checked={checked} disabled={busy || disabled || (!checked && selected.length >= capacity)}
              onChange={event => setSelected(previous => event.target.checked ? [...previous, serial] : previous.filter(code => code !== serial))}>
              {serial}
            </Checkbox>
            <Tag color={checked ? 'blue' : 'green'}>{checked ? 'Đã chọn' : 'Khả dụng'}</Tag>
          </div>
        })}
        {!options.length && !query.error && <Empty image={Empty.PRESENTED_IMAGE_SIMPLE}
          description={query.loading ? 'Đang tải serial…' : 'Không còn thiết bị phù hợp để nhận tại kho.'} />}
      </div>
    </div>
  </Modal>
}
