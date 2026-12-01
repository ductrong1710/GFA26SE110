import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter, useLocation } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceAssignmentResponse from '../src/components/app/ServiceAssignmentResponse'
import ServiceJobsPage from '../src/pages/app/ServiceJobsPage'
import { api } from '../src/services/api'
import { PERMISSIONS as P } from '../src/config/permissions'
vi.mock('../src/context/AuthContext', () => ({ useAuth: () => ({ user: { id: 3 }, can: p => p === P.SERVICE_JOBS_WORK }) }))
afterEach(() => { cleanup(); vi.restoreAllMocks() })
const attempt = { id: 15, sequence: 2, technicianId: 3, isCurrent: true, decision: 'PENDING', note: 'Inspect motor', scheduledAt: '2027-01-01T03:00:00Z', scheduledEndAt: '2027-01-01T05:00:00Z' }
const job = { id: 8, revision: 4, status: 'ASSIGNED', type: 'REPAIR', technicianId: 3, deviceCode: 'UAV-8', farmId: 2, currentAssignment: attempt, assignmentActions: ['ACCEPT', 'REJECT'], history: [], images: [] }
test.each([['Nhận việc','accept',true],['Từ chối việc','reject',false]])('responds through current attempt: %s',async(label,action,accepted)=>{
  const request=vi.spyOn(api,'request').mockResolvedValue({}); const responded=vi.fn()
  render(<ServiceAssignmentResponse job={job} technicianId={3} onResponded={responded} />)
  fireEvent.click(screen.getByRole('button',{name:label}))
  expect(request).not.toHaveBeenCalled()
  fireEvent.change(screen.getByLabelText('Lý do / ghi chú'),{target:{value:'  Confirmed reason  '}})
  fireEvent.click(screen.getByRole('button',{name:label}))
  await vi.waitFor(()=>expect(responded).toHaveBeenCalledWith(accepted))
  expect(request).toHaveBeenCalledWith(`/api/service-jobs/8/assignments/15/${action}`,{method:'POST',body:{expectedRevision:4,note:'Confirmed reason'}})
})
test('pending request blocks duplicate clicks and conflict preserves reason until reload',async()=>{
  let reject
  const request=vi.spyOn(api,'request').mockImplementation(()=>new Promise((_,r)=>{reject=r}))
  const reload=vi.fn()
  render(<ServiceAssignmentResponse job={job} technicianId={3} onResponded={vi.fn()} onReload={reload} />)
  fireEvent.change(screen.getByLabelText('Lý do / ghi chú'),{target:{value:'Keep reason'}})
  fireEvent.click(screen.getByRole('button',{name:'Nhận việc'})); fireEvent.click(screen.getByRole('button',{name:'Từ chối việc'}))
  expect(request).toHaveBeenCalledTimes(1)
  reject(Object.assign(new Error('Assignment changed'),{status:409}))
  await screen.findByText('Assignment changed')
  expect(screen.getByLabelText('Lý do / ghi chú').value).toBe('Keep reason')
  expect(screen.getByRole('button',{name:'Nhận việc'}).closest('fieldset').disabled).toBe(true)
  fireEvent.click(screen.getByRole('button',{name:'Tải lại phân công trước khi phản hồi'}))
  expect(reload).toHaveBeenCalledOnce()
})
test('different technician, old attempt and denied actions never expose usable response buttons',()=>{
  const request=vi.spyOn(api,'request')
  const view=render(<ServiceAssignmentResponse job={job} technicianId={9} onResponded={vi.fn()} />)
  expect(screen.queryByRole('button',{name:'Nhận việc'})).toBeNull()
  view.rerender(<ServiceAssignmentResponse job={{...job,currentAssignment:{...attempt,isCurrent:false}}} technicianId={3} onResponded={vi.fn()} />)
  expect(screen.queryByRole('button',{name:'Nhận việc'})).toBeNull()
  view.rerender(<ServiceAssignmentResponse job={{...job,assignmentActions:[]}} technicianId={3} onResponded={vi.fn()} />)
  expect(screen.getByRole('button',{name:'Nhận việc'}).disabled).toBe(true)
  expect(request).not.toHaveBeenCalled()
})
function Location() { return <p data-testid="location">{useLocation().search}</p> }
function pageRequest() {
  let current=job; let denied=false
  const request=vi.spyOn(api,'request').mockImplementation(async(path,options={})=>{
    if(options.method==='POST') {
      if(path.endsWith('/reject')) { denied=true; return { decision:'REJECTED' } }
      if(path.endsWith('/accept')) { current={...job,revision:5,status:'ACCEPTED',currentAssignment:{...attempt,decision:'ACCEPTED'},assignmentActions:['START']};return {decision:'ACCEPTED'} }
      if(path.endsWith('/start')) { current={...current,revision:6,status:'IN_PROGRESS',assignmentActions:[]};return current }
    }
    if(path==='/api/service-jobs/8') { if(denied)throw Object.assign(new Error('No longer assigned'),{status:403});return current }
    if(path.endsWith('/plans')||path.endsWith('/supply-requests')||path.endsWith('/reschedule-requests')||path==='/api/public-components')return []
    return {items:path==='/api/service-jobs'&&!denied?[current]:[],pagination:{totalItems:0}}
  })
  vi.spyOn(api,'get').mockResolvedValue({items:[],pagination:{totalPages:1}})
  return request
}
test('reject closes details and removes deep link without fetching the inaccessible job again',async()=>{
  const request=pageRequest()
  render(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /><Location /></MemoryRouter>)
  fireEvent.change(await screen.findByLabelText('Lý do / ghi chú'),{target:{value:"Chưa khả dụng"}})
  fireEvent.click(screen.getByRole('button',{name:'Từ chối việc'}))
  await screen.findByText(/(?:Đã từ chối\. Quản trị viên đã được thông báo; công việc này sẽ không được giao lại cho bạn\.)/)
  expect(screen.queryByRole('heading',{name:"Công việc dịch vụ #8"})).toBeNull()
  expect(screen.getByTestId('location').textContent).toBe('')
  expect(request.mock.calls.filter(([p])=>p==='/api/service-jobs/8')).toHaveLength(1)
})
test('accept reloads the job; start uses the new revision and is not available before acceptance',async()=>{
  const request=pageRequest()
  render(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /></MemoryRouter>)
  fireEvent.change(await screen.findByLabelText('Lý do / ghi chú'),{target:{value:'Ready'}})
  expect(screen.queryByRole('button',{name:"Bắt đầu công việc dịch vụ"})).toBeNull()
  fireEvent.click(screen.getByRole('button',{name:'Nhận việc'}))
  fireEvent.click(await screen.findByRole('button',{name:"Bắt đầu công việc dịch vụ"}))
  await vi.waitFor(()=>expect(request).toHaveBeenCalledWith('/api/service-jobs/8/start',{method:'POST',body:{expectedRevision:5}}))
  await vi.waitFor(()=>expect(screen.queryByRole('button',{name:"Bắt đầu công việc dịch vụ"})).toBeNull())
})
test('403 response exits the inaccessible job instead of retrying the decision',async()=>{
  vi.spyOn(api,'request').mockRejectedValue(Object.assign(new Error('Role removed'),{status:403}))
  const unavailable=vi.fn()
  render(<ServiceAssignmentResponse job={job} technicianId={3} onResponded={vi.fn()} onUnavailable={unavailable} />)
  fireEvent.change(screen.getByLabelText('Lý do / ghi chú'),{target:{value:'Ready'}})
  fireEvent.click(screen.getByRole('button',{name:'Nhận việc'}))
  await vi.waitFor(()=>expect(unavailable).toHaveBeenCalledOnce())
})

test('start conflict requires reload and respects changed backend actions',async()=>{
  let current={...job,status:'ACCEPTED',currentAssignment:{...attempt,decision:'ACCEPTED'},assignmentActions:['START']}
  const request=vi.spyOn(api,'request').mockImplementation(async(path,options={})=>{
    if(options.method==='POST') { current={...current,revision:5,assignmentActions:[]};throw Object.assign(new Error('Visit awaits review'),{status:409}) }
    if(path==='/api/service-jobs/8')return current
    if(path.endsWith('/plans')||path.endsWith('/reschedule-requests'))return []
    return {items:[],pagination:{totalItems:0}}
  })
  render(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /></MemoryRouter>)
  fireEvent.click(await screen.findByRole('button',{name:"Bắt đầu công việc dịch vụ"}))
  await screen.findByText('Visit awaits review')
  expect(screen.getByRole('button',{name:"Bắt đầu công việc dịch vụ"}).disabled).toBe(true)
  fireEvent.click(screen.getByRole('button',{name:"Tải lại công việc trước khi bắt đầu"}))
  await vi.waitFor(()=>expect(request.mock.calls.filter(([p])=>p==='/api/service-jobs/8')).toHaveLength(2))
  expect(screen.queryByRole('button',{name:"Bắt đầu công việc dịch vụ"})).toBeNull()
  expect(request.mock.calls.filter(([,o])=>o.method==='POST')).toHaveLength(1)
})
