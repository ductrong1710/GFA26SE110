import { withoutCheck } from '../utils/reportVerification.js'

export const farmFieldPlaceholders = {
  farmName: 'Ví dụ: Trang trại An Phú',
  address: 'Ví dụ: Số 12, đường Nguyễn Trãi, xã An Phú',
  declaredArea: 'Ví dụ: 2,5',
  crop: 'Ví dụ: Xoài',
  description: 'Miêu tả tình trạng trang trại, cây trồng, địa hình, nguồn điện, …',
  monitoringNeeds: 'Ví dụ: Theo dõi độ ẩm đất để điều chỉnh lịch tưới.',
}

export const zoneFieldPlaceholders = {
  name: 'Ví dụ: Khu A',
  crop: 'Ví dụ: Điều',
  growth: 'Ví dụ: 3 năm tuổi, đang ra hoa',
  description: 'Ví dụ: Khu phía bắc, địa hình dốc nhẹ, gần đường nội bộ và mương nước.',
  cropCondition: 'Ví dụ: Một số cây có lá héo vào buổi trưa.',
  declaredAreaHa: 'Ví dụ: 0,5',
  powerNotes: 'Ví dụ: Ổ cắm gần nhất cách khu vực 30 m.',
  problem: 'Ví dụ: Đất ở cuối khu thường khô trước kỳ tưới.',
  rentalMonths: 'Nhập số tháng thuê',
  notes: 'Ví dụ: Đặt cảm biến ngoài lối đi của máy móc.',
}

export function Field({ record, name, label, change, type = 'text', options, error, inputRef, placeholder }) {
  const props = { ref: inputRef, 'data-report-field': name, 'aria-label': label, 'aria-invalid': error ? true : undefined, value: record[name] ?? '', onChange: e => change(name, e.target.value) }
  return <label>{label}{options ? <select {...props}>{Object.entries(options).map(([value, text]) =>
    <option key={value} value={value}>{text}</option>)}</select> : type === 'textarea' ?
      <textarea maxLength={4000} placeholder={placeholder} {...props} /> : <input type={type} min={type === 'number' ? 0 : undefined}
        step={type === 'number' ? 'any' : undefined} maxLength={name === 'address' ? 500 : 150} placeholder={placeholder} {...props} />}{error && <small className="online-field-error" role="alert">{error}</small>}</label>
}

export function VerificationChoices({ fields, checks, change, automatic = [] }) {
  return <fieldset><legend>Xác minh tại vườn</legend>
    <div className="online-report-fields">
      {fields.map(([kind, label, value]) => <label key={kind}>{label}
        <select value={value?.trim() && (checks.includes(kind) || automatic.includes(kind)) ? 'VERIFIED' : 'UNVERIFIED'}
          disabled={!value?.trim() || automatic.includes(kind)}
          onChange={event => change(event.target.value === 'VERIFIED' ? [...checks, kind] : withoutCheck(checks, kind))}>
          <option value="UNVERIFIED">Chưa xác minh</option>
          <option value="VERIFIED">Đã xác minh</option>
        </select>
      </label>)}
    </div>
  </fieldset>
}
