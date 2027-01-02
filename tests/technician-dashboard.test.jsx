import { expect, test } from 'vitest'
import { groups, technicianWork } from '../src/features/dashboard/technicianWork'
import { ROLES } from '../src/app/config/roles'

const tech = { id: 3, roles: [ROLES.TECHNICIAN] }
const now = Date.parse('2027-01-02T17:10:00Z')
const task = { id: 17, technicianId: 3, scheduledAt: '2027-01-03T12:00:00+07:00', status: 'PENDING_ACCEPTANCE' }

test('scopes job summaries and trips to the active technician even on multi-role accounts', () => {
  const admin = { ...tech, roles: [...tech.roles, ROLES.ADMINISTRATOR] }
  for (const group of groups.slice(0, 2)) {
    expect(technicianWork(group, [task, { ...task, technicianId: 7 }], admin, now)).toHaveLength(1)
  }
  const trips = [{ id: 2 }, { id: 3, schedule: { employeeId: 7 } }, { id: 4, schedule: { employeeId: 3 } }]
  expect(technicianWork(groups[2], trips, admin, now).map(row => row.to)).toEqual(['/app/rental-retrievals/4'])
  expect(technicianWork(groups[2], trips, tech, now)).toHaveLength(2)
})

test('uses Vietnam dates, distinguishes expired invitations and retains the appointment link', () => {
  const [pending, expired, yesterday] = technicianWork(groups[0], [
    { ...task, acceptanceDeadlineAt: '2027-01-02T18:00:00Z' },
    { ...task, acceptanceDeadlineAt: '2027-01-02T17:10:00Z' },
    { ...task, scheduledAt: '2027-01-02T16:59:59Z', status: 'IN_PROGRESS' },
  ], tech, now)
  expect(pending).toMatchObject({ invitation: true, today: true, closed: false, to: '/app/installation-jobs/17' })
  expect(expired).toMatchObject({ invitation: false, today: false, closed: true })
  expect(yesterday.today).toBe(false)
  expect(pending.priority).toBeLessThan(yesterday.priority)
})

test('does not treat requested UAV times as confirmed appointments', () => {
  const request = { id: 9, operatorId: 3, desiredStartAt: task.scheduledAt, status: 'SCHEDULED', zoneId: 5 }
  const rows = technicianWork(groups[3], [request, { ...request, operatorId: 4 }], tech, now)
  expect(rows).toHaveLength(1)
  expect(rows[0]).toMatchObject({ to: '/app/uav-services?requestId=9', today: false, context: 'Khu vực #5' })
})

test('keeps approved retrieval reports open until the trip is complete', () => {
  const rows = technicianWork(groups[2], ['Approved', 'Completed', 'Cancelled'].map(status => ({ status })), tech, now)
  expect(rows.map(row => row.closed)).toEqual([false, true, true])
  const [repair] = technicianWork(groups[1], [{ ...task, type: 'REPAIR', deviceCode: 'GW-21' }], tech, now)
  expect(repair).toMatchObject({ title: 'Sửa chữa #17', context: 'GW-21', to: '/app/service-jobs/17' })
})
