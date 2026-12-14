import { useId, useState } from 'react'
import { Select, Tooltip } from 'antd'

function modelName(device, title) {
  const name = device.name?.trim() || device.sku
  if (!name) return '—'
  const prefix = /gateway/i.test(title) ? /^sensor gateway\b/i
    : /cảm biến/i.test(title) ? /^cảm biến(?=\s|[-–—:])/i : null
  return (prefix ? name.replace(prefix, '').replace(/^\s*[-–—:]?\s*/, '') : name) || device.sku || name
}

function Serial({ value }) {
  return <Tooltip title={value} mouseEnterDelay={0.4}>
    <span className="placement-serial">{value}</span>
  </Tooltip>
}

export default function PlacementDeviceSelect({ title, devices, value, onChange, disabled, placeholder, scopeName, required, optionStatus, summary }) {
  const id = useId()
  const [open, setOpen] = useState(false)
  const options = devices.map(device => ({
    value: String(device.serialId), label: device.serial, device,
    search: [device.serial, device.sku, device.name].join(' ').toLowerCase(),
  }))
  return <div className="placement-picker">
    <div className="placement-picker-heading">
      <label htmlFor={id}>{title}</label>
      {summary && <span role="status">{summary}</span>}
    </div>
    <Tooltip title={open ? null : options.find(row => row.value === String(value))?.label}>
    <Select id={id} aria-label={title} aria-required={required} disabled={disabled} size="large" onOpenChange={setOpen}
      value={value ? String(value) : undefined} options={options} placeholder={placeholder ?? 'Chọn ' + title}
      onChange={id => onChange(id ?? '')} allowClear={!required} popupMatchSelectWidth
      getPopupContainer={trigger => trigger.closest('dialog') ?? document.body}
      classNames={{ popup: { root: 'placement-picker-popup' } }}
      showSearch={{ filterOption: (input, option) => option.search.includes(input.trim().toLowerCase()) }}
      notFoundContent="Không tìm thấy thiết bị" listHeight={240} listItemHeight={60}
      labelRender={({ label }) => <span className="placement-serial">{label}</span>}
      optionRender={({ data: { device } }) => {
        const spare = device.lineId == null
        const status = optionStatus?.(device)
        const model = [scopeName?.(device.zoneId), modelName(device, title)].filter(Boolean).join(' · ')
        return <div className="placement-choice">
          <svg viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="1.8">
            <rect x="3" y="3" width="18" height="18" rx="3" />
            <path d="M15 3v5H9m0 13v-5h6" />
            <circle cx="8" cy="8" r="2" /><circle cx="16" cy="16" r="2" />
          </svg>
          <div><Serial value={device.serial} /><small title={model}>{model}</small></div>
          <span className={spare ? 'is-spare' : ''}>
            {status && <span className="placement-progress" data-tone={status.tone}>{status.label}</span>}
            {spare ? 'Dự phòng' : 'Chính'}
          </span>
        </div>
      }} />
    </Tooltip>
  </div>
}
