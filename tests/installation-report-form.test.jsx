import { afterEach, expect, it, vi } from 'vitest'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import InstallationReportForm from '../src/components/app/InstallationReportForm'
import { api } from '../src/services/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
it('reports only allocated devices with explicit checks and current revision', async () => {
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => options.method === 'POST' ? { id: 7 } : path.endsWith('/reschedule-requests') ? [] : [
    { id: 1, proposalLineId: 8, sensorNodeId: 2, uavId: null, gatewayId: null, code: 'SN-42', name: 'North sensor' },
  ])
  const saved = vi.fn()
  render(<InstallationReportForm job={{ id: 3, revision: 5 }} onSaved={saved} />)
  fireEvent.click(await screen.findByRole('button', { name: "Lập báo cáo lắp đặt" }))
  fireEvent.change(screen.getByLabelText("Vị trí lắp đặt cho SN-42"), { target: { value: 'Canal edge' } })
  for (const label of ['Phụ kiện cho SN-42', 'Kết nối cho SN-42', 'Vận hành cho SN-42']) fireEvent.change(screen.getByLabelText(label), { target: { value: 'true' } })
  fireEvent.change(screen.getByLabelText("Bằng chứng kiểm tra cho SN-42"), { target: { value: 'Live reading received' } })
  fireEvent.change(screen.getByLabelText("Ghi chú lắp đặt và bàn giao"), { target: { value: 'Operation demonstrated' } })
  fireEvent.change(screen.getAllByLabelText("Thêm ảnh bằng chứng")[0], { target: { files: [new File(['installation'], 'result.jpg', { type: 'image/jpeg' })] } })
  expect(screen.getByRole('button', { name: "Gửi báo cáo lắp đặt" }).closest('fieldset').disabled).toBe(true)
  await screen.findByAltText("Ảnh bằng chứng 1")
  for (const label of ["Hợp đồng đã ký", "Biên bản bàn giao lắp đặt đã ký"]) {
    const group = within(screen.getByRole('group', { name: label }))
    fireEvent.change(group.getByLabelText("Thêm ảnh bằng chứng"), { target: { files: [new File(['signed'], 'signed.jpg', { type: 'image/jpeg' })] } })
    await group.findByAltText("Ảnh bằng chứng 1")
  }
  fireEvent.click(screen.getByRole('button', { name: "Gửi báo cáo lắp đặt" }))
  await vi.waitFor(() => expect(saved).toHaveBeenCalledWith({ id: 7 }))
  expect(request).toHaveBeenCalledWith('/api/installation-jobs/3/reports', expect.objectContaining({ method: 'POST', toastMessage: "Đã gửi báo cáo lắp đặt.", body: {
    completedAt: undefined, paperwork: { contract: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }], handover: [{ contentType: 'image/jpeg', dataBase64: btoa('signed') }], bills: [], paperContractNumber: '' },
    expectedRevision: 5, notes: 'Operation demonstrated', issues: null, images: [{ contentType: 'image/jpeg', dataBase64: btoa('installation') }], devices: [{ proposalLineId: 8, sensorNodeId: 2, uavId: null, gatewayId: null,
      installationLocation: 'Canal edge', accessoriesChecked: true, connectivityPassed: true, operationPassed: true, testResults: 'Live reading received' }],
  } }))
})
