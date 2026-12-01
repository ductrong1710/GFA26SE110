import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceExecutionForm from '../src/components/app/ServiceExecutionForm'
import ServiceSupplyPanel from '../src/components/app/ServiceSupplyPanel'
import ServicePlan from '../src/components/app/ServicePlan'
import { api } from '../src/services/api'
afterEach(()=>{cleanup();vi.restoreAllMocks()})
const job={id:8,revision:7,status:'IN_PROGRESS',technicianId:3,currentAssignment:{isCurrent:true,technicianId:3,decision:'ACCEPTED'}}
const plan={id:12,version:2,status:'APPROVED',reviewerId:1,reviewedAt:'2026-11-18T00:00:00Z',totalVnd:0,handlingType:'REPAIR',priceLinesJson:'[]'}
const received={id:20,planId:12,technicianId:3,status:'RECEIVED',reviewedAt:'2026-11-18T00:00:00Z',receivedAt:'2026-11-18T01:00:00Z',lines:[{planLineNumber:0,requested:1,approved:1,received:1,used:0}]}
async function upload(label) {
  const group=within(screen.getByRole('group',{name:label}))
  fireEvent.change(group.getByLabelText("Thêm ảnh bằng chứng"),{target:{files:[new File(['proof'],'proof.jpg',{type:'image/jpeg'})]}})
  await group.findByAltText("Ảnh bằng chứng 1")
}
test.each([
  [{...plan,status:'PROPOSED'},job,[],[],/(?:Chờ quản trị viên duyệt phiên bản phương án này\.)/],
  [{...plan,status:'AWAITING_OWNER'},job,[],[],/(?:Chờ chủ nông trại duyệt chi phí\.)/],
  [{...plan,totalVnd:100},job,[],[],/(?:Chờ chủ nông trại duyệt chi phí\.)/],
  [plan,{...job,currentAssignment:{...job.currentAssignment,decision:'PENDING'}},[],[],/(?:Nhận và bắt đầu công việc hiện tại trước khi ghi nhận thực hiện\.)/],
  [plan,job,[],[{status:'PENDING'}],/(?:Chờ quản trị viên duyệt lịch quay lại\.)/],
  [{...plan,handlingType:'REPLACEMENT',uavId:31},job,[],[],/(?:Yêu cầu vật tư, chờ quản trị viên duyệt, rồi xác nhận đã nhận đủ số lượng được duyệt\.)/],
  [{...plan,handlingType:'REPLACEMENT',uavId:31},job,[{...received,technicianId:9}],[],/(?:Yêu cầu vật tư, chờ quản trị viên duyệt, rồi xác nhận đã nhận đủ số lượng được duyệt\.)/],
  [{...plan,handlingType:'REPLACEMENT',uavId:31},job,[{...received,lines:[{...received.lines[0],received:0}]}],[],/(?:Yêu cầu vật tư, chờ quản trị viên duyệt, rồi xác nhận đã nhận đủ số lượng được duyệt\.)/],
])('execution waits for the missing workflow gate %#',async(p,j,rows,visits,message)=>{
  vi.spyOn(api,'request').mockResolvedValue(visits)
  render(<ServiceExecutionForm job={j} plan={p} supplies={{data:rows}} submit={vi.fn()} />)
  await screen.findByText(message)
  expect(screen.getByRole('button',{name:"Ghi nhận thực hiện phương án"}).disabled).toBe(true)
})
test('paid replacement requires consent, complete receipt and all serial evidence',async()=>{
  vi.spyOn(api,'request').mockResolvedValue([]);const submit=vi.fn()
  render(<ServiceExecutionForm job={job} plan={{...plan,handlingType:'REPLACEMENT',uavId:31,totalVnd:100,ownerApprovedById:9,ownerApprovedAt:'2026-11-18T00:00:00Z'}} supplies={{data:[received]}} submit={submit} />)
  await screen.findByText(/(?:Chỉ xác nhận công việc thực tế sau khi nhận vật tư\. Ghi nhận thay thế sẽ cập nhật thiết bị ngay và giữ lịch sử thiết bị cũ\.)/)
  await upload("Thỏa thuận dịch vụ đã ký");await upload("Ảnh số sê-ri thiết bị cũ")
  expect(screen.getByRole('button',{name:"Ghi nhận thực hiện phương án"}).disabled).toBe(true)
  await upload("Ảnh số sê-ri thiết bị mới")
  fireEvent.click(screen.getByRole('button',{name:"Ghi nhận thực hiện phương án"}))
  expect(submit).toHaveBeenCalledWith({signedAgreement:[expect.any(Object)],oldDeviceImages:[expect.any(Object)],newDeviceImages:[expect.any(Object)]})
})
test('no-material zero-cost repair needs no supply request',async()=>{
  vi.spyOn(api,'request').mockResolvedValue([])
  render(<ServiceSupplyPanel job={job} plan={plan} canWork onUpdated={vi.fn()} />)
  await screen.findByText('Chưa có yêu cầu vật tư.')
  expect(screen.queryByRole('button',{name:'Yêu cầu vật tư theo phương án'})).toBeNull()
})
test('receive sends current revision and refreshes current job after success',async()=>{
  const update=vi.fn();const request=vi.spyOn(api,'request').mockImplementation(async(p,o={})=>o.method==='POST'?[received]:p==='/api/service-jobs/8'?{...job,revision:8}:[{...received,status:'APPROVED'}])
  render(<ServiceSupplyPanel job={job} plan={{...plan,handlingType:'REPLACEMENT'}} canWork onUpdated={update} />)
  fireEvent.change(await screen.findByLabelText('Ghi chú vật tư'),{target:{value:'Serial checked'}})
  fireEvent.click(await screen.findByRole('button',{name:'Xác nhận đã nhận đủ'}))
  await vi.waitFor(()=>expect(update).toHaveBeenCalledWith({...job,revision:8}))
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/supply-requests/20/receive',{method:'POST',body:{expectedRevision:7,note:'Serial checked',approve:true}})
})
test('Technician proposes manual travel without deciding price or warranty',async()=>{
  vi.spyOn(api,'get').mockResolvedValue({items:[],pagination:{totalPages:1}})
  const request=vi.spyOn(api,'request').mockImplementation(async p=>p==='/api/service-jobs/8'?job:[])
  render(<ServicePlan job={job} canWork onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button',{name:"Thêm công sửa chữa hoặc đi lại"}))
  fireEvent.change(screen.getByLabelText("Loại khoản mục"),{target:{value:'TRAVEL'}})
  fireEvent.change(screen.getByLabelText("Tên khoản mục"),{target:{value:'Return trip'}})
  fireEvent.change(screen.getByLabelText("Lý do tính phí hoặc bảo hành"),{target:{value:'Remote site'}})
  fireEvent.change(screen.getByLabelText("Ghi chú phương án dịch vụ"),{target:{value:'Fault diagnosis'}})
  await vi.waitFor(()=>expect(screen.getByRole('button',{name:"Gửi phương án dịch vụ"}).disabled).toBe(false))
  fireEvent.click(screen.getByRole('button',{name:"Gửi phương án dịch vụ"}))
  await vi.waitFor(()=>expect(request).toHaveBeenCalledWith('/api/operations/service-jobs/8/plans',expect.objectContaining({body:expect.objectContaining({lines:[{publicContentId:0,kind:'TRAVEL',name:'Return trip',quantity:1,warranty:false,reason:'Remote site'}]})})))
  expect(screen.queryByLabelText('Đơn giá VND')).toBeNull()
})

test.each([false,true])('execution refreshes physical device or preserves evidence on conflict (conflict=%s)',async conflict=>{
  const replacement={...plan,handlingType:'REPLACEMENT',uavId:31}
  vi.spyOn(api,'get').mockResolvedValue({items:[],pagination:{totalPages:1}})
  const updated=vi.fn()
  const request=vi.spyOn(api,'request').mockImplementation(async(p,o={})=>{
    if(o.method==='POST') {
      if(conflict)throw Object.assign(new Error('Device reserved elsewhere'),{status:409})
      return [{...replacement,status:'EXECUTED',executedAt:'2026-11-18T00:00:00Z'}]
    }
    if(p==='/api/service-jobs/8')return {...job,revision:8,currentDeviceCode:'UAV-NEW'}
    if(p.endsWith('/plans'))return [replacement]
    if(p.endsWith('/supply-requests'))return [received]
    return []
  })
  render(<ServicePlan job={job} canWork onUpdated={updated} />)
  await screen.findByText(/(?:Chỉ xác nhận công việc thực tế sau khi nhận vật tư\. Ghi nhận thay thế sẽ cập nhật thiết bị ngay và giữ lịch sử thiết bị cũ\.)/)
  for(const label of ["Thỏa thuận dịch vụ đã ký","Ảnh số sê-ri thiết bị cũ","Ảnh số sê-ri thiết bị mới"])await upload(label)
  fireEvent.click(screen.getByRole('button',{name:"Ghi nhận thực hiện phương án"}))
  await vi.waitFor(()=>expect(request).toHaveBeenCalledWith('/api/operations/service-plans/12/execute',expect.objectContaining({body:expect.objectContaining({expectedRevision:7,newDeviceImages:[expect.any(Object)]})})))
  if(conflict) {
    await screen.findByText('Device reserved elsewhere')
    expect(screen.getAllByAltText("Ảnh bằng chứng 1")).toHaveLength(3)
    expect(screen.getByRole('button',{name:"Ghi nhận thực hiện phương án"}).disabled).toBe(true)
    expect(updated).not.toHaveBeenCalled()
  } else await vi.waitFor(()=>expect(updated).toHaveBeenCalledWith({...job,revision:8,currentDeviceCode:'UAV-NEW'}))
})
