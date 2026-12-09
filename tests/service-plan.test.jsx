import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import ServicePlan from '../src/features/service-jobs/components/ServicePlan'
import { api } from '../src/shared/api'

afterEach(() => { cleanup(); vi.restoreAllMocks() })
const job = { id: 8, revision: 4, status: 'IN_PROGRESS' }
test('reopened work requires a new plan after the previous plan was applied', async () => {
  setup([{ id: 12, status: 'APPLIED', priceLinesJson: '[]', evidenceJson: '{}' }])
  expect(await screen.findByLabelText('Ghi chú phương án dịch vụ')).toBeTruthy()
  expect(screen.queryByText('Report enabled')).toBeNull()
})
function setup(plans = [], props = {}) {
  vi.spyOn(api, 'get').mockResolvedValue({ items: [], pagination: { totalPages: 1 } })
  const request = vi.spyOn(api, 'request').mockImplementation(async (path, options = {}) => {
    if (options.method === 'POST') return []
    return path === '/api/service-jobs/8' ? { ...job, revision: 5 } : plans
  })
  const onUpdated = vi.fn()
  render(<ServicePlan job={job} canWork canReview={false} onUpdated={onUpdated} {...props}>{ready => ready ? <p>Report enabled</p> : null}</ServicePlan>)
  return { request, onUpdated }
}
test('technician submits a no-charge repair plan with job revision and refreshes the job', async () => {
  const { request, onUpdated } = setup()
  fireEvent.change(await screen.findByLabelText('Ghi chú phương án dịch vụ'), { target: { value: 'Clean and test motor' } })
  fireEvent.click(screen.getByRole('button', { name: 'Gửi phương án dịch vụ' }))
  await vi.waitFor(() => expect(onUpdated).toHaveBeenCalledWith({ ...job, revision: 5 }))
  expect(request).toHaveBeenCalledWith('/api/operations/service-jobs/8/plans', { method: 'POST', body: { expectedRevision: 4, note: 'Clean and test motor', lines: [] } })
  expect(screen.queryByText('Report enabled')).toBeNull()
})
test('administrator reviews proposed plan using the current job revision', async () => {
  const { request } = setup([{ id: 12, status: 'PROPOSED', priceLinesJson: '[]', evidenceJson: '{}' }], { canWork: false, canReview: true })
  fireEvent.change(await screen.findByLabelText('Ghi chú duyệt phương án'), { target: { value: 'Approved repair' } })
  fireEvent.click(screen.getByRole('button', { name: 'Duyệt phương án dịch vụ' }))
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/operations/service-plans/12/review', { method: 'POST', body: { expectedRevision: 4, approve: true, note: 'Approved repair' } }))
  expect(screen.queryByLabelText('Ghi chú phương án dịch vụ')).toBeNull()
})
test('replacement execution requires signed agreement and both serial image groups', async () => {
  const { request } = setup([{ id: 12, status: 'APPROVED', uavId: 3, priceLinesJson: '[]', evidenceJson: '{}' }])
  const button = await screen.findByRole('button', { name: 'Ghi nhận thực hiện phương án' })
  expect(button.disabled).toBe(true)
  for (const label of ['Biên bản thỏa thuận dịch vụ đã ký', 'Minh chứng số sê-ri thiết bị cũ', 'Minh chứng số sê-ri thiết bị mới']) {
    const group = within(screen.getByRole('group', { name: label }))
    fireEvent.change(group.getByLabelText('Thêm ảnh minh chứng'), { target: { files: [new File(['signed'], 'paper.jpg', { type: 'image/jpeg' })] } })
    await group.findByAltText('Ảnh minh chứng 1')
  }
  fireEvent.click(button)
  await vi.waitFor(() => expect(request).toHaveBeenCalledWith('/api/operations/service-plans/12/execute', expect.objectContaining({ body: expect.objectContaining({ expectedRevision: 4, signedAgreement: [expect.any(Object)], oldDeviceImages: [expect.any(Object)], newDeviceImages: [expect.any(Object)] }) })))
})
test('only executed plans enable the report and stored PascalCase evidence is visible', async () => {
  setup([{ id: 12, status: 'EXECUTED', priceLinesJson: '[{"Name":"Motor","Quantity":1,"UnitPriceVnd":100,"Warranty":true,"Reason":"Thuộc phạm vi bảo hành","TotalVnd":0}]', evidenceJson: '{"SignedAgreement":[{"ContentType":"image/jpeg","DataBase64":"c2lnbmVk"}]}' }])
  expect(await screen.findByText('Report enabled')).toBeTruthy()
  expect(screen.getByAltText('Ảnh minh chứng 1')).toBeTruthy()
  expect(screen.getByText(/Thuộc phạm vi bảo hành/)).toBeTruthy()
})
