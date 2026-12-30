import { expect, test } from '@playwright/test'
import { assignKnownDevice, fillServiceVisit } from './incident-assignment.js'
import { postFixtureAccount } from './account-mail.js'
import { assertIncidentTestRun, signIn } from './incident-test-run.js'

const materialSerial = 'MF03-30-CAP-01'
const returnNote = 'Cố định lại đầu nối và kiểm tra vận hành lần nữa.'
const approvalNote = 'Đã đối chiếu biên bản và xác nhận của chủ nông trại.'

async function submit(page, button, path) {
  const [response] = await Promise.all([
    page.waitForResponse(r => r.request().method() === 'POST' && new URL(r.url()).pathname === path),
    page.getByRole('button', { name: button, exact: true }).click(),
  ])
  expect(response.ok(), `POST ${path} returned ${response.status()}`).toBe(true)
  return (await response.json()).data
}

async function proposeRepair(tech, jobId, priceId, quantity) {
  await tech.getByLabel('Ghi chú phương án dịch vụ').fill('Kiểm tra đầu nối và thay cáp tại chỗ.')
  await tech.getByRole('button', { name: 'Thêm linh kiện có giá' }).click()
  await tech.getByLabel('Giá niêm yết dự kiến').selectOption(String(priceId))
  await tech.getByLabel('Số lượng', { exact: true }).fill(String(quantity))
  await tech.getByLabel('Lý do tính phí hoặc bảo hành').fill('Cáp ngoài phạm vi bảo hành.')
  const [plan] = await submit(tech, 'Gửi phương án dịch vụ', '/api/operations/service-jobs/' + jobId + '/plans')
  expect(plan.totalVnd).toBe(quantity * 150000)
  return plan
}

async function capture(page, target, stage, info) {
  await target.scrollIntoViewIfNeeded()
  await expect(target).toBeInViewport()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: info.outputPath(stage + '-' + page.viewportSize().width + '.png'), animations: 'disabled' })
}

async function issueMaterial(tech, admin, jobId, product, info) {
  await tech.getByRole('link', { name: 'Phiếu vật tư', exact: true }).click()
  await tech.getByRole('link', { name: 'Lập phiếu' }).click()
  await tech.getByLabel('Lý do đề nghị').fill('Cấp cáp nguồn để sửa cảm biến tại vườn.')
  await tech.getByLabel('SKU 1').selectOption(String(product))
  await tech.getByLabel('Số lượng 1').fill('1')
  const path = '/api/service-jobs/' + jobId + '/material-requests'
  const { id } = await submit(tech, 'Gửi đề nghị', path)
  await expect(tech.getByText('Chờ duyệt số lượng', { exact: true })).toBeVisible()
  const url = tech.url()
  await admin.goto(url)
  await submit(admin, 'Duyệt giữ số lượng', path + '/' + id + '/quantity-review')
  await tech.reload()
  await tech.getByPlaceholder('Mỗi dòng một serial').fill(materialSerial)
  await submit(tech, 'Gửi danh sách serial', path + '/' + id + '/serials')
  await admin.reload()
  await submit(admin, 'Duyệt xuất serial', path + '/' + id + '/issue-review')
  const receipt = admin.getByRole('link', { name: /^Chứng từ xuất #\d+$/ })
  await receipt.click()
  await capture(admin, admin.getByText('Serial: ' + materialSerial, { exact: true }), 'issue-receipt', info)
  return { id, url }
}

async function submitReport(tech, jobId, revision) {
  const corrected = revision === 2
  const form = tech.getByRole('region', { name: 'Báo cáo dịch vụ của kỹ thuật viên' })
  await form.getByLabel('Nguyên nhân', { exact: true }).fill('Lỏng đầu nối nguồn cảm biến.')
  await form.getByLabel('Công việc đã thực hiện').fill(corrected ? 'Cố định lại đầu nối.' : 'Lắp cáp nguồn mới.')
  await form.getByLabel('Linh kiện đã sử dụng').fill('Cáp nguồn ' + materialSerial)
  await form.getByLabel('Kết quả kiểm tra').fill(corrected ? 'Kết nối và vận hành đều đạt.' : 'Cảm biến đã đạt cả hai phép kiểm tại vườn.')
  await form.getByLabel('Ghi chú', { exact: true }).fill('Đã kiểm tra tại vườn.')
  await form.getByRole('combobox', { name: /^Kết nối/ }).selectOption('true')
  await form.getByRole('combobox', { name: /^Vận hành/ }).selectOption('false')
  await expect(form.getByRole('button', { name: 'Gửi báo cáo dịch vụ' })).toBeDisabled()
  await form.getByRole('combobox', { name: /^Vận hành/ }).selectOption('true')
  await expect(form.getByRole('group', { name: 'Biên bản bàn giao dịch vụ đã ký' })).toHaveCount(0)
  const report = await submit(tech, 'Gửi báo cáo dịch vụ', '/api/service-jobs/' + jobId + '/reports')
  expect(report).toMatchObject({ revision, connectivityPassed: true, operationPassed: true, confirmedAt: null })
  return report.id
}

async function openReport(page, jobUrl, revision) {
  await page.goto(jobUrl)
  await page.getByRole('button', { name: 'Xem phiên bản báo cáo ' + revision, exact: true }).click()
  const detail = page.getByRole('region', { name: 'Chi tiết báo cáo dịch vụ' })
  await expect(detail.getByRole('heading', { name: 'Phiên bản báo cáo ' + revision })).toBeVisible()
  return detail
}

test('three roles close an electronic repair with one material issue and two report revisions', async ({ browser, page: owner, request, baseURL }, info) => {
  test.skip(process.env.E2E_SERVICE_CLOSURE_FIXTURE !== '1', 'Requires the isolated service closure fixture.')
  const origin = process.env.E2E_API_URL
  const sql = await assertIncidentTestRun(request, baseURL, origin)
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const ownerSession = await signIn(owner.context(), fixture.ownerEmail, origin, baseURL)
  const adminContext = await browser.newContext({ baseURL, viewport: { width: 1440, height: 900 } })
  const techContext = await browser.newContext({ baseURL, viewport: { width: 768, height: 900 } })
  try {
    const adminSession = await signIn(adminContext, process.env.SEED_ADMIN_EMAIL, origin, baseURL)
    async function publish(path, data) {
      const response = await request.post(origin + path, { headers: { Authorization: 'Bearer ' + adminSession.accessToken }, data })
      expect(response.ok()).toBe(true)
      return (await response.json()).data
    }
    const catalog = '/api/admin/public-components'
    const price = await publish(catalog, { title: 'Cáp nguồn MF03', body: 'Cáp cảm biến', expectedRevision: 0, replacementPriceVnd: 150000 })
    await publish(catalog + '/' + price.id + '/publish', { expectedRevision: price.revision })
    const admin = await adminContext.newPage()
    const tech = await techContext.newPage()
    for (const tab of [owner, admin, tech]) tab.setDefaultTimeout(10000)
    await owner.setViewportSize({ width: 390, height: 844 })
    const installedSerial = `SELECT s."Id", s."SensorNodeId", d."Id", d."DeviceCode"
      FROM installation_device_setups s JOIN installation_stock_serials ss ON ss."Id" = s."StockSerialId"
      JOIN inventory_devices d ON d."Id" = ss."InventoryDeviceId"
      WHERE s."StockSerialId" = ${fixture.serialId} AND s."ZoneId" = ${fixture.zoneId}
      AND s."ReleasedAt" IS NULL AND ss."ReleasedAt" IS NULL`
    const original = sql(installedSerial)
    expect(original).toMatch(/^\d+\|\d+\|\d+\|[^|\r\n]+$/)
    const [setupId, , , serial] = original.split('|')
    const product = sql(`WITH product AS (INSERT INTO inventory_device_types ("Sku","Title","Active")
      VALUES ('MF03-30-CAP','Cáp nguồn',true) RETURNING "Id"), receipt AS (
      INSERT INTO stock_imports ("ActorId","CreatedAt") VALUES (${fixture.adminId},now()) RETURNING "Id"), device AS (
      INSERT INTO inventory_devices ("ProductId","StockImportId","DeviceCode","ImportDate","Status")
      SELECT product."Id",receipt."Id",'${materialSerial}',CURRENT_DATE,'Available' FROM product,receipt)
      SELECT "Id" FROM product`)

    await owner.goto('/app/rental-contracts/electronic/' + fixture.electronicRentalId)
    await owner.getByRole('link', { name: 'Báo sự cố thiết bị thuê', exact: true }).click()
    await owner.getByLabel('Thiết bị được giao').selectOption(String(fixture.serialId))
    await owner.getByRole('combobox', { name: /^Khu vực quan sát/ }).selectOption(String(fixture.zoneId))
    await owner.getByLabel('Mô tả sự cố').fill('Cảm biến mất nguồn khi vận hành.')
    const incident = await submit(owner, 'Gửi báo cáo sự cố', '/api/device-incidents')
    expect(incident).toMatchObject({ status: 'OPEN', installedDevice: { serial, stockSerialId: fixture.serialId, rentalContractId: fixture.contractId } })
    const incidentUrl = '/app/device-incidents/' + incident.id
    await admin.goto(incidentUrl)
    const job = await assignKnownDevice(admin, incident)
    const techSession = await signIn(techContext, `incident-technician-${incident.id}@example.test`, origin, baseURL)
    expect(techSession.user.id).toBe(job.technicianId)
    const jobUrl = '/app/service-jobs/' + job.id
    const jobPath = '/api/service-jobs/' + job.id
    await tech.goto(jobUrl)
    await expect(tech.getByRole('button', { name: 'Bắt đầu công việc dịch vụ' })).toHaveCount(0)
    await capture(tech, tech.getByRole('button', { name: 'Nhận công việc' }), 'invitation', info)
    await submit(tech, 'Nhận công việc', jobPath + '/assignment-response')
    await submit(tech, 'Bắt đầu công việc dịch vụ', jobPath + '/start')
    const declinedPlan = await proposeRepair(tech, job.id, price.id, 1)
    const declinedPath = '/api/operations/service-plans/' + declinedPlan.id
    await admin.goto(jobUrl)
    await admin.getByLabel('Ghi chú duyệt phương án').fill('Đã kiểm tra đơn giá.')
    await submit(admin, 'Duyệt phương án dịch vụ', declinedPath + '/review')
    await owner.goto(jobUrl)
    await expect(owner.getByRole('button', { name: 'Từ chối báo giá' })).toBeDisabled()
    await owner.getByLabel('Ghi chú phản hồi báo giá').fill('Vui lòng kiểm tra lại số lượng cáp.')
    await submit(owner, 'Từ chối báo giá', declinedPath + '/quote-response')
    await tech.reload()
    const firstPlan = await proposeRepair(tech, job.id, price.id, 2)
    const firstPath = '/api/operations/service-plans/' + firstPlan.id
    await admin.goto(jobUrl)
    await admin.getByLabel('Ghi chú duyệt phương án').fill('Duyệt báo giá đầu tiên.')
    await submit(admin, 'Duyệt phương án dịch vụ', firstPath + '/review')
    await owner.goto(jobUrl)
    await expect(owner.getByRole('button', { name: 'Từ chối báo giá' })).toBeDisabled()
    const ownerHeaders = { Authorization: 'Bearer ' + ownerSession.accessToken }
    const currentJob = (await (await request.get(origin + jobPath, { headers: ownerHeaders })).json()).data
    const premature = await request.post(origin + firstPath + '/execute', {
      headers: { Authorization: 'Bearer ' + techSession.accessToken }, data: { expectedRevision: currentJob.revision },
    })
    expect(premature.status()).toBe(409)
    const acceptedQuote = await request.post(origin + firstPath + '/quote-response', {
      headers: ownerHeaders, data: { expectedRevision: currentJob.revision, approve: true },
    })
    expect(acceptedQuote.status()).toBe(200)
    await admin.reload()
    await admin.getByText('Yêu cầu sửa phương án', { exact: true }).click()
    await admin.getByLabel('Lý do thu hồi').fill('Cần thêm một cáp.')
    await submit(admin, 'Thu hồi để lập lại', firstPath + '/review')
    const [conflict] = await Promise.all([
      owner.waitForResponse(r => r.url().endsWith(firstPath + '/quote-response')),
      owner.getByRole('button', { name: 'Đồng ý báo giá' }).click(),
    ])
    expect(conflict.status()).toBe(409)
    await owner.getByRole('button', { name: 'Đọc lại công việc và phương án hiện tại' }).click()
    await expect(owner.getByRole('heading', { name: /Đã thu hồi/ })).toBeVisible()
    await expect(owner.getByRole('button', { name: 'Đồng ý báo giá' })).toHaveCount(0)
    await tech.reload()
    const plan = await proposeRepair(tech, job.id, price.id, 3)
    const planPath = '/api/operations/service-plans/' + plan.id
    await admin.goto(jobUrl)
    await admin.getByLabel('Ghi chú duyệt phương án').fill('Đồng ý sửa tại chỗ.')
    await submit(admin, 'Duyệt phương án dịch vụ', planPath + '/review')
    await tech.reload()
    await expect(tech.getByText('Chờ chủ hợp đồng đồng ý báo giá #' + plan.id + ' trước khi thực hiện.')).toBeVisible()
    await expect(tech.getByRole('button', { name: 'Ghi nhận thực hiện phương án' })).toHaveCount(0)
    await owner.reload()
    const quoteDecision = owner.getByRole('group', { name: /Phản hồi báo giá.*450.000/ })
    await owner.getByText('Báo giá trước #' + firstPlan.id, { exact: false }).click()
    await expect(owner.getByRole('heading', { name: /Đã thu hồi/ })).toBeVisible()
    await owner.getByText('Báo giá trước #' + firstPlan.id, { exact: false }).click()
    await capture(owner, quoteDecision.getByRole('button', { name: 'Đồng ý báo giá' }), 'revised-quote', info)
    await submit(owner, 'Đồng ý báo giá', planPath + '/quote-response')
    const material = await issueMaterial(tech, admin, job.id, product, info)
    await tech.goto(jobUrl)
    await expect(tech.getByRole('group', { name: 'Thỏa thuận dịch vụ đã ký' })).toHaveCount(0)
    await submit(tech, 'Ghi nhận thực hiện phương án', planPath + '/execute')
    const firstId = await submitReport(tech, job.id, 1)
    const first = await openReport(admin, jobUrl, 1)
    await expect(first.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toBeDisabled()
    const objection = await openReport(owner, jobUrl, 1)
    await expect(objection.getByRole('button', { name: 'Phản ánh kết quả' })).toBeDisabled()
    await objection.getByLabel('Ghi chú quyết định').fill('Cảm biến vẫn ngắt kết nối sau bàn giao.')
    const disputed = await submit(owner, 'Phản ánh kết quả', jobPath + '/dispute-operation')
    expect(disputed.status).toBe('REPORT_DISPUTED')
    const disputedReport = await openReport(admin, jobUrl, 1)
    await expect(disputedReport.getByText(/Cảm biến vẫn ngắt kết nối/)).toBeVisible()
    await disputedReport.getByLabel('Ghi chú quyết định').fill(returnNote)
    await capture(admin, disputedReport.getByRole('button', { name: 'Giao xử lý phản ánh' }), 'resolve-dispute', info)
    const returned = await submit(admin, 'Giao xử lý phản ánh', jobPath + '/resolve-dispute')
    expect(returned.status).toBe('REWORK')
    const statuses = `SELECT j.status, i.status FROM service_jobs j JOIN device_incidents i ON i.id = j.incident_id
      WHERE j.id = ${job.id} AND i.id = ${incident.id} AND i.installation_setup_id = ${setupId} AND i.electronic_rental_id = ${fixture.electronicRentalId}`
    expect(sql(statuses)).toBe('REWORK|OPEN')
    await tech.goto(jobUrl)
    await capture(tech, tech.getByRole('region', { name: 'Báo cáo dịch vụ của kỹ thuật viên' }).getByText('Công việc đã thực hiện', { exact: true }), 'correct-report', info)
    const secondId = await submitReport(tech, job.id, 2)
    expect(secondId).not.toBe(firstId)
    const awaitingOwner = await openReport(admin, jobUrl, 2)
    await expect(awaitingOwner.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toBeDisabled()
    await expect(awaitingOwner.getByText('Chờ chủ nông trại xác nhận phiên bản này.')).toBeVisible()
    const historical = await openReport(owner, jobUrl, 1)
    await expect(historical.getByText('Bản lịch sử')).toBeVisible()
    await expect(historical.getByRole('button', { name: 'Xác nhận nghiệm thu' })).toHaveCount(0)
    const latest = await openReport(owner, jobUrl, 2)
    await latest.getByLabel('Ghi chú quyết định').fill('Đã kiểm tra cảm biến tại vườn.')
    await capture(owner, latest.getByRole('button', { name: 'Xác nhận nghiệm thu' }), 'owner-confirmation', info)
    const confirmed = await submit(owner, 'Xác nhận nghiệm thu', jobPath + '/confirm-operation')
    expect(confirmed.status).toBe('OWNER_CONFIRMED')
    const finalReview = await openReport(admin, jobUrl, 2)
    await finalReview.getByLabel('Ghi chú quyết định').fill(approvalNote)
    const closed = await submit(admin, 'Phê duyệt kết quả dịch vụ', jobPath + '/approve')
    expect(closed).toMatchObject({ status: 'CLOSED', incidentId: incident.id, replacements: [] })
    expect(sql(statuses)).toBe('CLOSED|RESOLVED')
    expect(sql(installedSerial)).toBe(original)
    expect(sql(`SELECT count(*) FROM service_device_replacements WHERE job_id = ${job.id}`)).toBe('0')
    expect(sql(`SELECT id, status, owner_approved, total_vnd::integer FROM service_plans WHERE job_id = ${job.id} ORDER BY id`).split(/\r?\n/)).toEqual([`${declinedPlan.id}|REJECTED|f|150000`, `${firstPlan.id}|SUPERSEDED|t|300000`, `${plan.id}|APPLIED|t|450000`])
    expect(sql(`SELECT id, approved, coalesce(confirmed_by_user_id, 0), reviewed_by_user_id FROM service_reports
      WHERE job_id = ${job.id} ORDER BY revision`).split(/\r?\n/)).toEqual([
      `${firstId}|f|0|${fixture.adminId}`, `${secondId}|t|${ownerSession.user.id}|${fixture.adminId}`,
    ])
    expect(sql(`SELECT action FROM service_job_history WHERE job_id = ${job.id} ORDER BY id`).split(/\r?\n/)).toEqual([
      'INVITED', 'ACCEPTED', 'STARTED', 'PLAN_PROPOSED', 'PLAN_APPROVED', 'QUOTE_DECLINED',
      'PLAN_PROPOSED', 'PLAN_APPROVED', 'QUOTE_ACCEPTED', 'PLAN_WITHDRAWN',
      'PLAN_PROPOSED', 'PLAN_APPROVED', 'QUOTE_ACCEPTED', 'PLAN_EXECUTED',
      'REPORT_SUBMITTED', 'REPORT_DISPUTED', 'RETURNED', 'REPORT_SUBMITTED', 'OWNER_CONFIRMED', 'CLOSED',
    ])
    expect(sql(`SELECT r.id, r.status, d.kind FROM service_material_requests r
      LEFT JOIN service_material_dispositions d ON d.request_id = r.id WHERE r.job_id = ${job.id}`))
      .toBe(material.id + '|Issued|ReconciliationRequired')
    expect(sql(`SELECT stage FROM service_material_decisions WHERE request_id = ${material.id}
      AND approved AND reviewed_by_id = ${fixture.adminId} ORDER BY stage`).split(/\r?\n/)).toEqual(['Issue', 'Quantity'])
    const movement = sql(`SELECT m."Id" FROM service_material_serials s JOIN inventory_devices d ON d."Id" = s.inventory_device_id
      LEFT JOIN stock_movements m ON m.service_material_serial_id = s.id
      WHERE s.request_id = ${material.id} AND d."DeviceCode" = '${materialSerial}'`)
    expect(movement).toMatch(/^\d+$/)
    await admin.goto(material.url)
    await expect(admin.getByRole('link', { name: 'Chứng từ xuất #' + movement, exact: true })).toBeVisible()
    const previous = await openReport(admin, jobUrl, 1)
    await expect(previous.getByText(/Đã trả lại/)).toContainText(returnNote)
    const accepted = await openReport(admin, jobUrl, 2)
    await expect(accepted.getByText(/Đã duyệt.* · /)).toContainText(approvalNote)
    await capture(admin, accepted.getByText(/Đã duyệt.* · /), 'closed-report', info)
    await owner.goto(incidentUrl)
    const resolved = owner.getByRole('region', { name: 'Sự cố thiết bị #' + incident.id, exact: true })
    await capture(owner, resolved.locator('[data-status="RESOLVED"]'), 'resolved-incident', info)
    console.log(`Verified incident ${incident.id}, job ${job.id}, plan ${plan.id}, material request ${material.id}, movement ${movement}, reports ${firstId}/${secondId}, installed serial ${serial}.`)
  } finally {
    await Promise.all([adminContext.close(), techContext.close()])
  }
})

test('records an incomplete visit, receives a late spare and schedules a second visit on the same job', async ({ browser, page: admin, request, baseURL }, info) => {
  test.skip(process.env.E2E_SERVICE_CLOSURE_FIXTURE !== '1', 'Requires the disposable service closure fixture.')
  const origin = process.env.E2E_API_URL
  const sql = await assertIncidentTestRun(request, baseURL, origin)
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const adminSession = await signIn(admin.context(), process.env.SEED_ADMIN_EMAIL, origin, baseURL)
  const ownerContext = await browser.newContext({ baseURL, viewport: { width: 390, height: 844 } })
  const techContext = await browser.newContext({ baseURL, viewport: { width: 768, height: 900 } })
  await admin.setViewportSize({ width: 1440, height: 900 })
  try {
    const email = 'visits-tech@example.test'
    const account = await postFixtureAccount(request, origin + '/api/users', { headers: { Authorization: 'Bearer ' + adminSession.accessToken },
      data: { email, password: process.env.SEED_ADMIN_PASSWORD, fullName: 'Kỹ thuật viên chuyến bổ sung', roles: ['Technician'] } })
    expect(account.status()).toBe(201)
    const technician = await signIn(techContext, email, origin, baseURL)
    await signIn(ownerContext, fixture.ownerEmail, origin, baseURL)
    const job = Number(sql(`INSERT INTO service_jobs (rental_device_assignment_id, technician_id, type, status, scheduled_at, scheduled_end_at, created_at, revision)
      VALUES (${fixture.assignmentId}, ${technician.user.id}, 'REPAIR', 'IN_PROGRESS', now(), now()+interval '2 hours', now(), 1) RETURNING id`).split(/\r?\n/)[0])
    const product = Number(sql(`WITH p AS (INSERT INTO inventory_device_types ("Sku","Title","Active") VALUES ('VISIT-35','Spare dịch vụ',true) RETURNING "Id"),
      r AS (INSERT INTO stock_imports ("ActorId","CreatedAt") VALUES (${fixture.adminId},now()) RETURNING "Id"),
      d AS (INSERT INTO inventory_devices ("ProductId","StockImportId","DeviceCode","ImportDate","Status")
      SELECT p."Id",r."Id",'VISIT-35-A',CURRENT_DATE,'Available' FROM p,r) SELECT "Id" FROM p`))
    const jobPath = '/api/service-jobs/' + job
    const jobUrl = '/app/service-jobs/' + job
    async function post(session, path, data) {
      const reply = await request.post(origin + path, { headers: { Authorization: 'Bearer ' + session.accessToken }, data })
      expect(reply.ok(), 'Fixture API ' + path).toBe(true)
      return (await reply.json()).data
    }
    const requestPath = jobPath + '/material-requests'
    const material = await post(technician, requestPath, { requestId: 'trip-spare', reason: 'Dự phòng.', lines: [{ productId: product, quantity: 1 }] })
    const materialPath = requestPath + '/' + material.id
    await post(adminSession, materialPath + '/quantity-review', { expectedVersion: 1, approve: true })
    await post(technician, materialPath + '/serials', { expectedVersion: 1, serials: [{ productId: product, serial: 'VISIT-35-A' }] })
    const issued = await post(adminSession, materialPath + '/issue-review', { expectedVersion: 1, approve: true })
    const serial = issued.versions[0].lines[0].serials[0]
    const tech = await techContext.newPage()
    const owner = await ownerContext.newPage()
    for (const page of [tech, admin, owner]) page.setDefaultTimeout(12000)
    await tech.goto(jobUrl)
    const paused = Promise.withResolvers()
    await tech.route(url => url.pathname === jobPath + '/visits', route => paused.resolve(route), { times: 1 })
    await tech.getByRole('link', { name: 'Chuyến dịch vụ', exact: true }).click()
    const pending = await paused.promise
    await expect(tech.getByRole('main').getByRole('status').filter({ hasText: 'Đang tải dữ liệu...' })).toBeVisible()
    await pending.fulfill({ status: 503, json: { success: false, message: 'Chưa tải được lịch sử chuyến.' } })
    await tech.getByRole('button', { name: 'Thử lại' }).click()
    const progress = tech.getByRole('button', { name: 'Gửi tiến độ và bắt đầu về HQ' })
    await expect(progress).toBeDisabled()
    await tech.getByLabel('Việc đã làm và kết quả kiểm').fill('Đã kiểm đường nguồn.')
    await tech.getByLabel('Hạng mục còn lỗi').fill('Cần đúng loại cảm biến.')
    await tech.getByLabel('Lý do dừng lượt').fill('Thiếu spare cùng SKU.')
    await tech.getByLabel('Vật tư cần bổ sung').fill('Một cảm biến.')
    await tech.getByRole('button', { name: 'Thêm SKU cho chuyến sau' }).click()
    await tech.getByLabel('SKU cần cấp').selectOption(String(product))
    await tech.getByLabel('Số lượng cần cấp').fill('0')
    await expect(progress).toBeDisabled()
    await tech.getByLabel('Số lượng cần cấp').fill('1')
    await tech.getByLabel('Đề xuất quay lại').fill('2020-01-01T09:00')
    await expect(tech.getByText('Chọn giờ quay lại trong tương lai.')).toBeVisible()
    await tech.getByLabel('Đề xuất quay lại').fill('')
    await tech.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #' + job }).click()
    await tech.getByRole('button', { name: 'Tiếp tục nhập' }).click()
    await capture(tech, progress, 'service-progress', info)
    await submit(tech, 'Gửi tiến độ và bắt đầu về HQ', jobPath + '/visits/1/progress')
    const hq = tech.getByRole('button', { name: 'Xác nhận đã về HQ' })
    await expect(hq).toBeDisabled()
    await tech.getByLabel('VISIT-35-A · tình trạng').selectOption('missing')
    await expect(hq).toBeDisabled()
    await tech.getByLabel('Hiện trạng VISIT-35-A').fill('Chờ chuyến xe giao về.')
    await submit(tech, 'Xác nhận đã về HQ', jobPath + '/visits/1/return')
    await owner.goto(jobUrl + '?visit=1')
    await expect(owner.getByText('Cần đúng loại cảm biến.', { exact: true })).toBeVisible()
    await expect(owner.getByText('VISIT-35-A', { exact: false })).toHaveCount(0)
    await capture(owner, owner.getByRole('navigation', { name: 'Đường dẫn' }).getByRole('link', { name: 'Công việc #' + job }), 'owner-progress', info)
    await admin.goto(jobUrl + '?visit=1')
    await fillServiceVisit(admin, technician.user.id, new Date(Date.now() + 6 * 86400000))
    await admin.getByLabel('Ghi chú phân công').fill('Mang đúng loại cảm biến cho lượt hai.')
    const blocked = admin.waitForResponse(r => new URL(r.url()).pathname === jobPath + '/assignment' && r.request().method() === 'POST')
    await admin.getByRole('button', { name: 'Gửi lịch chuyến bổ sung' }).click()
    expect((await blocked).status()).toBe(409)
    expect(sql(`SELECT visit_number FROM service_jobs WHERE id = ${job}`)).toBe('1')
    const receive = admin.getByRole('button', { name: 'Xác nhận thực nhận' })
    await expect(receive).toBeDisabled()
    await admin.getByLabel('Tình trạng thực nhận').selectOption('good')
    await admin.getByLabel('Chứng từ và kết quả đối chiếu').fill('PN-35, đủ serial và kiểm tốt.')
    await capture(admin, receive, 'service-receipt', info)
    await submit(admin, 'Xác nhận thực nhận', jobPath + '/visits/1/items/' + serial.inventoryDeviceId + '/receive')
    await expect(admin.getByText(/Đã thực nhận.*PN-35/)).toBeVisible()
    await expect(admin.getByLabel('Ghi chú phân công')).toHaveValue('Mang đúng loại cảm biến cho lượt hai.')
    const allocation = Number(sql(`SELECT installation_allocation_id FROM rental_device_assignments WHERE id = ${fixture.assignmentId}`))
    sql(`UPDATE installation_device_allocations SET released_at = now() WHERE id = ${allocation}`)
    try {
      const outOfScope = admin.waitForResponse(r => new URL(r.url()).pathname === jobPath + '/assignment' && r.request().method() === 'POST')
      await admin.getByRole('button', { name: 'Gửi lịch chuyến bổ sung' }).click()
      const denied = await outOfScope
      expect(denied.status()).toBe(409)
      expect((await denied.json()).message).toBe('Thiết bị không còn được cấp theo hợp đồng.')
      expect(sql(`SELECT visit_number FROM service_jobs WHERE id = ${job}`)).toBe('1')
    } finally {
      sql(`UPDATE installation_device_allocations SET released_at = NULL WHERE id = ${allocation}`)
    }
    const followUp = await submit(admin, 'Gửi lịch chuyến bổ sung', jobPath + '/assignment')
    expect(followUp).toMatchObject({ id: job, visitNumber: 2, status: 'PENDING_ACCEPTANCE' })
    await admin.getByRole('link', { name: 'Lượt 2', exact: true }).click()
    await expect(admin).toHaveURL(new RegExp('visit=2$'))
    await admin.reload()
    await expect(admin.getByRole('heading', { name: 'Chuyến dịch vụ · Lượt 2' })).toBeVisible()
    await admin.getByRole('link', { name: 'Lượt 1', exact: true }).click()
    await expect(admin.getByText(/Đã thực nhận.*PN-35/)).toBeVisible()
    expect(sql(`SELECT count(*) FROM service_visit_items WHERE job_id = ${job} AND receipt_movement_id IS NOT NULL`)).toBe('1')
  } finally {
    await Promise.all([ownerContext.close(), techContext.close()])
  }
})

test('declines, releases and expires service invitations while preserving legacy starts', async ({ page: admin, browser, request, baseURL }, info) => {
  test.skip(process.env.E2E_SERVICE_CLOSURE_FIXTURE !== '1', 'Requires the isolated service closure fixture.')
  const origin = process.env.E2E_API_URL
  const sql = await assertIncidentTestRun(request, baseURL, origin)
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const adminSession = await signIn(admin.context(), process.env.SEED_ADMIN_EMAIL, origin, baseURL)
  const context = await browser.newContext({ baseURL, viewport: { width: 390, height: 900 } })
  try {
    const login = await request.post(origin + '/api/auth/login', { data: { email: fixture.ownerEmail, password: process.env.SEED_ADMIN_PASSWORD } })
    expect(login.status()).toBe(200)
    const owner = (await login.json()).data
    const post = (session, path, data) => request.post(origin + path, {
      headers: { Authorization: 'Bearer ' + session.accessToken }, data,
    })
    async function incident(description) {
      const result = await post(owner, '/api/device-incidents', {
        rentalContractId: fixture.contractId, stockSerialId: fixture.serialId, description,
      })
      expect(result.status()).toBe(201)
      return (await result.json()).data
    }
    const a = await incident('Kiểm tra lịch tiếp nhận lần đầu.')
    const b = await incident('Kiểm tra lịch sau khi nhả.')
    await admin.setViewportSize({ width: 1440, height: 900 })
    await admin.goto('/app/device-incidents/' + a.id)
    const first = await assignKnownDevice(admin, a)
    const tech = await signIn(context, `incident-technician-${a.id}@example.test`, origin, baseURL)
    const mobile = await context.newPage()
    const path = '/api/service-jobs/' + first.id
    const invite = {
      technicianId: first.technicianId, type: first.type, scheduledAt: first.scheduledAt,
      departureAt: first.departureAt, scheduledEndAt: first.scheduledEndAt, note: 'Kiểm tra lịch công tác.',
    }
    const jobB = '/api/device-incidents/' + b.id + '/jobs'
    expect((await post(adminSession, jobB, invite)).status()).toBe(409)
    expect((await post(adminSession, jobB, { ...invite, departureAt: null })).ok()).toBe(false)
    expect((await post(owner, path + '/assignment-response', { accept: true, expectedRevision: first.revision })).status()).toBe(403)
    await mobile.goto('/app/service-jobs/' + first.id)
    await expect(mobile.getByRole('button', { name: 'Từ chối công việc' })).toBeDisabled()
    await mobile.getByLabel('Lý do từ chối').fill('Không thể đi công tác ngày này.')
    await capture(mobile, mobile.getByRole('button', { name: 'Từ chối công việc' }), 'decline', info)
    const declined = await submit(mobile, 'Từ chối công việc', path + '/assignment-response')
    expect(declined.status).toBe('DECLINED')
    expect((await post(adminSession, path + '/assignment', { ...invite, expectedRevision: declined.revision })).status()).toBe(409)
    await admin.goto('/app/service-jobs/' + first.id)
    await capture(admin, admin.getByText('Không thể đi công tác ngày này.', { exact: true }), 'decline-history', info)
    const next = await post(adminSession, jobB, invite)
    expect(next.status()).toBe(201)
    const second = (await next.json()).data
    const secondPath = '/api/service-jobs/' + second.id
    expect(Date.parse(second.responseDeadlineAt) - Date.now()).toBeGreaterThan(4.9 * 3600000)
    sql(`UPDATE service_jobs SET response_deadline_at = now() WHERE id = ${second.id}`)
    expect((await post(tech, secondPath + '/assignment-response', { accept: true, expectedRevision: second.revision })).status()).toBe(409)
    await mobile.goto('/app/service-jobs/' + second.id)
    await expect(mobile.locator('[data-status="INVITATION_EXPIRED"]')).toBeVisible()
    const revision = Number(sql('SELECT revision FROM service_jobs WHERE id = ' + second.id))
    const soon = new Date(Date.now() + 60 * 60000).toISOString()
    const fresh = await post(adminSession, secondPath + '/assignment', {
      ...invite, departureAt: soon, scheduledAt: soon, scheduledEndAt: new Date(Date.parse(soon) + 3600000).toISOString(), expectedRevision: revision,
    })
    expect(fresh.status()).toBe(200)
    const renewed = (await fresh.json()).data
    expect(Date.parse(renewed.responseDeadlineAt)).toBe(Date.parse(soon))
    expect((await post(tech, secondPath + '/assignment-response', { accept: true, expectedRevision: second.revision })).status()).toBe(409)
    expect(sql(`SELECT count(*) FROM service_job_history WHERE job_id = ${second.id} AND action = 'INVITATION_EXPIRED'`)).toBe('1')
    // Simulate an assignment imported from the previous schema on another date.
    const old = sql(`INSERT INTO service_jobs (rental_device_assignment_id, technician_id, type, status, scheduled_at, scheduled_end_at, created_at, revision)
      VALUES (${fixture.assignmentId}, ${tech.user.id}, 'REPAIR', 'ASSIGNED', now()+interval '7 days', now()+interval '7 days 1 hour', now(), 1) RETURNING id`).split(/\r?\n/)[0]
    // Release the newer invitation before the legacy technician starts work today.
    expect((await post(tech, secondPath + '/assignment-response', { accept: false, reason: 'Trùng việc phát sinh.', expectedRevision: renewed.revision })).status()).toBe(200)
    await mobile.goto('/app/service-jobs/' + old)
    expect((await submit(mobile, 'Bắt đầu công việc dịch vụ', '/api/service-jobs/' + old + '/start')).status).toBe('IN_PROGRESS')
  } finally { await context.close() }
})
