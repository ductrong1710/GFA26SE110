import { completeFixtureAccount } from './account-mail.js'
import { execFileSync } from 'node:child_process'
import { expect, test as base } from '@playwright/test'

const test = base.extend({
  openAs: async ({ browser, baseURL }, provideFixture) => {
    const contexts = []
    try {
      await provideFixture(async (account, path) => {
        const context = await browser.newContext({ baseURL })
        contexts.push(context)
        const page = await context.newPage()
        await page.addInitScript(session => localStorage.setItem('smartfarm.api.session', JSON.stringify(session)), account)
        await page.goto(path)
        return page
      })
    } finally {
      await Promise.all(contexts.map(context => context.close()))
    }
  },
})

const api = process.env.E2E_API_URL
const connection = /^Host=127\.0\.0\.1;Port=(\d+);Database=postgres;Username=auth_test;Password=([\w+/=]+);Include Error Detail=false$/
  .exec(process.env.TEST_POSTGRES_CONNECTION ?? '')
const psql = process.env.TEST_POSTGRES_PSQL
const hour = 3_600_000

test.skip(api !== 'http://127.0.0.1:5189' || !connection || !psql, 'Requires the disposable PostgreSQL browser harness.')
test.use({ actionTimeout: 12000 })

function sql(statement) {
  return execFileSync(psql, ['-XAtq', '-v', 'ON_ERROR_STOP=1', '-h', '127.0.0.1',
    '-p', connection[1], '-U', 'auth_test', '-d', 'postgres'], {
    input: statement, encoding: 'utf8', env: { ...process.env, PGPASSWORD: connection[2] },
  }).trim()
}

async function setup(request, code, finishReturn = false, pending = false) {
  async function call(path, account, data, status) {
    const response = await request.fetch(api + '/api' + path, {
      method: data === undefined ? 'GET' : 'POST', data,
      headers: account ? { Authorization: 'Bearer ' + account.accessToken } : {},
    })
    if (status) {
      expect(response.status(), await response.text()).toBe(status)
      return
    }
    expect(response.ok(), await response.text()).toBe(true)
    if (response.status() !== 204) return (await response.json()).data
  }
  const login = (email, password) => call('/auth/login', null, { email, password })
  // The disposable cluster applies the sample administrator migration.
  const admin = await login(process.env.SEED_ADMIN_EMAIL, process.env.SEED_ADMIN_PASSWORD)
  async function engineer(label, administrator = false) {
    const email = `${code}-${label}-${Date.now()}@example.test`
    const password = 'Affected-visit-fixture-321!'
    await call('/users', admin, { email, fullName: `${code} ${label}`, roles: ['FarmEngineer'] })
    await completeFixtureAccount(email, password)
    if (administrator) {
      // Seed the second administrator in this disposable cluster only, before login.
      sql(`UPDATE user_roles SET role_id=(SELECT role_id FROM user_roles WHERE user_id=${admin.user.id} LIMIT 1)
        WHERE user_id=(SELECT id FROM users WHERE email='${email}');`)
    }
    return login(email, password)
  }
  async function lead(owner) {
    const { id } = await call('/consultations', null, {
      customerName: code + ' lịch công tác', phone: '0901234567', email: 'farm@example.test',
      farmLocation: 'Cần Thơ', farmArea: 1, cropType: 'Xoài', serviceNeed: 'Giám sát',
      content: 'Kiểm thử lịch công tác', preferredChannel: 'ON_SITE',
    })
    const path = '/consultations/' + id
    await call(path + '/assign', admin, { engineerId: owner.user.id })
    const { assignment } = await call(path, owner)
    await call(path + '/assignment-response', owner, { assignmentId: assignment.id, accept: true })
    return { id, path, visit: path + '/site-visit', url: '/app' + path }
  }
  const original = await engineer('original')
  const replacement = await engineer('replacement')
  const target = await lead(original)
  const source = await lead(original)
  const now = Date.now()
  const appointment = new Date(now + 3 * hour).toISOString()
  const date = offset => new Date(now + offset * hour).toISOString()
  // Seed the trips and the existing receipt. The real worker must detect the impact.
  // Timestamps span the current Vietnam day even when the test starts near midnight.
  function trip(row, owner, proposedAt, workStart, end, departure = null, amount = 0) {
    const time = value => value ? `'${value}'` : 'NULL'
    return `
      UPDATE consultations SET channel = 'ON_SITE' WHERE id = ${row.id};
      INSERT INTO site_visit_proposals
        ("ConsultationId", "Revision", "Channel", "ProposedAt", "WorkStartAt", expected_return_at,
         "AmountVnd", "PricingMethod", "DrivingDurationSeconds", "CreatedBy", "CreatedAt", "ReviewStatus",
         "ScheduledAt", work_status, departed_at, survey_duration_minutes, return_duration_seconds)
      VALUES (${row.id}, 1, 'ON_SITE', ${time(proposedAt)}, ${time(workStart)}, ${time(end)},
        ${amount}, 'MANUAL', 1800, ${owner.user.id}, now() - interval '3 days', 'APPROVED',
        now() - interval '2 days', '${departure ? 'TRAVELING' : 'WAITING_DEPARTURE'}', ${time(departure)}, 30, 1800);`
  }
  sql(`BEGIN;
    ${trip(target, original, appointment, date(-1), date(4), null, 100000)}
    ${pending ? `UPDATE site_visit_proposals SET "ReviewStatus" = 'PENDING', "ScheduledAt" = NULL,
      work_status = NULL WHERE "ConsultationId" = ${target.id};` : ''}
    ${trip(source, original, date(-26), date(-27), date(-25), date(-26))}
    ${finishReturn ? `
      UPDATE site_visit_proposals SET work_status = 'RETURNING', return_started_at = now() - interval '2 hours'
      WHERE "ConsultationId" = ${source.id};
    ` : ''}
    INSERT INTO site_visit_payments ("ProposalId", "PaidAmountVnd", "PaidAt", "Reference", "VerifiedAt")
      SELECT "Id", 100000, now() - interval '2 days', '${code}-paid', now() - interval '2 days'
      FROM site_visit_proposals WHERE "ConsultationId" = ${target.id};
    COMMIT;`)
  if (finishReturn) await call(source.visit + '/finish-return', original, { expectedRevision: 1 })
  const current = async () => (await call(target.visit, admin)).current
  const notified = async (account, subject) => {
    await expect.poll(async () => (await call('/notifications?pageSize=50', account))
      .some(note => note.subject === subject && (note.message.includes(`#${target.id}:`) ||
        note.message.startsWith(`survey #${target.id} · `)))).toBe(true)
  }
  expect((await call(target.visit, admin)).payOsEnabled).toBe(false)
  await expect.poll(async () => Boolean((await current()).affectedAt), { timeout: 75000 }).toBe(true)
  await notified(admin, 'Lịch công tác bị ảnh hưởng')
  const receipt = (await current()).payment
  expect(receipt).toMatchObject({ reference: code + '-paid', paidAmountVnd: 100000 })
  const paymentRows = () => sql(`
    SELECT (SELECT count(*) FROM site_visit_payments r WHERE r."ProposalId" IN
      (SELECT "Id" FROM site_visit_proposals WHERE "ConsultationId" = ${target.id})),
      (SELECT count(*) FROM payos_transactions t WHERE t."ProposalId" IN
      (SELECT "Id" FROM site_visit_proposals WHERE "ConsultationId" = ${target.id}));
  `)
  return { call, admin, original, replacement, target, current, notified, receipt, appointment, paymentRows, engineer, lead, trip, date }
}

async function expectReassignmentUnavailable(page) {
  await page.bringToFront()
  await page.getByRole('button', { name: 'Tổng quan hồ sơ', exact: true }).click({ timeout: 45000 })
  await expect(page.getByRole('button', { name: /^Phân công(?: lại)?(?: AE)?$/, disabled: false })).toHaveCount(0)
}

async function requestReschedule(openAs, fixture) {
  const { admin, original, replacement, target, call, current, notified } = fixture
  const adminPage = await openAs(admin, target.url + '?section=visit')
  const changeEngineer = { engineerId: replacement.user.id, expectedEngineerId: original.user.id }
  await expect(adminPage.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toBeVisible()
  await expectReassignmentUnavailable(adminPage)
  await adminPage.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
  await call(target.path + '/assign', admin, changeEngineer, 409)
  await call(target.visit + '/proposals', admin, { expectedRevision: 1, proposedAt: fixture.date(72) }, 403)
  await adminPage.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' }).click()
  await expect.poll(async () => (await current()).reviewStatus).toBe('RESCHEDULE_REQUESTED')
  await expect(adminPage.getByText('Chờ kỹ sư đề xuất lịch mới.', { exact: true })).toBeVisible()
  await expect(adminPage.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toHaveCount(0)
  await call(target.visit + '/review', admin, { expectedRevision: 1, decision: 'REQUEST_RESCHEDULE' }, 409)
  await call(target.path + '/assign', admin, changeEngineer, 409)
  await call(target.path + '/assignment-candidates', admin, undefined, 409)
  await notified(original, 'Yêu cầu hẹn lại lịch tư vấn tại vườn')
  const engineerPage = await openAs(original, target.url + '?section=visit')
  return { adminPage, engineerPage, changeEngineer }
}

test('BE03 · legacy unverified receipt engineer proposes a new appointment after customer agreement', async ({ openAs, request }) => {
  const f = await setup(request, 'BE03')
  const { adminPage, engineerPage } = await requestReschedule(openAs, f)
  const proposal = engineerPage.getByRole('button', { name: 'Gửi giờ hẹn mới để duyệt' })
  const dateField = engineerPage.getByLabel(/Ngày giờ tư vấn tại vườn dự kiến/)
  const vnt = utc => new Date(Date.parse(utc) + 7 * hour).toISOString().slice(0, 16)
  const conflict = await f.lead(f.original)
  sql(f.trip(conflict, f.original, f.date(72), f.date(71), f.date(73)))
  await dateField.fill(vnt(f.date(72)))
  await engineerPage.getByLabel('Thời gian chuẩn bị và dự phòng (giờ)').fill('1')
  await engineerPage.getByLabel('Số phút', { exact: true }).fill('30')
  const conflicting = engineerPage.waitForResponse(r => r.url().endsWith(f.target.visit + '/proposals'))
  await proposal.click()
  const conflictResponse = await conflicting
  expect(conflictResponse.status(), await conflictResponse.text()).toBe(409)
  expect(await f.current()).toMatchObject({ revision: 1, reviewStatus: 'RESCHEDULE_REQUESTED' })
  const newTime = vnt(f.date(120))
  await dateField.fill(newTime)
  await proposal.click()
  await expect.poll(async () => (await f.current()).reviewStatus).toBe('PENDING')
  expect(await f.current()).toMatchObject({ revision: 2, scheduledAt: null, paymentStatus: 'CONFIRMED' })
  // An unapproved proposal must not replace the appointment by itself.
  await f.call(f.target.visit + '/schedule', f.admin, { expectedRevision: 2 }, 409)
  await adminPage.reload()
  await adminPage.getByRole('button', { name: 'Duyệt báo giá' }).click()
  await expect.poll(async () => (await f.current()).reviewStatus).toBe('APPROVED')
  await expect(adminPage.getByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toHaveCount(0)
  await expect.poll(async () => Boolean((await f.current()).scheduledAt)).toBe(true)
  await f.notified(f.original, 'Đã chốt lịch tư vấn tại vườn')
  for (const width of [1440, 390]) {
    await adminPage.setViewportSize({ width, height: 900 })
    const notice = adminPage.getByText('Hệ thống đã chốt lịch khảo sát và thông báo cho kỹ sư.')
    await expect(notice).toBeVisible()
    await notice.scrollIntoViewIfNeeded()
    await expect(notice).toBeInViewport()
    await expect(adminPage.getByRole('button', { name: 'Chốt lịch và thông báo kỹ sư' })).toHaveCount(0)
    await adminPage.screenshot({ path: '.local/b031-scheduled-' + width + '.png', animations: 'disabled' })
  }
  expect(new Date((await f.current()).proposedAt).toISOString()).toBe(new Date(newTime + '+07:00').toISOString())
  expect((await f.current()).payment).toMatchObject({ reference: f.receipt.reference, paidAmountVnd: 100000 })
  expect(f.paymentRows()).toBe('1|0')
})

async function verifiedVisit(request, code) {
  const f = await setup(request, code, true)
  sql(`BEGIN;
    UPDATE site_visit_proposals SET "ReviewedAt"=now()-interval '2 days',"ReviewedBy"=${f.admin.user.id},
      "PreparationDurationSeconds"=12600 WHERE "ConsultationId"=${f.target.id};
    UPDATE site_visit_payments SET "Source"='MANUAL',"VerifiedBy"=${f.admin.user.id}
      WHERE "ProposalId" IN (SELECT "Id" FROM site_visit_proposals WHERE "ConsultationId"=${f.target.id});
    COMMIT;`)
  f.receipt = (await f.current()).payment
  f.schedule = '/mf01/schedules/survey/' + f.target.id
  f.change = { expectedRevision: 1, expectedEventId: 0, outcome: 'AGREED', appointmentAt: f.date(72) }
  f.assign = { engineerId: f.replacement.user.id, expectedEngineerId: f.original.user.id,
    expectedScheduleRevision: 1, expectedEventId: 0, replacementPreparationMinutes: 30, replacementReason: 'Đã kiểm tra thời gian' }
  expect(await f.call(f.schedule, f.admin)).toMatchObject({ scheduleCondition: 'AFFECTED', canReassign: true })
  expect(await f.call(f.schedule, f.original)).toMatchObject({ canDepart: false, canReschedule: true })
  return f
}

test('Admin can reassign before contact and revoke old access', async ({ request }) => {
  const f = await verifiedVisit(request, 'early')
  await f.call(f.target.path + '/assign', f.admin, f.assign)
  await f.call(f.schedule + '/confirm', f.original, f.change, 403)
  expect((await f.current()).payment).toEqual(f.receipt)
  expect(f.paymentRows()).toBe('1|0')
})

test('Confirmed replacement requires a verified payment', async ({ request }) => {
  const f = await verifiedVisit(request, 'invalid')
  sql(`UPDATE site_visit_payments SET "Source"='PAYOS',"VerifiedBy"=NULL
    WHERE "ProposalId" IN (SELECT "Id" FROM site_visit_proposals WHERE "ConsultationId"=${f.target.id});`)
  await f.call(f.target.path + '/assign', f.admin, f.assign, 409)
  await f.call(f.schedule + '/confirm', f.original, f.change, 409)
  expect(f.paymentRows()).toBe('1|0')
})

test('Engineer confirms without approval and reuses the original payment', async ({ request }) => {
  const f = await verifiedVisit(request, 'agree')
  await f.call(f.schedule + '/preview', f.original, f.change)
  await f.call(f.schedule + '/confirm', f.original, f.change)
  await f.call(f.target.path + '/assign', f.admin, f.assign, 409)
  expect(await f.current()).toMatchObject({ revision: 2, reviewStatus: 'APPROVED', paymentStatus: 'CONFIRMED' })
  expect((await f.current()).payment.reference).toBe(f.receipt.reference)
  expect(f.paymentRows()).toBe('1|0')
})

for (const competingAdmin of [true, false]) {
  test(competingAdmin ? 'Two admins cannot reassign twice' : 'Assignment races employee confirmation', async ({ request }) => {
    const f = await verifiedVisit(request, competingAdmin ? 'admins' : 'race')
    const second = competingAdmin ? await f.engineer('alternate') : null
    const other = competingAdmin ? await f.engineer('reviewer', true) : null
    if (other) {
      expect(other.user.id).not.toBe(f.admin.user.id)
      expect(other.user.roles).toContain('FarmAdministrator')
    }
    const submit = (path, actor, data) => request.post(api + '/api' + path, {
      headers: { Authorization: 'Bearer ' + actor.accessToken }, data,
    })
    const replies = await Promise.all([submit(f.target.path + '/assign', f.admin, f.assign),
      competingAdmin ? submit(f.target.path + '/assign', other, { ...f.assign, engineerId: second.user.id })
        : submit(f.schedule + '/confirm', f.original, f.change)])
    expect(replies.filter(r => r.ok())).toHaveLength(1)
    expect(replies.filter(r => [403, 409].includes(r.status()))).toHaveLength(1)
    expect(f.paymentRows()).toBe('1|0')
  })
}

test('Employee refusal preserves the booking and alerts the administrator', async ({ request }) => {
  const f = await verifiedVisit(request, 'decline')
  const note = 'Khách chỉ có mặt ở vườn vào giờ đã chốt'
  await f.call(f.schedule + '/confirm', f.original, { expectedRevision: 1, expectedEventId: 0, outcome: 'DECLINED', note })
  expect(await f.call(f.schedule, f.admin)).toMatchObject({ requiresScheduleAction: true, nextActor: 'ADMIN' })
  expect(await f.call(f.schedule + '/history', f.admin)).toContainEqual(expect.objectContaining({
    action: 'DECLINED', note, actorId: f.original.user.id }))
  expect(new Date((await f.current()).proposedAt).toISOString()).toBe(f.appointment)
  expect(f.paymentRows()).toBe('1|0')
})

test('BE13 · replacement checks time, workload, expiry and custody of the receipt', async ({ openAs, request }) => {
  const f = await verifiedVisit(request, 'BE13')
  const changeEngineer = f.assign
  await f.call(f.target.path + '/assign', f.admin, { ...changeEngineer, replacementPreparationMinutes: 210 }, 409)

  const busy = await f.engineer('busy')
  const conflict = await f.lead(busy)
  sql(f.trip(conflict, busy, f.appointment, f.date(-1), f.date(4)))
  await f.call(f.target.path + '/assign', f.admin, { ...changeEngineer, engineerId: busy.user.id }, 409)
  const full = await f.engineer('full')
  for (let index = 0; index < 10; index++) await f.lead(full)
  const candidates = await f.call(f.target.path + '/assignment-candidates', f.admin)
  expect(candidates.find(candidate => candidate.id === full.user.id)).toMatchObject({ canAssign: false, openCount: 10 })
  await f.call(f.target.path + '/assign', f.admin, { ...changeEngineer, engineerId: full.user.id }, 409)

  const late = await f.engineer('late')
  const readLead = () => f.call(f.target.path, f.admin)
  await f.call(f.target.path + '/assign', f.admin, { ...changeEngineer, engineerId: late.user.id })
  const lateAssignment = (await readLead()).assignment
  sql(`UPDATE consultation_history SET created_at = now() - interval '5 hours 1 minute'
    WHERE consultation_id = ${f.target.id} AND id = ${lateAssignment.id} AND action = 'REASSIGNED';`)
  await f.call(f.target.path + '/assignment-response', late, { assignmentId: lateAssignment.id, accept: true }, 409)
  expect(await readLead()).toMatchObject({ status: 'NEEDS_REASSIGNMENT', engineerId: null })

  const latest = await f.call(f.schedule, f.admin)
  await f.call(f.target.path + '/assign', f.admin, { ...changeEngineer, expectedEngineerId: null,
    expectedEventId: latest.eventId })
  await expect.poll(async () => (await readLead()).status).toBe('PENDING_ACCEPTANCE')
  const { assignment, engineerId } = await readLead()
  expect(engineerId).toBe(f.replacement.user.id)
  expect(Date.parse(assignment.responseDeadline) - Date.parse(assignment.assignedAt)).toBe(5 * hour)
  const replacementPage = await openAs(f.replacement, f.target.url)
  await replacementPage.getByRole('button', { name: 'Chấp nhận', exact: true }).click()
  await expect.poll(async () => (await readLead()).status).toBe('IN_PROGRESS')
  const visit = await f.current()
  expect(new Date(visit.proposedAt).toISOString()).toBe(f.appointment)
  expect(visit).toMatchObject({ revision: 1, reviewStatus: 'APPROVED', affectedAt: null, paymentStatus: 'CONFIRMED' })
  expect(visit.payment).toEqual(f.receipt)
  expect(f.paymentRows()).toBe('1|0')
})

test('FIX01–03, FIX09 · blocks unverified receipt and preserves data', async ({ openAs, request }) => {
  const f = await setup(request, 'BE13-pending', true)
  const { adminPage, engineerPage, changeEngineer } = await requestReschedule(openAs, f)
  const reason = 'Khách chỉ có mặt ở vườn vào giờ đã chốt'
  await engineerPage.getByRole('button', { name: 'Báo khách không đồng ý hẹn lại' }).click()
  const dialog = engineerPage.getByRole('dialog')
  await expect(dialog.getByRole('button', { name: 'Xác nhận', exact: true })).toBeDisabled()
  await dialog.getByLabel('Kết quả liên hệ').fill(reason)
  await dialog.getByRole('button', { name: 'Xác nhận', exact: true }).click()
  await f.notified(f.admin, 'Khách hàng không đồng ý hẹn lại')
  expect((await f.call(f.target.path, f.admin)).history).toContainEqual(expect.objectContaining({
    action: 'FOLLOW_UP', contactResult: 'AFFECTED_RESCHEDULE_DECLINED', notes: reason, userId: f.original.user.id }))

  const snapshot = () => sql(`
    WITH proposals AS (SELECT * FROM site_visit_proposals WHERE "ConsultationId" = ${f.target.id})
    SELECT json_build_array(
      (SELECT row_to_json(c) FROM consultations c WHERE id = ${f.target.id}),
      (SELECT json_agg(h ORDER BY h.id) FROM consultation_history h WHERE h.consultation_id = ${f.target.id}),
      (SELECT json_agg(p ORDER BY p."Id") FROM proposals p),
      (SELECT json_agg(r ORDER BY r."ProposalId") FROM site_visit_payments r WHERE r."ProposalId" IN (SELECT "Id" FROM proposals)),
      (SELECT json_agg(t ORDER BY t."Id") FROM payos_transactions t WHERE t."ProposalId" IN (SELECT "Id" FROM proposals))
    );`)
  async function assertBlocked() {
    const before = snapshot()
    expect((await f.call(f.target.path, f.admin)).canAssignNormally).toBe(false)
    await f.call(f.target.path + '/assignment-candidates', f.admin, undefined, 409)
    await f.call(f.target.path + '/assign', f.admin, changeEngineer, 409)
    expect(snapshot()).toBe(before)
  }
  // A previous incident's refusal predates the current affected timestamp.
  sql(`INSERT INTO consultation_history (consultation_id, user_id, action, status, notes, contact_result, created_at)
    SELECT ${f.target.id}, ${f.original.user.id}, 'FOLLOW_UP', 'IN_PROGRESS', 'Kết quả lần trước',
      'AFFECTED_RESCHEDULE_DECLINED', affected_at - interval '1 day'
    FROM site_visit_proposals WHERE "ConsultationId" = ${f.target.id};`)
  await assertBlocked()
  await f.call(f.target.visit + '/proposals', f.original, {
    expectedRevision: 1, expectedProcessingVersion: 0, proposedAt: f.date(72), preparationHours: 1, surveyDurationMinutes: 30,
  })
  expect(await f.current()).toMatchObject({ revision: 2, reviewStatus: 'PENDING', scheduledAt: null })
  await assertBlocked()
  await adminPage.reload()
  await expect(adminPage.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toHaveCount(0)
  const approve = adminPage.getByRole('button', { name: 'Duyệt báo giá' })
  await expect(approve).toBeVisible()
  await expectReassignmentUnavailable(adminPage)
  await adminPage.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
  await approve.click()
  await expect.poll(async () => (await f.current()).reviewStatus).toBe('APPROVED')
  expect((await f.current()).scheduledAt).toBeTruthy()
  await assertBlocked()
  await expectReassignmentUnavailable(adminPage)
})

test('FIX05, FIX07, FIX08 · reschedules affected pending visits and retains ordinary reassignment', async ({ openAs, request }) => {
  const f = await setup(request, 'FIX05', true, true)
  expect((await f.current()).reviewStatus).toBe('PENDING')
  await requestReschedule(openAs, f)
  const ordinary = await f.lead(f.original)
  const adminPage = await openAs(f.admin, ordinary.url)
  await adminPage.getByRole('button', { name: 'Phân công lại AE', exact: true }).click()
  const assignmentDialog = adminPage.getByRole('dialog', { name: 'Phân công kỹ sư nông nghiệp', exact: true })
  await expect(assignmentDialog.getByRole('radio', { name: /FIX05 replacement/ })).toBeEnabled()
  await assignmentDialog.getByRole('button', { name: 'Hủy', exact: true }).click()
  await adminPage.getByRole('button', { name: 'Lịch khảo sát', exact: true }).click()
  await expect(adminPage.getByRole('button', { name: 'Yêu cầu kỹ sư hẹn lại' })).toHaveCount(0)
  await f.call(ordinary.path + '/assign', f.admin, {
    engineerId: f.replacement.user.id, expectedEngineerId: f.original.user.id,
  })
})

async function capture(page, role, anchor) {
  for (const width of [1440, 768, 390]) {
    await page.setViewportSize({ width, height: 940 })
    await anchor.scrollIntoViewIfNeeded()
    await expect(anchor).toBeInViewport()
    await page.screenshot({ path: '.local/rs23-' + role + '-' + width + '.png', animations: 'disabled' })
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1)).toBe(true)
  }
}

test('Admin opens the action queue and reassigns an affected paid survey through its detail page', async ({ openAs, request }) => {
  const f = await verifiedVisit(request, 'dispatch')
  const page = await openAs(f.admin, '/app/consultations')
  await page.getByRole('tab', { name: /Cần xử lý lịch/ }).click()
  await expect(page.getByLabel('Tình trạng lịch', { exact: true })).toHaveCount(0)
  const row = page.locator('.mf-queue article').filter({ hasText: 'Khảo sát #' + f.target.id })
  await expect(row.getByText('Chi tiết')).toBeVisible()
  await expect(row.getByText('Phân công lại')).toHaveCount(0)
  await capture(page, 'admin', page.locator('.mf-queue article').first())
  await row.getByText('Chi tiết').click()
  await expect(page).toHaveURL(new RegExp('/consultations/' + f.target.id + '$'))
  await page.getByRole('button', { name: 'Phân công lại', exact: true }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByRole('radio', { name: /dispatch replacement/ }).check()
  await dialog.getByLabel('Chuẩn bị của người mới (phút)').fill('30')
  await dialog.getByLabel('Lý do phân công lại').fill('Đã kiểm tra thời gian')
  await capture(page, 'admin-assign', dialog)
  await dialog.getByRole('button', { name: 'Phân công', exact: true }).click()
  await expect.poll(async () => (await f.call(f.target.path, f.admin)).engineerId).toBe(f.replacement.user.id)
  expect(f.paymentRows()).toBe('1|0')
})

test('Engineer previews, confirms and declines a second change without losing the receipt', async ({ openAs, request }) => {
  const f = await verifiedVisit(request, 'survey-ui')
  const page = await openAs(f.original, f.target.url + '?section=survey')
  const panel = page.getByRole('region', { name: 'Điều phối lịch hẹn' })
  await expect(panel.getByText('Lịch bị ảnh hưởng', { exact: false })).toBeVisible()
  await capture(page, 'ae', panel)
  const dialog = page.getByRole('dialog')
  await panel.getByText('Hẹn lại lịch', { exact: true }).click()
  await expect(dialog.getByText('Xem trước lịch')).toBeDisabled()
  await dialog.getByLabel('Ngày giờ hẹn mới').fill(new Date(Date.parse(f.date(72)) + 7 * hour).toISOString().slice(0,16))
  await dialog.getByText('Xem trước lịch').click()
  await expect(dialog.getByText('Xác nhận lịch mới')).toBeVisible()
  await capture(page, 'ae-preview', dialog)
  expect((await f.current()).revision).toBe(1)
  await dialog.getByText('Xác nhận lịch mới').click()
  await expect(panel.getByText(/Đã chốt lịch mới/)).toBeVisible()
  await capture(page, 'confirmed', panel)
  await panel.getByText('Hẹn lại lịch', { exact: true }).click()
  await dialog.getByLabel('Kết quả liên hệ').selectOption('DECLINED')
  await expect(dialog.getByText('Ghi nhận từ chối')).toBeDisabled()
  await dialog.getByLabel('Lý do khách từ chối').fill('Khách muốn giữ nguyên lịch mới')
  await capture(page, 'declined', dialog)
  await dialog.getByText('Ghi nhận từ chối').click()
  await panel.getByText('Lịch sử hẹn và phân công').click()
  await expect(panel.getByText('Khách muốn giữ nguyên lịch mới')).toBeVisible()
  await capture(page, 'history', panel)
  expect((await f.current()).payment.reference).toBe(f.receipt.reference)
  expect(f.paymentRows()).toBe('1|0')
})

test('Two engineer tabs confirm the same preview only once and reload after conflict', async ({ openAs, request }) => {
  const f = await verifiedVisit(request, 'two-tabs')
  const first = await openAs(f.original, f.target.url)
  const second = await first.context().newPage()
  await second.goto(f.target.url)
  const endpoint = '/api' + f.schedule + '/confirm'
  const writes = []
  for (const page of [first, second]) {
    page.on('request', req => { if (req.url().endsWith(endpoint)) writes.push(req.postDataJSON()) })
    await page.getByRole('button', { name: 'Hẹn lại lịch', exact: true }).click()
    const dialog = page.getByRole('dialog')
    await dialog.getByLabel('Ngày giờ hẹn mới').fill(new Date(Date.parse(f.date(72)) + 7 * hour).toISOString().slice(0, 16))
    await dialog.getByText('Xem trước lịch').click()
    await expect(dialog.getByText('Xác nhận lịch mới')).toBeEnabled()
  }
  // Hold one real request until the other tab commits the same revision.
  let release
  const gate = new Promise(resolve => { release = resolve })
  await second.route('**' + endpoint, async route => { await gate; await route.continue() }, { times: 1 })
  const pending = second.waitForRequest(req => req.url().endsWith(endpoint))
  const conflict = second.waitForResponse(res => res.url().endsWith(endpoint))
  await second.getByText('Xác nhận lịch mới', { exact: true }).click()
  try {
    await pending
    const saved = first.waitForResponse(res => res.url().endsWith(endpoint))
    await first.getByText('Xác nhận lịch mới', { exact: true }).click()
    expect((await saved).ok()).toBe(true)
  } finally { release() }
  expect((await conflict).status()).toBe(409)
  await expect(second.getByText(/Lịch hoặc phân công đã thay đổi/).first()).toBeVisible()
  for (const width of [1440, 390]) {
    await second.setViewportSize({ width, height: 940 })
    await second.screenshot({ path: '.local/rs23-conflict-' + width + '.png' })
  }
  await expect(second.getByText(/Đã chốt lịch mới/).first()).toBeVisible()
  expect(writes).toHaveLength(2)
  expect(writes[0]).toEqual(writes[1])
  expect((await f.current()).revision).toBe(2)
  expect(f.paymentRows()).toBe('1|0')
  await second.close()
})
