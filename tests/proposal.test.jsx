import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import ProposalPanel from '../src/features/consultations/components/ProposalPanel'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })

it('creates a proposal against the selected survey and its zone', async () => {
  let saved
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (path === '/api/public-devices') return [
      { id: 12, kind: 'DEVICE', title: 'Soil probe', estimatedMonthlyRentVnd: 0 },
      { id: 13, kind: 'DEVICE', title: 'Unpriced device', estimatedMonthlyRentVnd: null },
      { id: 14, kind: 'COMPONENT', title: 'Spare board', replacementPriceVnd: 50 },
    ]
    if (options.method === 'POST') {
      saved = { id: 7, revision: 1, status: 'DRAFT', ...options.body }
      return saved
    }
    if (path.endsWith('/proposals/7')) return saved
    if (path.endsWith('/surveys/3')) return { id: 3, revision: 1, zones: [{ id: 5, name: 'North' }] }
    if (path.endsWith('/surveys')) return { items: [{ id: 3, revision: 1, farmName: 'Rice farm' }], pagination: { totalItems: 1 } }
    return { items: saved ? [saved] : [], pagination: { totalItems: saved ? 1 : 0 } }
  })
  render(<ProposalPanel consultationId={42} editable />)
  fireEvent.click(await screen.findByRole('button', { name: 'Lập phương án' }))
  await screen.findByRole('option', { name: 'Phiên bản 1: Rice farm' })
  fireEvent.change(screen.getByLabelText('Phiên bản khảo sát'), { target: { value: '3' } })
  await screen.findByRole('option', { name: 'North' })
  fireEvent.change(screen.getByLabelText('Khu vực khảo sát'), { target: { value: '5' } })
  fireEvent.change(screen.getByLabelText('Loại thiết bị'), { target: { value: 'Soil moisture sensor' } })
  await screen.findByRole('option', { name: /Soil probe/ })
  expect(screen.queryByRole('option', { name: /Unpriced device|Spare board/ })).toBeNull()
  fireEvent.change(screen.getByLabelText('Thiết bị cho thuê đã công khai'), { target: { value: '12' } })
  fireEvent.change(screen.getByLabelText('Số lượng'), { target: { value: '3' } })
  fireEvent.change(screen.getByLabelText('Vị trí lắp đặt'), { target: { value: 'Canal edge' } })
  fireEvent.change(screen.getByLabelText('Thời hạn thuê (tháng)'), { target: { value: '6' } })
  fireEvent.change(screen.getByLabelText('Thời gian lắp đặt mong muốn'), { target: { value: '2030-01-15T09:00' } })
  fireEvent.submit(screen.getByRole('form', { name: 'Phương án thiết bị' }))
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals', expect.objectContaining({ method: 'POST', body: expect.objectContaining({
    expectedRevision: 0, surveyId: 3, rentalMonths: 6, requestedInstallationAt: '2030-01-15T02:00:00.000Z', lines: [{ surveyZoneId: 5, publicContentId: 12, deviceType: 'Soil moisture sensor', quantity: 3, installationLocation: 'Canal edge' }],
  }) })))
  expect(await screen.findByText('Đã lưu phương án số 1.')).toBeTruthy()
})

it.each([true, false])('submits the confirmed installation dossier (linked customer: %s)', async linked => {
  let row = { id: 7, revision: 1, surveyId: 3, rentalMonths: 6, status: 'DRAFT', lines: [] }
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') {
      if (path === '/api/installation-dossiers/7/submit') {
        row = { ...row, status: 'WAITING_ADMIN', depositBills: options.body.bills }
        return { proposalId: 7, status: row.status }
      }
      row = { ...row, status: path.endsWith('/confirm-plan') ? 'PLAN_CONFIRMED' : 'DEPOSIT_CONFIRMED' }
      return row
    }
    return path.endsWith('/7') ? row : { items: [row], pagination: { totalItems: 1 } }
  })
  render(<ProposalPanel consultationId={42} editable linked={linked} customerName="Garden owner" customerEmail="owner@example.com" />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản phương án 1' }))
  for (const [button, evidence] of [['Ghi nhận khách hàng xác nhận phương án', 'Customer accepted by phone'], ['Ghi nhận xác nhận tiền cọc bên ngoài hệ thống', 'Bank receipt REF-42']]) {
    const action = await screen.findByRole('button', { name: button })
    fireEvent.change(screen.getByLabelText('Minh chứng hoặc mã tham chiếu xác nhận'), { target: { value: evidence } })
    fireEvent.click(action)
  }
  const submit = await screen.findByRole('button', { name: 'Gửi yêu cầu lắp đặt' })
  expect(submit.disabled).toBe(true)
  fireEvent.change(screen.getByLabelText('Ghi chú hồ sơ'), { target: { value: 'Receipt attached' } })
  fireEvent.change(screen.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['receipt'], 'receipt.png', { type: 'image/png' })] } })
  await screen.findByAltText('Ảnh minh chứng 1')
  fireEvent.click(submit)
  await waitFor(() => expect(request).toHaveBeenCalledWith('/api/installation-dossiers/7/submit', {
    method: 'POST', toastMessage: 'Đã gửi yêu cầu lắp đặt.', body: { expectedRevision: 1, note: 'Receipt attached', ...(!linked && { customer: { fullName: 'Garden owner', email: 'owner@example.com' } }), bills: [expect.objectContaining({ contentType: 'image/png' })] },
  }))
  expect(await screen.findByText('Đã gửi hồ sơ #7 để quản trị viên duyệt.')).toBeTruthy()
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7/confirm-plan', { method: 'POST', body: { note: 'Customer accepted by phone' } })
  expect(request).toHaveBeenCalledWith('/api/consultations/42/proposals/7/confirm-deposit', { method: 'POST', body: { note: 'Bank receipt REF-42' } })
})

it('keeps owner proposal details read-only', async () => {
  const row = { id: 7, revision: 1, status: 'DEPOSIT_CONFIRMED', lines: [] }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/7') ? row : { items: [row], pagination: { totalItems: 1 } })
  render(<ProposalPanel consultationId={42} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản phương án 1' }))
  await screen.findByRole('region', { name: 'Chi tiết phương án' })
  expect(screen.queryByRole('button', { name: 'Lập phương án' })).toBeNull()
  expect(screen.queryByRole('button', { name: 'Gửi yêu cầu lắp đặt' })).toBeNull()
  expect(screen.queryByLabelText('Minh chứng hoặc mã tham chiếu xác nhận')).toBeNull()
})

it('keeps older revisions read-only even if their saved status could show a confirmation', async () => {
  const older = { id: 7, revision: 1, status: 'DRAFT', lines: [] }
  const newest = { id: 8, revision: 2, status: 'DRAFT', lines: [] }
  vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/7') ? older :
    { items: [newest, older], pagination: { totalItems: 2 } })
  render(<ProposalPanel consultationId={42} editable />)
  fireEvent.click(await screen.findByRole('button', { name: 'Xem phiên bản phương án 1' }))
  await screen.findByRole('region', { name: 'Chi tiết phương án' })
  expect(screen.queryByLabelText('Minh chứng hoặc mã tham chiếu xác nhận')).toBeNull()
})

it.each([false, true])('shows approved zone totals without legacy actions (editable: %s)', async editable => {
  const row = { id: 7, revision: 1, status: 'WAITING_DEPOSIT', surveyId: 3, sourceReportId: 9, sourceReportRevision: 2,
    rentalTotalVnd: 108000, cropFlexFeeVnd: 10000, totalVnd: 118000, zones: [
      { sourceZoneKey: 'north', name: 'Zone Bắc', rentalMonths: 3, monthlyRentalVnd: 12000, rentalTotalVnd: 36000,
        cropFlexFeeVnd: 0, totalVnd: 36000, devices: [] },
      { sourceZoneKey: 'south', name: 'Zone Nam', rentalMonths: 6, monthlyRentalVnd: 12000, rentalTotalVnd: 72000,
        cropFlexFeeVnd: 10000, totalVnd: 82000, cropFlex: { packageCode: 'BASIC', supportLimitVnd: 30000 }, devices: [] },
    ] }
  const request = vi.spyOn(api, 'request').mockImplementation(async path => path.endsWith('/7') ? row : { items: [row] })
  render(<ProposalPanel consultationId={42} editable={editable} canConfirmDeposit focusLatest />)
  expect(await screen.findByText('Tổng chi phí thuê')).toBeTruthy()
  expect(screen.getByText(/118[.\s]000/)).toBeTruthy()
  expect(screen.getByText(/Zone Bắc/)).toBeTruthy()
  expect(screen.getByText(/Zone Nam/)).toBeTruthy()
  expect(screen.getByText('Chờ xử lý đặt cọc', { selector: 'section > span' })).toBeTruthy()
  expect(screen.queryByRole('button', { name: /Lập phương án|Chuẩn bị phiên bản mới|khách hàng xác nhận|tiền đặt cọc|Gửi yêu cầu lắp đặt/i })).toBeNull()
  expect(request.mock.calls.some(([, options]) => options?.method === 'POST')).toBe(false)
})
