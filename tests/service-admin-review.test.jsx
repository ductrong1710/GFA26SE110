import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceQuoteReview from '../src/components/app/ServiceQuoteReview'
import ServiceSupplyPanel from '../src/components/app/ServiceSupplyPanel'
import ServicePlan from '../src/components/app/ServicePlan'
import { api } from '../src/services/api'
afterEach(() => { cleanup(); vi.restoreAllMocks() })
const plan = { id: 12, version: 3, status: 'PROPOSED', totalVnd: 125, priceLinesJson: JSON.stringify([{ publicContentId: 0, kind: 'LABOR', name: "Sửa chữa", quantity: 1, unitPriceVnd: 125, reason: 'Not covered', warranty: false }]), contractSnapshotJson: JSON.stringify({ contractId: 5, farmId: 2, ownerId: 9, code: 'UAV-5', status: 'ACTIVE' }) }
const job = { id: 8, revision: 4, status: 'IN_PROGRESS', technicianId: 3 }
test('Admin reviews snapshot and submits numeric prices without a client total', async () => {
  const submit=vi.fn(); render(<ServiceQuoteReview plan={plan} submit={submit} />)
  expect(screen.getByText('UAV-5')).toBeTruthy()
  expect(screen.getByText(/Tổng tiền đang lưu trên hệ thống/).textContent).toContain('125')
  fireEvent.change(screen.getByLabelText('Đơn giá VND'), { target: { value: '150.25' } })
  fireEvent.change(screen.getByLabelText("Ghi chú duyệt phương án"), { target: { value: 'Contract checked' } })
  fireEvent.click(screen.getByRole('button', { name: "Duyệt phương án dịch vụ" }))
  expect(submit).toHaveBeenCalledWith({ approve: true, note: 'Contract checked', lines: [expect.objectContaining({ quantity: 1, unitPriceVnd: 150.25 })], warrantyEvidence: [] })
})
test('return needs reason but not completed quote lines or warranty evidence', () => {
  const submit=vi.fn(); render(<ServiceQuoteReview plan={plan} submit={submit} />)
  fireEvent.change(screen.getByLabelText('Nội dung'), { target: { value: '' } })
  fireEvent.click(screen.getByLabelText('Được bảo hành toàn bộ dòng'))
  expect(screen.getByRole('button', { name: "Duyệt phương án dịch vụ" }).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button', { name: "Trả phương án dịch vụ" }))
  expect(submit).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText("Ghi chú duyệt phương án"), { target: { value: 'Need diagnosis' } })
  fireEvent.click(screen.getByRole('button', { name: "Trả phương án dịch vụ" }))
  expect(submit).toHaveBeenCalledWith({ approve: false, note: 'Need diagnosis' })
})
test('warranty approval includes supporting evidence', async () => {
  const submit=vi.fn(); render(<ServiceQuoteReview plan={plan} submit={submit} />)
  fireEvent.click(screen.getByLabelText('Được bảo hành toàn bộ dòng'))
  fireEvent.change(screen.getByLabelText("Ghi chú duyệt phương án"), { target: { value: 'Warranty verified' } })
  const group=within(screen.getByRole('group', { name: 'Bằng chứng bảo hành' }))
  fireEvent.change(group.getByLabelText("Thêm ảnh bằng chứng"), { target: { files: [new File(['proof'], 'proof.jpg', { type: 'image/jpeg' })] } })
  await group.findByAltText("Ảnh bằng chứng 1")
  fireEvent.click(screen.getByRole('button', { name: "Duyệt phương án dịch vụ" }))
  expect(submit).toHaveBeenCalledWith(expect.objectContaining({ warrantyEvidence: [expect.any(Object)], lines: [expect.objectContaining({ warranty: true })] }))
})
const supply = { id: 20, planId: 12, technicianId: 3, status: 'REQUESTED', plan: { version: 3, deviceCode: 'UAV-NEW' }, lines: [{ id: 1, name: 'Replacement', requested: 1, approved: 0, received: 0, used: 0 }] }
test('supply approval shows serial and version, sends revision, and locks after 409', async () => {
  const request=vi.spyOn(api,'request').mockImplementation(async (_, options={}) => { if(options.method==='POST') throw Object.assign(new Error('Serial reserved elsewhere'), { status: 409 }); return [supply] })
  render(<ServiceSupplyPanel job={job} plan={{...plan,status:'APPROVED'}} canReview onUpdated={vi.fn()} />)
  expect(await screen.findByText(/UAV-NEW/)).toBeTruthy()
  fireEvent.change(screen.getByLabelText('Ghi chú vật tư'), { target: { value: 'Checked serial' } })
  fireEvent.click(screen.getByRole('button', { name: 'Duyệt cấp vật tư' }))
  await screen.findByText('Serial reserved elsewhere')
  expect(screen.getByLabelText('Ghi chú vật tư').value).toBe('Checked serial')
  expect(screen.getByRole('button', { name: 'Duyệt cấp vật tư' }).disabled).toBe(true)
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/supply-requests/20/review',{method:'POST',body:{expectedRevision:4,note:'Checked serial',approve:true}})
})
test('Owner cannot review supplies and consumed materials cannot be returned', async () => {
  vi.spyOn(api,'request').mockResolvedValue([{...supply,status:'RECEIVED',lines:[{...supply.lines[0],used:1}]}])
  const view=render(<ServiceSupplyPanel job={job} plan={plan} canReview onUpdated={vi.fn()} />)
  await screen.findByText(/UAV-NEW/)
  expect(screen.queryByRole('button',{name:'Xác nhận thu hồi / hủy cấp'})).toBeNull()
  view.rerender(<ServiceSupplyPanel job={job} plan={plan} onUpdated={vi.fn()} />)
  expect(screen.queryByLabelText('Ghi chú vật tư')).toBeNull()
})
test('replacement choices load every page and proposal sends selected serial', async () => {
  const get=vi.spyOn(api,'get').mockImplementation(async (_, q)=>({items:q.page===1?[{code:'UAV-A',name:'First',uavId:30}]:[{code:'UAV-B',name:'Second',uavId:31}],pagination:{totalPages:2}}))
  const request=vi.spyOn(api,'request').mockImplementation(async path=>path==='/api/service-jobs/8'?job:[])
  render(<ServicePlan job={job} canWork onUpdated={vi.fn()} />)
  await screen.findByRole('option',{name:'UAV-B · Second'})
  expect(get).toHaveBeenCalledTimes(2)
  fireEvent.change(screen.getByLabelText("Thiết bị thay thế"),{target:{value:'UAV-B'}})
  fireEvent.change(screen.getByLabelText("Ghi chú phương án dịch vụ"),{target:{value:'Replace damaged UAV'}})
  fireEvent.click(screen.getByRole('button',{name:"Gửi phương án dịch vụ"}))
  await vi.waitFor(()=>expect(request).toHaveBeenCalledWith('/api/operations/service-jobs/8/plans',expect.objectContaining({body:expect.objectContaining({uavId:31,handlingType:'REPLACEMENT'})})))
})

test('unused supply return is recorded once even if refreshing the job fails', async () => {
  let posts=0
  const request=vi.spyOn(api,'request').mockImplementation(async (path,options={})=>{
    if(options.method==='POST') { posts++; return [{...supply,status:'RETURNED'}] }
    if(path==='/api/service-jobs/8') throw new Error('Refresh failed')
    return [{...supply,status:'RECEIVED'}]
  })
  render(<ServiceSupplyPanel job={job} plan={{...plan,status:'APPROVED'}} canReview onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText('Ghi chú vật tư'),{target:{value:'Unused device returned'}})
  fireEvent.click(await screen.findByRole('button',{name:'Xác nhận thu hồi / hủy cấp'}))
  await screen.findByText('Refresh failed')
  expect(posts).toBe(1)
  expect(screen.queryByRole('button',{name:'Xác nhận thu hồi / hủy cấp'})).toBeNull()
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/supply-requests/20/return',expect.objectContaining({body:{expectedRevision:4,note:'Unused device returned',approve:true}}))
})
test('plan conflict keeps review draft but blocks another decision until reload', async () => {
  vi.spyOn(api,'request').mockImplementation(async (path,options={})=>{
    if(options.method==='POST') throw Object.assign(new Error('Stale plan'),{status:409})
    return path.endsWith('/plans')?[plan]:[]
  })
  render(<ServicePlan job={job} canReview onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Ghi chú duyệt phương án"),{target:{value:'Keep draft'}})
  fireEvent.click(screen.getByRole('button',{name:"Duyệt phương án dịch vụ"}))
  await screen.findByText('Stale plan')
  expect(screen.getByLabelText("Ghi chú duyệt phương án").value).toBe('Keep draft')
  expect(screen.getByRole('button',{name:"Duyệt phương án dịch vụ"}).closest('fieldset').disabled).toBe(true)
  expect(screen.getByRole('button',{name:"Tải lại công việc và phương án; bỏ bản nháp xét duyệt"})).toBeTruthy()
})
