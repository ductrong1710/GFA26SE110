import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, expect, test, vi } from 'vitest'
import JobReschedulePanel from '../src/components/app/JobReschedulePanel'
import ServiceTimeline from '../src/components/app/ServiceTimeline'
import ServiceReports from '../src/components/app/ServiceReports'
import { api } from '../src/services/api'
afterEach(() => { cleanup(); vi.restoreAllMocks() })
const job={id:8,revision:4,status:'IN_PROGRESS'}
const row={id:2,status:'PENDING',reason:'Missing controller',technicianId:3,earliestAt:'2027-01-01T03:00:00Z',oldScheduledAt:'2026-12-01T03:00:00Z',oldScheduledEndAt:'2026-12-01T05:00:00Z',evidenceJson:'[]'}
const slot={scheduledAt:'2027-01-01T03:00:00Z',scheduledEndAt:'2027-01-01T05:00:00Z',departureAt:'2026-12-31T03:00:00Z',returnAt:'2027-01-02T03:00:00Z'}
test.each(['service-jobs','installation-jobs'])('Admin uses suggestions and explicitly approves %s',async resource=>{
  const updated=vi.fn();const path=`/api/${resource}/8`
  const request=vi.spyOn(api,'request').mockImplementation(async(p,o={})=>p===path?{...job,revision:6}:o.method==='POST'?[{...row,status:'APPROVED'}]:p.endsWith('/suggestions')?{slots:[slot],message:'Not reserved'}:[row])
  render(<JobReschedulePanel resource={resource} job={job} canReview onUpdated={updated} />)
  fireEvent.click(await screen.findByRole('button',{name:"Gợi ý lịch quay lại"}))
  fireEvent.click(await screen.findByRole('button',{name:/Chọn lịch gợi ý 1/}))
  expect(screen.getByLabelText("Ngày giờ đến mới").value).toBe('2027-01-01T10:00')
  expect(request.mock.calls.filter(([,o])=>o.method==='POST')).toHaveLength(0)
  fireEvent.change(screen.getByLabelText("Lý do duyệt lịch quay lại"),{target:{value:'Parts ready'}})
  fireEvent.click(screen.getByRole('button',{name:"Duyệt lịch quay lại"}))
  await vi.waitFor(()=>expect(updated).toHaveBeenCalledWith({...job,revision:6}))
  expect(request).toHaveBeenCalledWith(`${path}/reschedule-requests/2/review`,{method:'POST',body:{expectedRevision:4,approve:true,note:'Parts ready',scheduledAt:'2027-01-01T03:00:00.000Z',scheduledEndAt:'2027-01-01T05:00:00.000Z',departureAt:'2026-12-31T03:00:00.000Z',returnAt:'2027-01-02T03:00:00.000Z'}})
})
test('409 retains schedule and reason but blocks another decision',async()=>{
  vi.spyOn(api,'request').mockImplementation(async(_,o={})=>{if(o.method==='POST')throw Object.assign(new Error('Slot now busy'),{status:409});return[row]})
  render(<JobReschedulePanel resource="service-jobs" job={job} canReview onUpdated={vi.fn()} />)
  fireEvent.change(await screen.findByLabelText("Ngày giờ đến mới"),{target:{value:'2027-01-01T10:00'}})
  fireEvent.change(screen.getByLabelText("Lý do duyệt lịch quay lại"),{target:{value:'Keep draft'}})
  fireEvent.click(screen.getByRole('button',{name:"Duyệt lịch quay lại"}))
  await screen.findByText('Slot now busy')
  expect(screen.getByLabelText("Ngày giờ đến mới").value).toBe('2027-01-01T10:00')
  expect(screen.getByLabelText("Lý do duyệt lịch quay lại").value).toBe('Keep draft')
  expect(screen.getByRole('button',{name:"Duyệt lịch quay lại"}).closest('fieldset').disabled).toBe(true)
  expect(screen.getByRole('button',{name:"Tải lại lịch quay lại và công việc"})).toBeTruthy()
})
test('rejection needs reason but no new dates; non-admin sees no review controls',async()=>{
  const request=vi.spyOn(api,'request').mockImplementation(async(p)=>p==='/api/service-jobs/8'?job:[row])
  const view=render(<JobReschedulePanel resource="service-jobs" job={job} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button',{name:"Từ chối lịch quay lại"}))
  expect(await screen.findByText("Nhập lý do xét duyệt.")).toBeTruthy()
  fireEvent.change(screen.getByLabelText("Lý do duyệt lịch quay lại"),{target:{value:'Keep original visit'}})
  fireEvent.click(screen.getByRole('button',{name:"Từ chối lịch quay lại"}))
  await vi.waitFor(()=>expect(request).toHaveBeenCalledWith('/api/service-jobs/8/reschedule-requests/2/review',{method:'POST',body:{expectedRevision:4,approve:false,note:'Keep original visit'}}))
  view.rerender(<JobReschedulePanel resource="service-jobs" job={job} onUpdated={vi.fn()} />)
  expect(screen.queryByRole('button',{name:"Gợi ý lịch quay lại"})).toBeNull()
})
test('empty suggestions are explicit and arrival before earliest time is blocked',async()=>{
  vi.spyOn(api,'request').mockImplementation(async p=>p.endsWith('/suggestions')?{slots:[],message:'No free slot within 30 days.'}:[row])
  render(<JobReschedulePanel resource="service-jobs" job={job} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button',{name:"Gợi ý lịch quay lại"}))
  await screen.findByText('No free slot within 30 days.')
  fireEvent.change(screen.getByLabelText("Ngày giờ đến mới"),{target:{value:'2026-12-31T10:00'}})
  expect(screen.getByRole('button',{name:"Duyệt lịch quay lại"}).disabled).toBe(true)
  expect(screen.getByRole('alert').textContent).toContain("sớm nhất")
})
test('timeline paginates server history and displays event actor and schedule',async()=>{
  const request=vi.spyOn(api,'request').mockImplementation(async(_,o)=>({items:[{id:o.query.page,action:o.query.page===1?'PLAN_EXECUTED':'PLAN_PROPOSED',userId:3,note:'Recorded step'}],pagination:{totalPages:2,totalItems:21,pageSize:20}}))
  render(<ServiceTimeline job={job} />)
  await screen.findByText("Đã thực hiện phương án")
  fireEvent.click(within(screen.getByRole('navigation',{name:"Phân trang lịch sử dịch vụ"})).getByRole('button',{name:'Trang 2'}))
  await screen.findByText('Đã đề xuất phương án')
  expect(request).toHaveBeenCalledWith('/api/service-jobs/8/history',expect.objectContaining({query:{page:2}}))
})
test('Admin cannot approve without report confirmation or matching execution',async()=>{
  let report={id:5,revision:1,planId:12,connectivityPassed:true,operationPassed:true}
  vi.spyOn(api,'request').mockImplementation(async p=>p.endsWith('/5')?report:{items:[report],pagination:{totalItems:1}})
  const view=render(<ServiceReports job={{...job,status:'OWNER_CONFIRMED',latestPlan:{id:13,status:'EXECUTED'}}} canReview onUpdated={vi.fn()} />)
  fireEvent.click(await screen.findByRole('button',{name:"Xem phiên bản báo cáo 1"}))
  await screen.findByRole('heading',{name:'Phiên bản báo cáo 1'})
  expect(screen.queryByRole('button',{name:"Phê duyệt kết quả dịch vụ"})).toBeNull()
  report={...report,confirmedAt:'2026-11-18T00:00:00Z'}
  view.rerender(<ServiceReports job={{...job,status:'OWNER_CONFIRMED',latestPlan:{id:13,status:'EXECUTED'}}} canReview onUpdated={vi.fn()} />)
  fireEvent.click(screen.getByRole('button',{name:"Xem phiên bản báo cáo 1"}))
  expect((await screen.findByRole('button',{name:"Phê duyệt kết quả dịch vụ"})).disabled).toBe(true)
})
