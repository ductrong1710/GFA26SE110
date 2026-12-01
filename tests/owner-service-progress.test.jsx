import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router-dom'
import { afterEach, expect, test, vi } from 'vitest'
import ServiceJobsPage from '../src/pages/app/ServiceJobsPage'
import { api } from '../src/services/api'
import { PERMISSIONS as P } from '../src/config/permissions'
vi.mock('../src/context/AuthContext',()=>({useAuth:()=>({user:{id:9},can:p=>[P.SERVICE_JOBS_VIEW,P.SERVICE_JOBS_CONFIRM].includes(p)})}))
afterEach(()=>{cleanup();vi.restoreAllMocks()})
test('Owner follows unassigned job and approved return schedule without Admin actions',async()=>{
  const job={id:8,status:'UNASSIGNED',revision:1,history:[],assignments:[],images:[],technicianId:null}
  let current=job
  const request=vi.spyOn(api,'request').mockImplementation(async p=>{
    if(p==='/api/service-jobs/8')return current
    if(p.endsWith('/plans'))return []
    if(p.endsWith('/reschedule-requests'))return [{id:3,status:'APPROVED',reason:'Replacement parts',reviewNote:'Agreed date',scheduledAt:'2027-01-01T03:00:00Z',scheduledEndAt:'2027-01-01T05:00:00Z',evidenceJson:'[]'}]
    return {items:[],pagination:{totalItems:0}}
  })
  render(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /></MemoryRouter>)
  await screen.findByText("Chờ quản trị viên phân công kỹ thuật viên.")
  expect(screen.getByText("Chưa phân công kỹ thuật viên")).toBeTruthy()
  await screen.findByRole('heading',{name:"Lịch đã duyệt"})
  expect(screen.queryByRole('button',{name:"Duyệt lịch quay lại"})).toBeNull()
  expect(screen.queryByRole('button',{name:"Lưu phân công"})).toBeNull()
  expect(screen.queryByRole('button',{name:"Bắt đầu công việc dịch vụ"})).toBeNull()
  current={...job,status:'OWNER_CONFIRMED',revision:2}
  fireEvent.click(screen.getByRole('button',{name:"Cập nhật tiến độ dịch vụ"}))
  await screen.findByText("Chủ nông trại đã xác nhận. Chờ quản trị viên phê duyệt cuối.")
  expect(request.mock.calls.filter(([,o])=>o?.method==='POST')).toHaveLength(0)
})
test('outside-scope job error exposes no progress or decision controls',async()=>{
  vi.spyOn(api,'request').mockImplementation(async p=>{if(p==='/api/service-jobs/8')throw Object.assign(new Error('Outside farm scope'),{status:403});return {items:[],pagination:{totalItems:0}}})
  render(<MemoryRouter initialEntries={['/app/service-jobs?jobId=8']}><ServiceJobsPage /></MemoryRouter>)
  await screen.findByText('Outside farm scope')
  expect(screen.queryByRole('region',{name:"Tiến độ dịch vụ của chủ nông trại"})).toBeNull()
  expect(screen.queryByRole('button',{name:"Xác nhận nghiệm thu"})).toBeNull()
})
