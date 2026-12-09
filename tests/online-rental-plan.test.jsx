import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { MemoryRouter } from 'react-router-dom'
import { api } from '../src/shared/api'
import OnlineConsultationReport from '../src/features/consultations/components/OnlineConsultationReport'
import SiteVisitWorkProgressPanel from '../src/features/consultations/components/SiteVisitWorkProgressPanel'

const farmCatalog = ['UAV', 'UAV_GATEWAY'].map((deploymentRole, index) => ({
  id: 100 + index, title: deploymentRole, sku: deploymentRole, deploymentRole, availableQuantity: 30,
  estimatedMonthlyRentVnd: 0, revision: 1,
}))
const farmBoundary = { type: 'Polygon', coordinates: [[[106, 10], [107, 10], [106, 11], [106, 10]]] }
vi.mock('../src/features/consultations/components/ConsultationReportMap', () => ({
  default: ({ onBoundary, onDeleteBoundary, drawTarget }) => onBoundary ? <>
    <button onClick={() => onBoundary('farm', farmBoundary)}>Xác định polygon kiểm thử</button>
    {onDeleteBoundary && <button onClick={() => onDeleteBoundary('farm')}>Xóa Farm kiểm thử</button>}
    {drawTarget && drawTarget !== 'farm' && <button onClick={() => onBoundary(drawTarget, {
      type: 'Polygon', coordinates: [[[106.1, 10.1], [106.2, 10.1], [106.1, 10.2], [106.1, 10.1]]],
    })}>Vẽ Zone kiểm thử</button>}
  </> : null,
  zoneColor: () => 'green',
}))

const supplementPolicy = version => ({
  policyVersionId: version, policyVersionCode: 'CROPFLEX-' + version,
  basic: { packageRateBps: version === 1 ? 500 : 600, supportRateBps: 2000, supportMultiplier: 2 },
  standard: { packageRateBps: version === 1 ? 1000 : 1200, supportRateBps: 5000, supportMultiplier: 3 },
  premium: { packageRateBps: version === 3 ? 1600 : 1500, supportRateBps: 10000, supportMultiplier: 3 },
})
const fixtureZone = (index, packageCode, price = 500000, quantity = 1, months = 12) => ({
  key: 'key-' + index, name: 'Zone ' + index, declaredAreaHa: 1, verification: 'UNVERIFIED', power: 'UNKNOWN',
  crop: 'Lúa', growth: 'Đẻ nhánh', description: 'Khu canh tác', cropCondition: 'Sinh trưởng bình thường', notes: 'Không có',
  rentalMonths: months, deviceRecommendations: [{ publicContentId: 9, monthlyRentVnd: price, quantity, priceRevision: 1 }],
  cropFlex: packageCode === 'NONE' ? { packageCode } : { packageCode, policyVersionId: 1, policyVersionCode: 'CROPFLEX-1',
    previewTerms: supplementPolicy(1)[packageCode.toLowerCase()] },
})
function supplementFixture(zones, step = 1, farmOverrides = {}) {
  const editorHandle = { current: null }
  const onSubmitted = vi.fn()
  let draft = { id: 95, version: 1, revision: 1, status: 'Draft', content: {
    farmName: 'Vườn kiểm thử', address: 'Đồng Nai', areaUnit: 'ha', boundary: farmBoundary, draftStep: step,
    rentalPlanVersion: 1, verification: 'CUSTOMER', monitoringNeeds: 'Độ ẩm', notes: 'Theo dõi', zones,
    declaredArea: 3, crop: 'Lúa', description: 'Đất bằng', requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
    ...farmOverrides,
  } }
  const state = { policy: supplementPolicy(1), price: zones[0].deviceRecommendations[0]?.monthlyRentVnd ?? 500000,
    revision: 1, submits: 0 }
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/crop-flex-policy')) {
      await state.gate
      return state.policy
    }
    if (path.endsWith('/rental-catalog')) return [...farmCatalog, { id: 9, title: 'DHT11', availableQuantity: 30,
      estimatedMonthlyRentVnd: state.price, revision: state.revision }]
    if (path.endsWith('/online-report')) {
      if (state.failRead) throw Object.assign(new Error('Mất mạng'), { status: 0 })
      return [draft]
    }
    if (options?.responseType === 'blob' || path.endsWith('/image')) return null
    if (path.endsWith('/draft')) {
      if (state.failSave) throw Object.assign(new Error('Mất mạng'), { status: 0 })
      draft = { ...draft, version: draft.version + 1, content: options.body.content }
      return draft
    }
    if (path.endsWith('/submit')) {
      state.submits++
      if (state.loseSubmitResponse) {
        if (state.commitSubmit) draft = { ...draft, status: 'Pending', version: draft.version + 1, submittedAt: new Date().toISOString() }
        state.failRead = !state.commitSubmit
        throw Object.assign(new Error('Timeout'), { status: 0 })
      }
      if (state.submitResponse) return state.submitResponse
      if (state.conflictOnSubmit) {
        state.policy = supplementPolicy(3)
        throw Object.assign(new Error('Chính sách CropFlex đã thay đổi'), {
          status: 409, errors: [{ field: 'cropFlexPolicyVersion' }],
        })
      }
      return { ...draft, status: 'Pending', version: draft.version + 1 }
    }
    return []
  })
  const open = () => render(<MemoryRouter><OnlineConsultationReport key={95} row={{ id: 95 }} editable
    mode="edit" editorHandle={editorHandle} onSubmitted={onSubmitted} /></MemoryRouter>)
  return { open, state, onSubmitted, persisted: () => draft.content }
}
const hit = (name, scope = screen) => fireEvent.click(scope.getByRole('button', { name, exact: true }))
async function requestReportSubmission() {
  await waitFor(() => expect(screen.getByRole('table', { name: 'Tổng hợp thiết bị theo SKU' }).textContent).toContain('UAV_GATEWAY'))
  fireEvent.click(screen.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }))
}
const reportTotal = label => screen.getByText(label, { exact: true, selector: '.report-review-total' })
  .querySelector('strong').textContent
const zoneDialog = async () => within(await screen.findByRole('dialog', { name: /Chỉnh sửa thông tin khu vực|Thiết lập khu vực canh tác/ }))
const compareDialog = async () => within(await screen.findByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' }))
async function editSupplementZone(index) {
  fireEvent.click(await screen.findByRole('button', { name: new RegExp('^Zone ' + index) }))
  hit('Chỉnh sửa thông tin')
  return zoneDialog()
}

it.each(['3', '6', '9', '12'])('clears only the rental duration error when choosing %s months', async months => {
  const zone = { ...fixtureZone(1, 'NONE', 27500, 4, null), declaredAreaHa: null }
  const { open } = supplementFixture([zone])
  open()
  const popup = await editSupplementZone(1)
  hit('Lưu khu vực', popup)
  expect(popup.getByText('Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.')).toBeTruthy()
  fireEvent.change(popup.getByLabelText('Thời hạn thuê dự kiến (tháng)'), { target: { value: months } })
  expect(popup.queryByText('Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.')).toBeNull()
  expect(popup.getByText('Nhập diện tích lớn hơn 0 và không vượt quá 10¹² ha.')).toBeTruthy()
  if (months === '6') expect(popup.getByText(/4 thiết bị · 110\.000.*660\.000/)).toBeTruthy()
})

it.each(['BASIC', 'STANDARD', 'PREMIUM'])('warns under equipment when the selected %s Zone becomes empty', async code => {
  const { open } = supplementFixture([fixtureZone(1, code)])
  open()
  const popup = await editSupplementZone(1)
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '0' } })
  const warning = popup.getByText(/Chưa có thiết bị thuê/).closest('[role="alert"]')
  expect(warning.previousElementSibling.getAttribute('data-report-field')).toBe('devices')
  expect(popup.getByRole('radio', { checked: true }).value).toBe('on')
  expect(popup.getByRole('radio', { checked: true }).closest('label').textContent.toUpperCase()).toContain(code)
  expect(popup.getByText('Chưa đủ điều kiện tính phí.')).toBeTruthy()
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '1' } })
  expect(popup.queryByText(/Chưa có thiết bị thuê/)).toBeNull()
  expect(popup.queryByText('Chưa đủ điều kiện tính phí.')).toBeNull()
})

it('lists multiple submit issues and edits the Zone indicated by the validation', async () => {
  const zone = { ...fixtureZone(1, 'STANDARD'), rentalMonths: null }
  const { open, state } = supplementFixture([zone], 2)
  open()
  await requestReportSubmission()
  const list = screen.getByText('Báo cáo chưa đủ điều kiện gửi').closest('[role="alert"]')
  expect(list.textContent).toContain('Zone 1')
  expect(list.textContent).toContain('Chọn thời hạn thuê')
  expect(list.textContent).toContain('CropFlex Standard chưa đủ điều kiện')
  expect(state.submits).toBe(0)
  hit('Chỉnh sửa', within(list.querySelector('li')))
  const popup = await zoneDialog()
  expect(popup.getByLabelText('Tên khu vực').value).toBe('Zone 1')
  expect(popup.getByLabelText('Số lượng DHT11').value).toBe('1')
})

it('allows opening the summary without a boundary and opens the correct second Zone by key', async () => {
  const original = fixtureZone(1, 'NONE')
  const second = { ...fixtureZone(2, 'STANDARD'), cropCondition: '' }
  const { open, state } = supplementFixture([original, second], 0, { boundary: null })
  open()
  fireEvent.click(await screen.findByRole('button', { name: '3. Tổng hợp và gửi báo cáo' }))
  hit('Gửi quản trị viên phê duyệt')
  const mapIssue = screen.getByText('Chưa xác định ranh giới trang trại trên bản đồ.')
  hit('Chỉnh sửa', within(mapIssue.closest('li')))
  expect(screen.getByRole('button', { name: '2. Bản đồ và khu vực canh tác' }).getAttribute('aria-current')).toBe('step')
  hit('Xác định polygon kiểm thử')
  hit('3. Tổng hợp và gửi báo cáo')
  const cropIssue = screen.getByText('Chưa nhập tình trạng cây trồng.')
  expect(cropIssue.closest('li').textContent).toContain('Zone 2')
  hit('Chỉnh sửa', within(cropIssue.closest('li')))
  const popup = await zoneDialog()
  expect(popup.getByLabelText('Tên khu vực').value).toBe('Zone 2')
  expect(popup.getByRole('radio', { name: /^CropFlex Standard/ }).checked).toBe(true)
  expect(state.submits).toBe(0)
})

it('discards only the unsaved Zone when canceling creation', async () => {
  const { open, persisted } = supplementFixture([fixtureZone(1, 'BASIC')])
  open()
  fireEvent.click(await screen.findByRole('button', { name: 'Thêm khu vực' }))
  fireEvent.click(screen.getByRole('button', { name: /Tạo khu vực thủ công/ }))
  const popup = await zoneDialog()
  fireEvent.change(popup.getByLabelText('Tên khu vực'), { target: { value: 'Zone chưa lưu' } })
  hit('Hủy', popup)
  hit('Hủy tạo khu vực', within(screen.getByRole('dialog', { name: 'Hủy tạo khu vực?' })))
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().draftEditor).toBeNull())
  expect(persisted().zones.map(zone => [zone.key, zone.cropFlex.packageCode])).toEqual([['key-1', 'BASIC']])
})

it('blocks duplicate submission and links a server validation error back to its Zone', async () => {
  const { open, state } = supplementFixture([fixtureZone(1, 'NONE')], 2)
  let rejectSubmit
  state.submitResponse = new Promise((_, reject) => { rejectSubmit = reject })
  open()
  await requestReportSubmission()
  const confirmation = await screen.findByRole('button', { name: 'Xác nhận gửi báo cáo' })
  fireEvent.click(confirmation)
  expect(confirmation.disabled).toBe(true)
  fireEvent.click(confirmation)
  await waitFor(() => expect(state.submits).toBe(1))
  rejectSubmit(Object.assign(new Error('Validation failed.'), {
    status: 400,
    errors: [{ field: 'zones.key-1.rentalMonths', message: 'Máy chủ yêu cầu kiểm tra thời hạn thuê.' }],
  }))
  const error = await screen.findByText(/Máy chủ yêu cầu kiểm tra thời hạn thuê/)
  hit('Chỉnh sửa', within(error.closest('li')))
  expect((await zoneDialog()).getByLabelText('Tên khu vực').value).toBe('Zone 1')
})

it('rechecks submit status before offering a retry when the response is lost', async () => {
  const { open, state, persisted } = supplementFixture([fixtureZone(1, 'NONE')], 2)
  state.loseSubmitResponse = true
  open()
  await requestReportSubmission()
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  await screen.findByText(/Chưa xác định được kết quả gửi báo cáo/)
  hit('Kiểm tra trạng thái báo cáo')
  expect(state.submits).toBe(1)
  state.failRead = false
  fireEvent.click(await screen.findByRole('button', { name: 'Kiểm tra trạng thái báo cáo' }))
  await screen.findByText(/Máy chủ vẫn ghi nhận bản nháp/)
  expect(state.submits).toBe(1)
  expect(persisted().zones[0].cropFlex.packageCode).toBe('NONE')
})

it('accepts a lost response only after confirming the matching Pending revision', async () => {
  const { open, state, onSubmitted } = supplementFixture([fixtureZone(1, 'NONE')], 2)
  state.loseSubmitResponse = true
  state.commitSubmit = true
  open()
  await requestReportSubmission()
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  await waitFor(() => expect(onSubmitted).toHaveBeenCalledOnce())
  expect(screen.queryByRole('button', { name: 'Gửi quản trị viên phê duyệt' })).toBeNull()
  expect(screen.queryByText(/Chưa xác định được kết quả gửi báo cáo/)).toBeNull()
  expect(state.submits).toBe(1)
})

it('supplemental TC18 TC27 TC35 preserves price and package until the AE changes them', async () => {
  const { open, state, persisted } = supplementFixture([fixtureZone(1, 'STANDARD', 25000, 10, 6)])
  let release
  state.gate = new Promise(resolve => { release = resolve })
  state.price = 30000
  state.revision = 2
  open()
  const popup = await editSupplementZone(1)
  expect(popup.getByText('Đang tải chính sách CropFlex…')).toBeTruthy()
  expect(popup.getByRole('radio', { name: /^CropFlex Standard/ }).checked).toBe(true)
  expect(popup.getByRole('radio', { name: /^CropFlex Basic/ }).disabled).toBe(true)
  expect(popup.getByRole('radio', { name: /^CropFlex Basic/ }).closest('label').textContent).toBe('CropFlex Basic')
  fireEvent.change(popup.getByLabelText('Loại cây trồng'), { target: { value: 'Lúa' } })
  expect(popup.getByLabelText('Loại cây trồng').value).toBe('Lúa')
  expect(popup.getByLabelText('Số lượng DHT11').disabled).toBe(false)
  release()
  await waitFor(() => expect(popup.getByRole('radio', { name: /^CropFlex Basic/ }).disabled).toBe(false))
  for (const value of ['1.500.000', '150.000', '450.000', '1.650.000']) expect(popup.getAllByText(new RegExp(value)).length).toBeGreaterThan(0)
  hit('Dùng giá mới', popup)
  for (const value of ['1.800.000', '180.000', '540.000', '1.980.000']) expect(popup.getAllByText(new RegExp(value)).length).toBeGreaterThan(0)
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '0' } })
  expect(popup.getByRole('radio', { name: /^CropFlex Standard/ }).checked).toBe(true)
  expect(popup.getByText('Chưa đủ điều kiện tính phí.')).toBeTruthy()
  expect(popup.getByText(/Chưa có thiết bị thuê.*CropFlex Standard/)).toBeTruthy()
  hit('Lưu khu vực', popup)
  expect(popup.getByText(/Bạn vẫn có thể lưu bản nháp/)).toBeTruthy()
  hit('Lưu nháp', popup)
  await waitFor(() => expect(persisted().draftEditor.zone.cropFlex.packageCode).toBe('STANDARD'))
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '10' } })
  expect(popup.getAllByText(/540\.000/).length).toBeGreaterThan(0)
  hit('Lưu khu vực', popup)
  hit('Tiếp tục')
  expect(reportTotal('Tổng chi phí thuê dự kiến')).toBe('1.800.000 ₫')
  expect(reportTotal('Tổng phí đăng ký CropFlex')).toBe('180.000 ₫')
  expect(reportTotal('Tổng chi phí dự kiến')).toBe('1.980.000 ₫')
  hit('Xem chi tiết · Zone 1')
  const details = within(screen.getByRole('dialog', { name: /^Zone 1/ }))
  hit('Xem thiết bị', details)
  expect(details.getByText('540.000 ₫', { exact: true })).toBeTruthy()
  hit('Đóng hộp thoại', details)
  hit('Quay lại chỉnh sửa')
  const restored = await editSupplementZone(1)
  fireEvent.change(restored.getByLabelText('Số lượng DHT11'), { target: { value: '0' } })
  fireEvent.click(restored.getByRole('radio', { name: 'Không đăng ký CropFlex' }))
  fireEvent.change(restored.getByLabelText('Tên khu vực'), { target: { value: '' } })
  hit('Lưu khu vực', restored)
  expect(restored.getByText('Vui lòng nhập tên khu vực.')).toBeTruthy()
  fireEvent.change(restored.getByLabelText('Tên khu vực'), { target: { value: 'Zone 1' } })
  hit('Lưu khu vực', restored)
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().zones[0]).toMatchObject({
    deviceRecommendations: [], cropFlex: { packageCode: 'NONE' },
  }))
})

it('supplemental TC35 blocks submit for a restored paid Zone with no devices', async () => {
  const zone = { ...fixtureZone(1, 'STANDARD'), deviceRecommendations: [] }
  const { open, state } = supplementFixture([zone], 2)
  open()
  await requestReportSubmission()
  await screen.findByText(/Gói CropFlex Standard chưa đủ điều kiện tính phí/)
  expect(state.submits).toBe(0)
})

it('supplemental TC40 TC58 defaults the next drawn Zone to NONE', async () => {
  const { open, state, persisted } = supplementFixture([fixtureZone(1, 'STANDARD')])
  open()
  const popup = await editSupplementZone(1)
  // The action is offered for a newly created Zone with a boundary.
  hit('Hủy', popup)
  hit('Thêm khu vực')
  fireEvent.click(screen.getByRole('button', { name: /Vẽ khu vực trên bản đồ/ }))
  hit('Vẽ Zone kiểm thử')
  const creating = await zoneDialog()
  fireEvent.change(creating.getByLabelText('Số lượng DHT11'), { target: { value: '1' } })
  fireEvent.change(creating.getByLabelText('Thời hạn thuê dự kiến (tháng)'), { target: { value: '12' } })
  const standard = creating.getByRole('radio', { name: /^CropFlex Standard/ })
  await waitFor(() => expect(standard.disabled).toBe(false))
  fireEvent.click(standard)
  hit('Lưu và vẽ khu vực tiếp theo', creating)
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().draftEditor.drawingZone.cropFlex.packageCode).toBe('NONE'))
  expect(persisted().zones[1].cropFlex.packageCode).toBe('STANDARD')
  state.policy = supplementPolicy(2)
  fireEvent.focus(window)
  const compare = await compareDialog()
  expect(compare.getAllByRole('heading', { level: 3 })).toHaveLength(2)
  hit('Xác nhận chính sách mới', compare)
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().zones[1].cropFlex.policyVersionId).toBe(2))
  expect(persisted().draftEditor.drawingZone.cropFlex.packageCode).toBe('NONE')
})

it('supplemental TC64 submits only NONE after a policy change', async () => {
  const { open, state } = supplementFixture([fixtureZone(1, 'NONE')], 2)
  state.policy = supplementPolicy(2)
  open()
  await requestReportSubmission()
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  await waitFor(() => expect(state.submits).toBe(1))
  expect(screen.queryByRole('dialog', { name: 'Chính sách CropFlex đã thay đổi' })).toBeNull()
})

it('supplemental TC59 TC65 blocks stale submission and keeps price confirmation separate', async () => {
  const { open, state, persisted } = supplementFixture([fixtureZone(1, 'STANDARD', 25000, 10, 6)], 2)
  state.price = 30000
  state.revision = 2
  state.policy = supplementPolicy(2)
  open()
  hit('Xem lại sau', await compareDialog())
  expect(reportTotal('Tổng phí đăng ký CropFlex')).toBe('150.000 ₫')
  hit('Gửi quản trị viên phê duyệt')
  expect(state.submits).toBe(0)
  hit('Xác nhận chính sách mới', await compareDialog())
  expect(reportTotal('Tổng phí đăng ký CropFlex')).toBe('180.000 ₫')
  expect(reportTotal('Tổng chi phí dự kiến')).toBe('1.680.000 ₫')
  state.policy = supplementPolicy(3)
  fireEvent.focus(window)
  hit('Xem lại sau', await compareDialog())
  hit('Quay lại chỉnh sửa')
  const zone = await editSupplementZone(1)
  hit('Dùng giá mới', zone)
  hit('Lưu khu vực', zone)
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().zones[0].deviceRecommendations[0].monthlyRentVnd).toBe(30000))
  expect(persisted().zones[0].cropFlex.policyVersionId).toBe(2)
  hit('Tiếp tục')
  hit('Gửi quản trị viên phê duyệt')
  hit('Xác nhận chính sách mới', await compareDialog())
  expect(reportTotal('Tổng phí đăng ký CropFlex')).toBe('216.000 ₫')
  expect(reportTotal('Tổng chi phí dự kiến')).toBe('2.016.000 ₫')
  expect(state.submits).toBe(0)
})

it('supplemental TC38 TC39 TC45 TC46 TC47 keeps workspace and deletes by Zone key', async () => {
  const { open, state, persisted } = supplementFixture([
    fixtureZone(1, 'BASIC'), fixtureZone(2, 'STANDARD'), fixtureZone(3, 'NONE'),
  ])
  open()
  let popup = await editSupplementZone(1)
  const premium = await popup.findByRole('radio', { name: /^CropFlex Premium/ })
  await waitFor(() => expect(premium.disabled).toBe(false))
  fireEvent.click(premium)
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '2' } })
  hit('Đóng hộp thoại', popup)
  hit('Tiếp tục chỉnh sửa khu vực')
  popup = await zoneDialog()
  expect(popup.getByRole('radio', { name: /^CropFlex Premium/ }).checked).toBe(true)
  state.failSave = true
  hit('Lưu nháp', popup)
  await popup.findByText(/Không thể kết nối/)
  expect(popup.getByLabelText('Số lượng DHT11').value).toBe('2')
  expect(popup.getByLabelText('Thời hạn thuê dự kiến (tháng)').value).toBe('12')
  state.failSave = false
  hit('Lưu nháp', popup)
  await waitFor(() => expect(persisted().draftEditor.zone.cropFlex.packageCode).toBe('PREMIUM'))
  expect(persisted().boundary).toEqual(farmBoundary)
  hit('Hủy', popup)
  hit('Hủy chỉnh sửa', within(screen.getByRole('dialog', { name: 'Hủy chỉnh sửa khu vực?' })))
  popup = await editSupplementZone(1)
  expect(popup.getByRole('radio', { name: /^CropFlex Basic/ }).checked).toBe(true)
  expect(popup.getByLabelText('Số lượng DHT11').value).toBe('1')
  expect(popup.getAllByText(/300\.000/).length).toBeGreaterThan(0)
  hit('Hủy', popup)
  fireEvent.click(screen.getByRole('button', { name: /^Zone 2/ }))
  hit('Xóa khu vực')
  hit('Xác nhận xóa')
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().zones.map(zone => [zone.key, zone.cropFlex.packageCode]))
    .toEqual([['key-1', 'BASIC'], ['key-3', 'NONE']]))
  hit('Xóa Farm kiểm thử')
  hit('Xác nhận xóa')
  hit('Lưu nháp')
  await waitFor(() => expect(persisted()).toMatchObject({ boundary: null, zones: [], draftEditor: null }))
}, 15000)

it('supplemental TC53 TC55 TC57 TC58 TC59 TC62 TC63 TC65 confirms saved and working zones independently', async () => {
  const { open, state, persisted } = supplementFixture([
    fixtureZone(1, 'BASIC'), fixtureZone(2, 'STANDARD'), fixtureZone(3, 'NONE'),
  ])
  const view = open()
  const popup = await editSupplementZone(1)
  fireEvent.change(popup.getByLabelText('Số lượng DHT11'), { target: { value: '2' } })
  state.policy = supplementPolicy(2)
  fireEvent.focus(window)
  let compare = await compareDialog()
  expect(compare.getAllByRole('heading', { name: 'Zone 1', exact: true })).toHaveLength(1)
  expect(compare.getByRole('heading', { name: 'Zone 2', exact: true })).toBeTruthy()
  expect(compare.queryByRole('heading', { name: 'Zone 3', exact: true })).toBeNull()
  expect(compare.getByText(/Đang chỉnh sửa/)).toBeTruthy()
  expect(compare.getAllByText(/\+180\.000/).length).toBeGreaterThan(0)
  expect(compare.getByText(/CROPFLEX-2.*360\.000.*720\.000/)).toBeTruthy()
  expect(compare.getByText(/CROPFLEX-2.*720\.000.*2\.160\.000/)).toBeTruthy()
  hit('Xem lại sau', compare)
  fireEvent.change((await zoneDialog()).getByLabelText('Thời hạn thuê dự kiến (tháng)'), { target: { value: '5' } })
  hit('Lưu nháp', await zoneDialog())
  await waitFor(() => expect(persisted().draftEditor.zone.cropFlex.policyVersionId).toBe(1))
  expect(persisted().zones[0].deviceRecommendations[0].quantity).toBe(1)
  view.unmount()
  open()
  compare = await compareDialog()
  expect(compare.getByText(/CROPFLEX-1.*300\.000.*600\.000/)).toBeTruthy()
  hit('Xác nhận chính sách mới', compare)
  const resumed = await zoneDialog()
  expect(resumed.getByLabelText('Số lượng DHT11').value).toBe('2')
  expect(resumed.getByLabelText('Thời hạn thuê dự kiến (tháng)').value).toBe('5')
  hit('Hủy', resumed)
  hit('Hủy chỉnh sửa', within(screen.getByRole('dialog', { name: 'Hủy chỉnh sửa khu vực?' })))
  hit('Lưu nháp')
  await waitFor(() => expect(persisted().zones.map(zone => zone.cropFlex.policyVersionId ?? 'NONE')).toEqual([2, 2, 'NONE']))
  expect(persisted().zones[0].deviceRecommendations[0]).toMatchObject({ quantity: 1, monthlyRentVnd: 500000, priceRevision: 1 })
  expect(persisted().zones.map(zone => zone.rentalMonths)).toEqual([12, 12, 12])
  expect(state.submits).toBe(0)
  hit('Tiếp tục')
  state.conflictOnSubmit = true
  hit('Gửi quản trị viên phê duyệt')
  fireEvent.click(await screen.findByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  compare = await compareDialog()
  expect(compare.getByText(/CROPFLEX-3.*360\.000.*720\.000/)).toBeTruthy()
  expect(compare.getByText(/CROPFLEX-3.*720\.000.*2\.160\.000/)).toBeTruthy()
  expect(compare.getAllByText(/^Chênh lệch phí 0/)).toHaveLength(2)
  expect(state.submits).toBe(1)
})

afterEach(() => { cleanup(); vi.restoreAllMocks(); vi.unstubAllGlobals() })
beforeEach(() => {
  Element.prototype.scrollIntoView = vi.fn()
  vi.stubGlobal('ResizeObserver', class { observe() {} unobserve() {} disconnect() {} })
  HTMLDialogElement.prototype.showModal = function () { this.setAttribute('open', '') }
  HTMLDialogElement.prototype.close = function () { this.removeAttribute('open') }
})

it('submits a report with no CropFlex enrollment during a policy API outage', async () => {
  const row = { id: 97, farmLocation: 'Đồng Nai', serviceNeed: 'Độ ẩm đất' }
  let draft = { id: 27, revision: 1, version: 2, status: 'Draft', content: {
    farmName: 'Vườn kiểm thử', address: 'Đồng Nai', areaUnit: 'ha', boundary: farmBoundary, draftStep: 2,
    rentalPlanVersion: 1, verification: 'CUSTOMER', monitoringNeeds: 'Độ ẩm đất', notes: 'Theo dõi mùa khô',
    declaredArea: 3, crop: 'Lúa', description: 'Đất bằng', requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
    zones: [fixtureZone(1, 'NONE')],
  } }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/draft')) return (draft = { ...draft, version: draft.version + 1, content: options.body.content })
    if (path.endsWith('/rental-catalog')) return farmCatalog
    if (path.endsWith('/crop-flex-policy')) throw Object.assign(new Error('Unavailable'), { status: 503 })
    if (path.endsWith('/online-report')) return [draft]
    if (path.endsWith('/submit')) return { ...draft, status: 'Pending', version: draft.version + 1 }
    return []
  })
  render(<MemoryRouter><OnlineConsultationReport editable row={row} /></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' }))
  await waitFor(() => expect(request.mock.calls.some(([path]) => path.endsWith('/crop-flex-policy'))).toBe(true))
  await requestReportSubmission()
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  await waitFor(() => expect(request.mock.calls.some(([path]) => path.endsWith('/submit'))).toBe(true))
  expect(request.mock.calls.filter(([path]) => path.endsWith('/crop-flex-policy'))).toHaveLength(1)
})

it('keeps edits on save failure, then collapses and restores the saved step and content', async () => {
  const row = { id: 95, farmLocation: 'Đồng Nai', serviceNeed: 'Độ ẩm đất' }
  let saved
  let fail = true
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/draft')) {
      if (fail) throw Object.assign(new Error('Không thể kết nối'), { status: 503 })
      saved = { id: 25, revision: 1, version: 1, status: 'Draft', content: { ...options.body.content,
        surveyChannel: 'ON_SITE', draftSavedAt: '2026-11-28T12:00:00Z', rentalPlanVersion: 1 } }
      return saved
    }
    return path.endsWith('/online-report') && saved ? [saved] : []
  })
  const report = key => <MemoryRouter><OnlineConsultationReport key={key} editable row={row} surveyChannel="ON_SITE" /></MemoryRouter>
  const { rerender } = render(report('first'))
  fireEvent.click(await screen.findByRole('button', { name: 'Tạo báo cáo' }))
  fireEvent.change(screen.getByLabelText('Tên trang trại'), { target: { value: 'Vườn kiểm thử' } })
  const installationInput = screen.getByLabelText('Thời gian lắp đặt mong muốn')
  fireEvent.change(installationInput, { target: { value: '01/12/2099 09:30' } })
  fireEvent.keyDown(installationInput, { key: 'Enter', code: 'Enter' })
  fireEvent.blur(installationInput)
  fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục' }))
  fireEvent.click(screen.getByRole('button', { name: 'Thu gọn' }))
  const popup = () => within(screen.getByRole('dialog', { name: 'Thu gọn báo cáo' }))
  fireEvent.click(popup().getByRole('button', { name: 'Quay lại' }))
  expect(screen.getByRole('button', { name: 'Thu gọn' })).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp', exact: true }))
  expect(await screen.findByRole('alert')).toBeTruthy()
  expect(saved).toBeUndefined()
  fail = false
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp', exact: true }))
  const resume = await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' })
  expect(saved.content).toMatchObject({ farmName: 'Vườn kiểm thử', monitoringNeeds: row.serviceNeed, draftStep: 1 })
  expect(screen.getByText(/Lưu gần nhất/)).toBeTruthy()
  fireEvent.click(resume)
  fireEvent.click(await screen.findByRole('button', { name: 'Thu gọn' }))
  expect(screen.queryByRole('dialog')).toBeNull()
  rerender(report('after-login'))
  fireEvent.click(await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' }))
  expect((await screen.findByRole('button', { name: '2. Bản đồ và khu vực canh tác' })).getAttribute('aria-current')).toBe('step')
  fireEvent.click(screen.getByRole('button', { name: 'Quay lại chỉnh sửa' }))
  expect(screen.getByLabelText('Tên trang trại').value).toBe('Vườn kiểm thử')
  expect(screen.getByLabelText('Thời gian lắp đặt mong muốn').value).toBe('01/12/2099 09:30')
  expect(saved.content.requestedInstallationAt).toBe('2099-12-01T02:30:00.000Z')
  expect(request.mock.calls.filter(([path]) => path.endsWith('/draft'))).toHaveLength(2)
})

it('keeps arrival evidence in work progress and persists only survey evidence in the report', async () => {
  const arrival = { contentType: 'image/png', dataBase64: btoa('arrival') }
  const surveyPhoto = { contentType: 'image/jpeg', dataBase64: btoa('survey') }
  const row = { id: 94, farmLocation: 'Cần Thơ', farmArea: 2, cropType: 'Xoài', serviceNeed: 'Theo dõi độ ẩm đất' }
  let visit = { revision: 1, current: { channel: 'ON_SITE', workStatus: 'TRAVELING',
    scheduledAt: '2026-11-28T04:00:00Z', proposedAt: '2026-11-28T05:00:00Z', departedAt: '2026-11-28T04:00:00Z' } }
  let saved
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/rental-catalog')) return farmCatalog
    if (path.endsWith('/arrive')) return { revision: 2, current: { ...visit.current,
      workStatus: 'ARRIVED', arrivedAt: '2026-11-28T05:00:00Z', arrivalImages: options.body.images } }
    if (path.endsWith('/start-survey')) return { revision: 3, current: { ...visit.current, workStatus: 'SURVEYING' } }
    if (path.endsWith('/draft')) {
      saved = { id: 24, revision: 1, version: 1, status: 'Draft', content: { ...options.body.content, surveyChannel: 'ON_SITE', rentalPlanVersion: 1 } }
      return saved
    }
    if (path.endsWith('/submit')) {
      saved = { ...saved, version: 2, status: 'Pending' }
      return saved
    }
    return path.endsWith('/online-report') && saved ? [saved] : []
  })
  const refreshVisit = fresh => { visit = fresh; rerender(dossier('new')) }
  const dossier = (key, admin = false) => <MemoryRouter>
    <SiteVisitWorkProgressPanel consultationId={row.id} visit={visit} editable={!admin} admin={admin} onSaved={refreshVisit} />
    {visit.current.workStatus === 'SURVEYING' &&
      <OnlineConsultationReport key={key} editable={!admin} admin={admin} row={row} surveyChannel="ON_SITE"
        arrivalImages={visit.current.arrivalImages} />}
  </MemoryRouter>
  const { rerender } = render(dossier('new'))
  const arrivalPhoto = () => within(screen.getByRole('region', { name: /Tiến độ công tác tại vườn/ })).getByRole('img')
  fireEvent.change(screen.getByLabelText('Chọn ảnh minh chứng'), {
    target: { files: [new File(['arrival'], 'farm.png', { type: 'image/png' })] },
  })
  await screen.findByAltText('farm.png')
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận đến trang trại' }))
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Xác nhận' }))
  await screen.findByRole('heading', { name: 'Ảnh xác nhận đến trang trại' })
  expect(arrivalPhoto().getAttribute('src')).toBe('data:image/png;base64,' + arrival.dataBase64)
  fireEvent.click(screen.getByRole('button', { name: 'Bắt đầu khảo sát →' }))
  fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Bắt đầu khảo sát' }))
  fireEvent.click(await screen.findByRole('button', { name: 'Tạo báo cáo' }))
  expect(screen.getByText('0/5 ảnh')).toBeTruthy()
  expect(screen.getByRole('textbox', { name: 'Nhu cầu giám sát' }).value).toBe(row.serviceNeed)
  expect(screen.getByRole('textbox', { name: 'Địa chỉ trang trại' }).value).toBe(row.farmLocation)
  fireEvent.change(screen.getByLabelText('Chọn ảnh minh chứng khảo sát'), {
    target: { files: [new File(['arrival'], 'renamed.png', { type: 'image/png' })] },
  })
  expect(await screen.findByText(/Ảnh này đã được dùng để xác nhận đến trang trại/)).toBeTruthy()
  expect(screen.getByText('0/5 ảnh')).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Tên trang trại'), { target: { value: 'Vườn Xoài' } })
  fireEvent.drop(screen.getByText('Kéo thả ảnh hoặc nhấn để chọn ảnh'), {
    dataTransfer: { files: [new File(['survey'], 'soil.jpg', { type: 'image/jpeg' })] },
  })
  expect(await screen.findByText('1/5 ảnh')).toBeTruthy()
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp' }))
  await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' })
  expect(saved.content.images).toEqual([surveyPhoto])
  expect(saved.content.monitoringNeeds).toBe(row.serviceNeed)

  // Restore a draft created before arrival evidence was separated.
  saved = { ...saved, content: { ...saved.content, boundary: farmBoundary, images: [arrival, surveyPhoto], notes: 'Đất ẩm',
    description: 'Vườn xoài', requestedInstallationAt: new Date(Date.now() + 86400000).toISOString(),
    zones: [{ ...fixtureZone(1, 'NONE'), key: 'orchard', name: 'Vườn xoài', declaredAreaHa: 2, monitoring: ['SOIL_MOISTURE'] }] } }
  rerender(dossier('restored'))
  fireEvent.click(await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' }))
  expect(await screen.findByText('1/5 ảnh')).toBeTruthy()
  expect(within(screen.getByRole('region', { name: 'Báo cáo khảo sát và đề xuất kỹ thuật' })).getByAltText('Ảnh minh chứng khảo sát 1').getAttribute('src')).toBe('data:image/jpeg;base64,' + surveyPhoto.dataBase64)
  fireEvent.click(screen.getByRole('button', { name: 'Xóa ảnh minh chứng khảo sát 1' }))
  expect(screen.getByText('0/5 ảnh')).toBeTruthy()
  expect(arrivalPhoto()).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Chọn ảnh minh chứng khảo sát'), {
    target: { files: [new File(['survey'], 'soil.jpg', { type: 'image/jpeg' })] },
  })
  await screen.findByText('1/5 ảnh')
  fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục' }))
  fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục' }))
  fireEvent.click(screen.getByRole('button', { name: 'Gửi quản trị viên phê duyệt' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận gửi báo cáo' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith(expect.stringMatching(/\/submit$/), expect.objectContaining({ method: 'POST' })))
  expect(saved.content.images).toEqual([surveyPhoto])
  expect(visit.current.arrivalImages).toEqual([arrival])

  saved = { ...saved, content: { ...saved.content, images: [arrival, surveyPhoto] } }
  rerender(dossier('admin', true))
  await waitFor(() => expect(document.querySelector('.online-report-summary img')).toBeTruthy())
  expect(screen.getByRole('heading', { name: 'Ảnh minh chứng khảo sát' })).toBeTruthy()
  expect(screen.getByRole('heading', { name: 'Ảnh xác nhận đến trang trại' })).toBeTruthy()
  expect(within(document.querySelector('.online-report-summary')).getAllByRole('img').map(image => image.getAttribute('src')))
    .toEqual(['data:image/jpeg;base64,' + surveyPhoto.dataBase64])
  expect(arrivalPhoto()).toBeTruthy()
})

it('restores an unfinished field boundary and opens the zone editor after collecting a zone', async () => {
  const row = { id: 96, farmLocation: 'Đồng Nai' }
  let saved
  vi.spyOn(api, 'request').mockImplementation(async (path, options) => {
    if (path.endsWith('/draft')) {
      saved = { id: 26, revision: 1, version: 1, status: 'Draft', content: {
        ...options.body.content, surveyChannel: 'ON_SITE', rentalPlanVersion: 1,
      } }
      return saved
    }
    return path.endsWith('/online-report') && saved ? [saved] : []
  })
  render(<MemoryRouter><OnlineConsultationReport editable row={row} surveyChannel="ON_SITE" /></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Tạo báo cáo' }))
  fireEvent.change(screen.getByLabelText('Tên trang trại'), { target: { value: 'Vườn thực địa' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục', exact: true }))
  function startCollection(name) {
    fireEvent.click(screen.getByRole('button', { name }))
    const choice = within(screen.getByRole('dialog', { name }))
    fireEvent.click(choice.getByRole('radio', { name: 'Nhập tọa độ thủ công' }))
    fireEvent.click(choice.getByRole('button', { name: 'Bắt đầu thu thập' }))
  }
  startCollection('Thu thập ranh giới trang trại')
  function point(longitude, latitude) {
    fireEvent.change(screen.getByLabelText('Kinh độ'), { target: { value: String(longitude) } })
    fireEvent.change(screen.getByLabelText('Vĩ độ'), { target: { value: String(latitude) } })
    fireEvent.change(screen.getByLabelText('Nguồn đo hoặc giải trình'), { target: { value: 'Máy GNSS' } })
    fireEvent.click(screen.getByLabelText('Xác nhận nguồn tọa độ nhập thủ công'))
    fireEvent.click(screen.getByRole('button', { name: 'Thêm tọa độ' }))
  }
  point(106.8, 10.7)
  point(106.81, 10.7)
  fireEvent.click(screen.getByRole('button', { name: 'Lưu nháp', exact: true }))
  const resume = await screen.findByRole('button', { name: 'Tiếp tục lập báo cáo' })
  expect(saved.content.draftEditor.fieldBoundary.points).toHaveLength(2)
  fireEvent.click(resume)
  expect(await screen.findByText('Trang trại · 2 điểm')).toBeTruthy()
  point(106.8, 10.71)
  fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất ranh giới' }))
  startCollection('Thu thập ranh giới khu vực')
  point(106.801, 10.701)
  point(106.802, 10.701)
  point(106.801, 10.702)
  fireEvent.click(screen.getByRole('button', { name: 'Hoàn tất ranh giới' }))
  expect(screen.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' })).toBeTruthy()
}, 15000)

it('shows device measurement capabilities and keeps stock limits when selecting products directly', async () => {
  const products = [
    { id: 9, title: 'DHT11', sku: 'AIR', measurementsJson: '["air_temperature","air_humidity"]', estimatedMonthlyRentVnd: 12000, availableQuantity: 2 },
    { id: 10, title: 'Cảm biến đất', sku: 'SOIL', measurementsJson: '["soil_moisture"]', estimatedMonthlyRentVnd: 15000, availableQuantity: 0 },
  ]
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/rental-catalog') ? products : [])
  render(<MemoryRouter><OnlineConsultationReport editable row={{ id: 4, farmLocation: 'Cần Thơ', cropType: 'Điều' }} /></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button', { name: 'Tạo báo cáo' }))
  fireEvent.change(screen.getByLabelText('Tên trang trại'), { target: { value: 'Trang trại A' } })
  fireEvent.click(screen.getByRole('button', { name: 'Tiếp tục' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác định polygon kiểm thử' }))
  fireEvent.click(screen.getByRole('button', { name: 'Thêm khu vực', exact: true }))
  fireEvent.click(screen.getByRole('button', { name: /tạo khu vực thủ công/i }))
  const dialog = within(screen.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' }))
  expect(dialog.queryByRole('checkbox', { name: 'Nhiệt độ không khí' })).toBeNull()
  expect(dialog.getByText('Nhiệt độ không khí · Độ ẩm không khí')).toBeTruthy()
  expect(dialog.getByRole('button', { name: 'Tăng Cảm biến đất' }).disabled).toBe(true)
  fireEvent.click(dialog.getByRole('button', { name: 'Tăng DHT11' }))
  fireEvent.click(dialog.getByRole('button', { name: 'Tăng DHT11' }))
  expect(dialog.getByLabelText('Số lượng DHT11').value).toBe('2')
  expect(dialog.getByRole('button', { name: 'Tăng DHT11' }).disabled).toBe(true)
  fireEvent.click(dialog.getByRole('button', { name: 'Giảm DHT11' }))
  expect(dialog.getByLabelText('Số lượng DHT11').value).toBe('1')
  const months = dialog.getByLabelText('Thời hạn thuê dự kiến (tháng)')
  expect(months.value).toBe('')
  expect([months.min, months.max, months.step]).toEqual(['1', '12', '1'])
  for (const invalid of ['0', '-1', '1.5', '13']) {
    fireEvent.change(months, { target: { value: invalid } })
    expect(months.value).toBe(invalid)
    expect(dialog.getByText('Chọn thời hạn thuê là số nguyên từ 1 đến 12 tháng.')).toBeTruthy()
  }
  for (const [duration, total] of [[1, '12.000'], [2, '24.000'], [5, '60.000'], [7, '84.000'], [11, '132.000'], [12, '144.000']]) {
    fireEvent.change(months, { target: { value: String(duration) } })
    expect(dialog.getByText(summary => summary.includes('Tổng dự kiến: ' + total))).toBeTruthy()
  }
  fireEvent.change(dialog.getByLabelText('Tên khu vực'), { target: { value: 'Khu A' } })
  fireEvent.change(dialog.getByLabelText('Diện tích dự kiến (ha)'), { target: { value: '1' } })
  fireEvent.click(dialog.getByRole('button', { name: 'Lưu khu vực' }))
  fireEvent.click(screen.getByRole('button', { name: 'Thêm khu vực', exact: true }))
  fireEvent.click(screen.getByRole('button', { name: /tạo khu vực thủ công/i }))
  const next = within(screen.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' }))
  expect(next.getByLabelText('Số lượng DHT11').max).toBe('1')
  fireEvent.click(next.getByRole('button', { name: 'Hủy' }))
  fireEvent.click(screen.getByRole('button', { name: /^Khu A/ }))
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa thông tin' }))
  const edit = within(screen.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' }))
  expect(edit.getByLabelText('Số lượng DHT11').max).toBe('2')
  fireEvent.click(edit.getByRole('button', { name: 'Tăng DHT11' }))
  fireEvent.click(edit.getByRole('button', { name: 'Hủy' }))
  fireEvent.click(screen.getByRole('button', { name: 'Hủy chỉnh sửa' }))
  fireEvent.click(screen.getByRole('button', { name: 'Chỉnh sửa thông tin' }))
  const reopened = within(screen.getByRole('dialog', { name: 'Chỉnh sửa thông tin khu vực' }))
  expect(reopened.getByLabelText('Số lượng DHT11').value).toBe('1')
  fireEvent.click(reopened.getByRole('button', { name: 'Hủy' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xóa khu vực' }))
  fireEvent.click(screen.getByRole('button', { name: 'Xác nhận xóa' }))
  fireEvent.click(screen.getByRole('button', { name: 'Thêm khu vực', exact: true }))
  fireEvent.click(screen.getByRole('button', { name: /tạo khu vực thủ công/i }))
  expect(within(screen.getByRole('dialog', { name: 'Thiết lập khu vực canh tác' }))
    .getByLabelText('Số lượng DHT11').max).toBe('2')
}, 15000)
