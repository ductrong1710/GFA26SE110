import { useState } from 'react'
import { Tabs } from 'antd'
import { api } from '../../../shared/api'
import { formatVnd } from '../../../shared/utils/display'
import { DataTable } from '../../../shared/ui'
import FirmwareDriverField from './FirmwareDriverField'

const imports = '/api/admin/inventory/imports'
const sheets = [
  { name: 'Danh_Muc', key: 'categories', columns: [{ key: 'code', header: 'Mã danh mục' }, { key: 'name', header: 'Tên danh mục' }] },
  { name: 'San_Pham', key: 'products', columns: [{ key: 'sku', header: 'SKU' }, { key: 'categoryCode', header: 'Danh mục' },
    { key: 'title', header: 'Tên sản phẩm' }, { key: 'image', header: 'Ảnh', render: image => image &&
      <img alt="" width="56" height="56" src={`data:${image.contentType};base64,${image.dataBase64}`} /> },
    { key: 'deploymentRole', header: 'Loại thiết bị' }, { key: 'driverCode', header: 'Mã trình điều khiển' }, { key: 'boardProfile', header: 'Cấu hình bo mạch' },
    { key: 'firmwareDriverId', header: 'Mã định danh trình điều khiển', render: value => value ?? '—' },
    { key: 'measurements', header: 'Chức năng đo', render: measurements => measurements.join(' · ') || '—' },
    { key: 'description', header: 'Mô tả' }, { key: 'technicalSpecifications', header: 'Thông số kỹ thuật' }] },
  { name: 'Nhap_Kho_Serial', key: 'serials', columns: [{ key: 'receiptCode', header: 'Mã phiếu' }, { key: 'importDate', header: 'Ngày nhập' },
    { key: 'sku', header: 'SKU' }, { key: 'serial', header: 'Số sê-ri' },
    { key: 'purchasePrice', header: 'Giá nhập', render: price => price == null ? '—' : formatVnd(price) },
    { key: 'batchCode', header: 'Lô hàng' }, { key: 'supplier', header: 'Nhà cung cấp' }, { key: 'note', header: 'Ghi chú' }] },
]

function WorkbookPreview({ preview }) {
  return <>
    <p role="status">{preview.validDevices}/{preview.totalDevices} thiết bị hợp lệ · {formatVnd(preview.totalPurchaseValue)}</p>
    {preview.issues.length > 0 && <p role="alert">Có {preview.issues.length} lỗi. Sửa tệp và kiểm tra lại trước khi nhập kho.</p>}
    {preview.issues.filter(issue => !sheets.some(sheet => sheet.name === issue.sheet)).map((issue, index) =>
      <p key={index}>{issue.sheet} · {issue.message}</p>)}
    <Tabs className="inventory-workbook-tabs" animated={false} items={sheets.map(sheet => {
      const issues = preview.issues.filter(issue => issue.sheet === sheet.name)
      const rows = preview[sheet.key].map(row => ({ ...row, id: row.row }))
      return {
        key: sheet.key,
        label: sheet.name + (issues.length ? ` (${issues.length} lỗi)` : ''),
        children: <>
          <DataTable vietnamese clientPageSize={10} caption={sheet.name} rows={rows} columns={[
            { key: 'row', header: 'Dòng' }, ...sheet.columns,
            { key: 'exists', header: 'Trạng thái', render: (exists, row) =>
              issues.some(issue => issue.row === row.row) ? 'Có lỗi' : exists ? 'Đã tồn tại' : 'Mới' },
          ]} />
          {issues.length > 0 && <DataTable vietnamese clientPageSize={10} caption={`Lỗi ${sheet.name}`}
            rows={issues.map((issue, index) => ({ ...issue, id: index }))} columns={[
              { key: 'row', header: 'Dòng' }, { key: 'column', header: 'Cột' }, { key: 'message', header: 'Lỗi' },
            ]} />}
        </>,
      }
    })} />
  </>
}

export default function InventoryWorkbookImport({ run, busy, onImported, onSaved }) {
  const [file, setFile] = useState(null)
  const [preview, setPreview] = useState(null)
  const [result, setResult] = useState(null)
  const [firmwareDriverId, setFirmwareDriverId] = useState(0)
  const upload = confirm => run(async () => {
    const body = new FormData()
    body.append('file', file)
    const data = await api.request(imports + '/excel' + (confirm ? '' : '/preview'), { method: 'POST', body, toast: false })
    if (confirm) {
      setResult(data)
      onImported()
    } else setPreview(data)
  })
  const download = () => run(async () => {
    const blob = await api.request(imports + '/template', { responseType: 'blob' })
    const url = URL.createObjectURL(blob)
    const link = document.createElement('a')
    link.href = url
    link.download = 'NhapKho.xlsx'
    link.click()
    setTimeout(() => URL.revokeObjectURL(url), 1000)
  })

  if (result) return <div className="management-form">
    <p role="status">{result.alreadyImported ? 'Tệp đã được nhập trước đó.' : 'Đã nhập kho thành công.'}</p>
    <ul>{result.receipts.map(receipt => <li key={receipt.id}>{receipt.code} · {receipt.quantity} thiết bị</li>)}</ul>
    <button type="button" className="app-ui-button app-ui-button--primary" onClick={onSaved}>Hoàn tất</button>
  </div>

  return <div className="management-form inventory-workbook-form">
    <button type="button" className="app-ui-button" disabled={busy} onClick={download}>Tải Excel mẫu</button>
    <details><summary>Tra cứu trình điều khiển phần mềm nhúng cho Excel</summary>
      <FirmwareDriverField value={firmwareDriverId} onChange={setFirmwareDriverId} disabled={busy} />
      <p>Điền ID đã chọn vào cột K — FirmwareDriverId của sheet San_Pham cho SKU cảm biến. Để trống để kế thừa SKU đã có. DriverCode lắp đặt vẫn là lựa chọn riêng.</p>
    </details>
    <p>Danh_Muc lưu danh mục, San_Pham lưu một dòng mỗi SKU, Nhap_Kho_Serial lưu một dòng mỗi thiết bị. Đặt ảnh PNG hoặc JPEG ở cột D của San_Pham bằng kiểu Đặt trên ô (Place over Cells). Tối đa 500 dòng mỗi sheet và 1,5 MB.</p>
    <label>Tệp Excel<input type="file" accept=".xlsx" disabled={busy} onChange={event => { setFile(event.target.files[0]); setPreview(null) }} /></label>
    <button type="button" className="app-ui-button" disabled={!file || busy} onClick={() => upload(false)}>Kiểm tra dữ liệu</button>
    {busy && <p role="status">Đang xử lý tệp Excel…</p>}
    {preview && <>
      <WorkbookPreview preview={preview} />
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || !preview.validDevices || preview.issues.length > 0}
        onClick={() => upload(true)}>Xác nhận nhập kho</button>
    </>}
  </div>
}
