export function HardwareProfileField({ label, options, value, onChange, disabled = false, loading = false }) {
  return <label>{label}<select required value={value} onChange={event => onChange(event.target.value)} disabled={disabled}>
    <option value="">{loading ? 'Đang tải…' : options.length ? 'Chọn loại cảm biến' : 'Chưa có dữ liệu'}</option>
    {options.map(item => <option key={item.code} value={item.code}>{item.label}</option>)}
  </select></label>
}
