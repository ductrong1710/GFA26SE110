import { useState } from 'react'
import { Tabs } from 'antd'
import { api } from '../../../shared/api'
import { measurementLabels } from '../../installations/api/installationHardware'
import { DataTable } from '../../../shared/ui'

const imports = '/api/admin/inventory/imports'
const roles = { SENSOR: 'Cảm biến', SENSOR_GATEWAY: 'Gateway cảm biến', UAV_GATEWAY: 'Gateway UAV', UAV: 'Máy bay UAV', OTHER: 'Khác' }
const money = amount => amount == null ? '—' : BigInt(amount).toLocaleString('vi-VN') + ' ₫'
const sheets = [
  { name: 'Danh_Muc', key: 'categories', columns: [{ key: 'code', header: 'Mã danh mục' }, { key: 'name', header: 'Tên danh mục' }] },
  { name: 'San_Pham', key: 'products', columns: [{ key: 'sku', header: 'SKU' }, { key: 'categoryCode', header: 'Danh mục' },
    { key: 'title', header: 'Tên sản phẩm' },
    { key: 'image', header: 'Ảnh trong tệp', render: image => image
      ? <img alt="Ảnh sản phẩm" width="56" height="56" style={{ objectFit: 'contain' }} src={`data:${image.contentType};base64,${image.dataBase64}`} /> : '—' },
    { key: 'deploymentRole', header: 'Loại thiết bị', render: role => roles[role] ?? role }, { key: 'driverCode', header: 'Loại cảm biến' },
    { key: 'measurements', header: 'Chức năng đo', render: measurements => measurements.map(code => measurementLabels[code] ?? code).join(' · ') || '—' },
    { key: 'description', header: 'Mô tả' }, { key: 'technicalSpecifications', header: 'Thông số kỹ thuật' }] },
  { name: 'Nhap_Kho', key: 'serials', columns: [
    { key: 'sku', header: 'SKU' }, { key: 'batchCode', header: 'Mã lô' }, { key: 'quantity', header: 'Số lượng' },
    { key: 'unitVnd', header: 'Đơn giá nhập', render: money }, { key: 'totalVnd', header: 'Thành tiền', render: money },
    { key: 'importDate', header: 'Ngày nhập' }, { key: 'supplier', header: 'Nhà cung cấp' }, { key: 'note', header: 'Ghi chú' }] },
]

function WorkbookPreview({ preview }) {
  const legacy = preview.issues.some(issue => issue.sheet === 'Nhap_Kho_Serial')
  return <>
    <p role="status">{preview.validDevices}/{preview.totalDevices} thiết bị hợp lệ · {money(preview.totalPurchaseVnd)}</p>
    {preview.issues.length > 0 && <p role="alert">Có {preview.issues.length} lỗi. Sửa tệp và kiểm tra lại trước khi nhập kho.</p>}
    {preview.issues.filter(issue => !sheets.some(sheet => sheet.name === issue.sheet)).map((issue, index) =>
      <p key={index}>{issue.sheet} · {issue.message}</p>)}
    <Tabs defaultActiveKey="serials" className="inventory-workbook-tabs" animated={false} items={sheets.map(sheet => {
      const issues = preview.issues.filter(issue => issue.sheet === sheet.name)
      const rows = preview[sheet.key].map(row => ({ ...row, id: row.row }))
      return {
        key: sheet.key,
        label: sheet.name + (issues.length ? ` (${issues.length} lỗi)` : ''),
        children: <>
          <DataTable vietnamese clientPageSize={10} caption={sheet.name} rows={rows} columns={[
            { key: 'row', header: 'Dòng' },
            ...(legacy && sheet.key === 'serials' ? [{ key: 'serial', header: 'Mã cũ' }, { key: 'receiptCode', header: 'Phiếu cũ' }] : []),
            ...sheet.columns,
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
  const [acknowledged, setAcknowledged] = useState(false)
  const [result, setResult] = useState(null)
  const upload = confirm => run(async () => {
    if (!confirm) {
      setPreview(null)
      setAcknowledged(false)
    }
    const body = new FormData()
    body.append('file', file)
    if (confirm && preview?.warnings?.length) {
      if (!acknowledged || !preview.confirmationKey) return
      body.append('confirmationKey', preview.confirmationKey)
    }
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
    <p>Với cảm biến, chọn DriverCode ở cột F của San_Pham. Cột G tự điền chức năng đo tương ứng.</p>
    <p>Cột D (Hình ảnh) của San_Pham không bắt buộc. Chèn một ảnh PNG hoặc JPEG dạng “Đặt trên ô”, góc trên trái trong cột D cùng dòng SKU. Để trống để giữ ảnh hiện có.</p>
    <p><strong>Nhập thêm sản phẩm đã có</strong> — Chỉ điền Nhap_Kho. Chọn SKU ở cột A và đối chiếu tên sản phẩm ở cột H.</p>
    <p><strong>Thêm sản phẩm mới</strong> — Điền San_Pham, chọn danh mục ở cột B rồi chọn SKU mới trong Nhap_Kho. Chỉ điền Danh_Muc khi tạo danh mục mới.</p>
    <p>Tải lại mẫu để cập nhật danh sách từ kho. Mỗi dòng nhập cần SKU, mã lô, số lượng, đơn giá và ngày nhập. Các dòng cùng ngày tạo một phiếu. Tối đa 500 thiết bị và 1,5 MB mỗi tệp. Mã nội bộ được cấp khi xác nhận.</p>
    <label>Tệp Excel<input type="file" accept=".xlsx" disabled={busy} onChange={event => { setFile(event.target.files[0]); setPreview(null); setAcknowledged(false) }} /></label>
    <button type="button" className="app-ui-button" disabled={!file || busy} onClick={() => upload(false)}>Kiểm tra dữ liệu</button>
    {busy && <p role="status">Đang xử lý tệp Excel…</p>}
    {preview && <>
      <WorkbookPreview preview={preview} />
      {preview.warnings?.length > 0 && <section className="app-ui-section-card app-ui-card-body">
        <strong role="alert">Có thể nhập trùng hàng</strong>
        <ul>{preview.warnings.map(warning => <li key={warning}>{warning}</li>)}</ul>
        <label><input type="checkbox" checked={acknowledged} disabled={busy}
          onChange={event => setAcknowledged(event.target.checked)} />
          Tôi đã kiểm tra và muốn nhập thêm toàn bộ số lượng trong tệp, kể cả các dòng trùng.
        </label>
      </section>}
      <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy || !preview.validDevices || preview.issues.length > 0 ||
        (preview.warnings?.length > 0 && (!acknowledged || !preview.confirmationKey))}
        onClick={() => upload(true)}>Xác nhận nhập kho</button>
    </>}
  </div>
}
