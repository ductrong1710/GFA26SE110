import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import JobReschedulePanel from '../src/components/app/JobReschedulePanel'
import ServiceReportForm from '../src/components/app/ServiceReportForm'
import InstallationReportForm from '../src/components/app/InstallationReportForm'
import { api } from '../src/services/api'
afterEach(()=>{cleanup();vi.restoreAllMocks()})
const job={id:8,revision:4,status:'REWORK',technicianId:3}
async function upload(label) {
  const group=within(screen.getByRole('group',{name:label}))
  fireEvent.change(group.getByLabelText("Thêm ảnh bằng chứng"),{target:{files:[new File(['proof'],'proof.jpg',{type:'image/jpeg'})]}})
  await group.findByAltText("Ảnh bằng chứng 1")
}
test.each(['service-jobs','installation-jobs'])('Technician requests a return visit for %s without changing schedule',async resource=>{
  let rows=[]; const updated=vi.fn()
  const request=vi.spyOn(api,'request').mockImplementation(async(p,o={})=>{
    if(o.method==='POST'){ rows=[{id:10,status:'PENDING',reason:'UAV-8 missing controller',evidenceJson:'[]'}];return rows }
    return p===`/api/${resource}/8`?{...job,revision:5}:rows
  })
  render(<JobReschedulePanel resource={resource} job={job} canRequest onUpdated={updated} />)
  fireEvent.change(await screen.findByLabelText("Thiết bị thiếu hoặc hỏng và lý do"),{target:{value:'UAV-8 missing controller'}})
  fireEvent.change(screen.getByLabelText("Thời gian sớm nhất có thể quay lại (giờ Việt Nam)"),{target:{value:'2027-01-01T10:00'}})
  expect(screen.getByRole('button',{name:"Gửi yêu cầu quay lại"}).disabled).toBe(true)
  await upload("Bằng chứng thiết bị thiếu hoặc hỏng")
  fireEvent.click(screen.getByRole('button',{name:"Gửi yêu cầu quay lại"}))
  await screen.findByText(/(?:Lịch quay lại đang chờ quản trị viên duyệt\. Chưa thể báo hoàn tất trước khi được xử lý\.)/)
  expect(request).toHaveBeenCalledWith(`/api/${resource}/8/reschedule-requests`,{method:'POST',body:{expectedRevision:4,reason:'UAV-8 missing controller',earliestAt:'2027-01-01T03:00:00.000Z',evidence:[expect.any(Object)]}})
  await vi.waitFor(()=>expect(updated).toHaveBeenCalledWith({...job,revision:5}))
  expect(screen.queryByRole('button',{name:"Duyệt lịch quay lại"})).toBeNull()
  expect(screen.queryByRole('button',{name:"Gửi yêu cầu quay lại"})).toBeNull()
})
test('request conflict keeps evidence and reason but blocks duplicate submission',async()=>{
  vi.spyOn(api,'request').mockImplementation(async(_,o={})=>{if(o.method==='POST')throw Object.assign(new Error('Job changed'),{status:409});return []})
  render(<JobReschedulePanel resource="service-jobs" job={job} canRequest onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Thiết bị thiếu hoặc hỏng và lý do"),{target:{value:'Broken device'}})
  fireEvent.change(screen.getByLabelText("Thời gian sớm nhất có thể quay lại (giờ Việt Nam)"),{target:{value:'2027-01-01T10:00'}})
  await upload("Bằng chứng thiết bị thiếu hoặc hỏng")
  fireEvent.click(screen.getByRole('button',{name:"Gửi yêu cầu quay lại"}))
  await screen.findByText('Job changed')
  expect(screen.getByLabelText("Thiết bị thiếu hoặc hỏng và lý do").value).toBe('Broken device')
  expect(screen.getByAltText("Ảnh bằng chứng 1")).toBeTruthy()
  expect(screen.getByRole('button',{name:"Gửi yêu cầu quay lại"}).closest('fieldset').disabled).toBe(true)
})
test('rework shows the returned reason and requires a new execution for additional work',async()=>{
  vi.spyOn(api,'request').mockImplementation(async p=>p.endsWith('/reschedule-requests')?[]:p.endsWith('/5')?{id:5,reviewNote:'Connectivity still fails'}:{items:[{id:5,planId:12}],pagination:{totalItems:1}})
  const view=render(<ServiceReportForm job={job} plan={{id:12,version:2,status:'EXECUTED'}} onSaved={vi.fn()} />)
  await screen.findByText("Yêu cầu làm lại: Connectivity still fails")
  fireEvent.change(screen.getByLabelText("Phạm vi làm lại"),{target:{value:'ADDITIONAL_WORK'}})
  expect(screen.getByText("Công việc bổ sung cần phương án mới đã thực hiện trước khi báo cáo.")).toBeTruthy()
  expect(screen.getByRole('button',{name:"Gửi báo cáo dịch vụ"}).closest('fieldset').disabled).toBe(true)
  view.rerender(<ServiceReportForm job={job} plan={{id:13,version:3,status:'EXECUTED'}} onSaved={vi.fn()} />)
  expect(screen.queryByText("Công việc bổ sung cần phương án mới đã thực hiện trước khi báo cáo.")).toBeNull()
})
test.each(['service','installation'])('pending visit blocks %s completion form',async type=>{
  vi.spyOn(api,'request').mockImplementation(async p=>p.endsWith('/reschedule-requests')?[{id:10,status:'PENDING'}]:p.endsWith('/devices')?[{id:1,proposalLineId:2,code:'UAV-8',uavId:31}]:{items:[],pagination:{totalItems:0}})
  render(type==='service'?<ServiceReportForm job={{...job,status:'IN_PROGRESS'}} plan={{id:12,status:'EXECUTED'}} onSaved={vi.fn()} />:<InstallationReportForm job={job} onSaved={vi.fn()} />)
  await screen.findByText("Xử lý yêu cầu quay lại trước khi báo hoàn tất.")
  if(type==='installation')fireEvent.click(screen.getByRole('button',{name:"Lập báo cáo lắp đặt"}))
  expect(screen.getByRole('button',{name:type==='service'?"Gửi báo cáo dịch vụ":"Gửi báo cáo lắp đặt"}).closest('fieldset').disabled).toBe(true)
})

test('successful visit request stays pending when job refresh fails and is not submitted twice',async()=>{
  const request=vi.spyOn(api,'request').mockImplementation(async(p,o={})=>{
    if(o.method==='POST')return [{id:10,status:'PENDING',evidenceJson:'[]'}]
    if(p==='/api/service-jobs/8')throw new Error('Refresh unavailable')
    return []
  })
  render(<JobReschedulePanel resource="service-jobs" job={job} canRequest onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Thiết bị thiếu hoặc hỏng và lý do"),{target:{value:'Broken device'}})
  fireEvent.change(screen.getByLabelText("Thời gian sớm nhất có thể quay lại (giờ Việt Nam)"),{target:{value:'2027-01-01T10:00'}})
  await upload("Bằng chứng thiết bị thiếu hoặc hỏng")
  fireEvent.click(screen.getByRole('button',{name:"Gửi yêu cầu quay lại"}))
  await screen.findByText('Refresh unavailable')
  expect(screen.getByRole('button',{name:"Tải lại công việc sau yêu cầu quay lại"})).toBeTruthy()
  expect(screen.queryByRole('button',{name:"Gửi yêu cầu quay lại"})).toBeNull()
  expect(request.mock.calls.filter(([,o])=>o?.method==='POST')).toHaveLength(1)
})
