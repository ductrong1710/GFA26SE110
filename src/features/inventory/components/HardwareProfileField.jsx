export function HardwareProfileField({ label, options, value, onChange, disabled = false, loading = false }) {
  return <label>{label}<select value={value} onChange={event => onChange(event.target.value)} disabled={disabled}>
    <option value="">{loading ? 'Đang tải…' : options.length ? 'Chưa cấu hình' : 'Chưa có dữ liệu'}</option>
    {options.map(item => <option key={item.code} value={item.code}>{item.label}</option>)}
  </select></label>
}
