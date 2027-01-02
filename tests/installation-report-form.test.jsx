import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import InstallationReportForm from '../src/features/installations/components/InstallationReportForm'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
it('reports only allocated devices with explicit checks and current revision', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (_, options = {}) => options.method === 'POST' ? { id: 7 } : [
    { id: 1, proposalLineId: 8, sensorNodeId: 2, uavId: null, gatewayId: null, code: 'SN-42', name: 'North sensor' },
  ])
  const saved = vi.fn()
  render(<InstallationReportForm job={{ id: 3, revision: 5 }} onSaved={saved} />)
  fireEvent.click(await screen.findByRole('button', { name: 'Lập báo cáo lắp đặt' }))
  fireEvent.change(screen.getByLabelText('Vị trí lắp đặt của SN-42'), { target: { value: 'Canal edge' } })
  for (const label of ['Phụ kiện cho SN-42', 'Kết nối cho SN-42', 'Vận hành cho SN-42']) fireEvent.change(screen.getByLabelText(label), { target: { value: 'true' } })
  fireEvent.change(screen.getByLabelText('Minh chứng kiểm tra của SN-42'), { target: { value: 'Live reading received' } })
  fireEvent.change(screen.getByLabelText('Ghi chú lắp đặt và bàn giao'), { target: { value: 'Operation demonstrated' } })
  fireEvent.change(screen.getAllByLabelText('Thêm ảnh minh chứng')[0], { target: { files: [new File(['installation'], 'result.jpg', { type: 'image/jpeg' })] } })
  expect(screen.getByRole('button', { name: 'Gửi báo cáo lắp đặt' }).closest('fieldset').disabled).toBe(true)
  await screen.findByAltText('Ảnh minh chứng 1')
  for (const label of ['Hợp đồng đã ký', 'Biên bản bàn giao lắp đặt đã ký']) {
    const group = within(screen.getByRole('group', { name: label }))
    fireEvent.change(group.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
    await group.findByAltText('Ảnh minh chứng 1')
  }
  fireEvent.click(screen.getByRole('button', { name: 'Gửi báo cáo lắp đặt' }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 7 }))
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/reports', expect.objectContaining({ method: 'POST', toastMessage: 'Đã gửi báo cáo lắp đặt.', body: {
    completedAt: undefined, paperwork: { contract: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }], handover: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }], bills: [], paperContractNumber: '' },
    expectedRevision: 5, notes: 'Operation demonstrated', issues: null, images: [{ contentType: 'image/jpeg', dataBase64: btoa('installation') }], devices: [{ proposalLineId: 8, sensorNodeId: 2, uavId: null, gatewayId: null,
      installationLocation: 'Canal edge', accessoriesChecked: true, connectivityPassed: true, operationPassed: true, testResults: 'Live reading received' }],
  } }))
})

import SupplementSchedule from '../src/features/installations/components/SupplementSchedule'

it('shows the approved report waiting for stock without requiring another administrator approval', () => {
  render(<SupplementSchedule job={{ id: 3 }} view={{
    canWork: true, revision: 5,
    supplementSchedule: { status: 'waitingStock', reason: 'Kho không đủ cảm biến', proposedReturnVisitAt: '2027-01-10T02:00:00Z' },
  }} onSaved={vi.fn()} />)
  expect(screen.getByText('Chờ bổ sung thiết bị')).toBeTruthy()
  expect(screen.getByText('Kho không đủ cảm biến')).toBeTruthy()
  expect(screen.queryByRole('button', { name: /duyệt|xác nhận lịch/i })).toBeNull()
})

it('uses the existing reschedule API only after checking the new appointment and confirming customer agreement', async () => {
  const request = vi.spyOn(api, 'request').mockResolvedValue({
    workStartAt: '2027-01-11T01:00:00Z', expectedReturnAt: '2027-01-11T10:00:00Z',
  })
  const saved = vi.fn()
  render(<MemoryRouter><SupplementSchedule job={{ id: 3, supplementScheduleEventId: 7 }} view={{
    canWork: true, revision: 5,
    supplementSchedule: { status: 'needsScheduling', reason: 'Lịch đã quá hạn', proposedReturnVisitAt: '2027-01-10T02:00:00Z' },
  }} onSaved={saved} /></MemoryRouter>)
  expect(screen.getByRole('link', { name: 'Xem lịch công tác' }).getAttribute('href')).toBe('/app/technician-calendar')
  fireEvent.change(screen.getByLabelText('Giờ hẹn mới'), { target: { value: '2027-01-11T09:00' } })
  fireEvent.click(screen.getByRole('button', { name: 'Kiểm tra lịch' }))
  const confirm = await screen.findByRole('button', { name: 'Xác nhận lịch mới' })
  expect(confirm.disabled).toBe(true)
  fireEvent.click(screen.getByLabelText('Khách hàng đã đồng ý giờ hẹn mới'))
  fireEvent.click(confirm)
  await vi.waitFor(() => expect(saved).toHaveBeenCalledOnce())
  expect(request).toHaveBeenLastCalledWith('/api/mf01/schedules/installation/3/confirm',
    expect.objectContaining({ body: { expectedRevision: 5, expectedEventId: 7, outcome: 'AGREED', appointmentAt: '2027-01-11T02:00:00.000Z' } }))
})
