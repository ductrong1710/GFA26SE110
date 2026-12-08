import { expect, test } from '@playwright/test'
import { assignKnownDevice } from './incident-assignment.js'
import { assertIncidentTestRun, photo, signIn } from './incident-test-run.js'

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

async function attachPaper(page, label) {
  const group = page.getByRole('group', { name: label, exact: true })
  await group.getByLabel('Thêm ảnh minh chứng').setInputFiles(photo)
  await expect(group.getByAltText('Ảnh minh chứng 1')).toBeVisible()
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
  await form.getByLabel('Kết quả kiểm tra').fill(corrected ? 'Kết nối và vận hành đều đạt.' : 'Đã kết nối, tín hiệu vận hành chưa ổn định.')
  await form.getByLabel('Ghi chú', { exact: true }).fill('Đã kiểm tra tại vườn.')
  await form.getByRole('combobox', { name: /^Kết nối/ }).selectOption('true')
  await form.getByRole('combobox', { name: /^Vận hành/ }).selectOption(String(corrected))
  await attachPaper(form, 'Biên bản bàn giao dịch vụ đã ký')
  const report = await submit(tech, 'Gửi báo cáo dịch vụ', '/api/service-jobs/' + jobId + '/reports')
  expect(report).toMatchObject({ revision, connectivityPassed: true, operationPassed: corrected, confirmedAt: null })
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
    await signIn(adminContext, process.env.SEED_ADMIN_EMAIL, origin, baseURL)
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
    await submit(tech, 'Bắt đầu công việc dịch vụ', jobPath + '/start')
    await tech.getByLabel('Ghi chú phương án dịch vụ').fill('Kiểm tra đầu nối và thay cáp tại chỗ.')
    const [plan] = await submit(tech, 'Gửi phương án dịch vụ', '/api/operations/service-jobs/' + job.id + '/plans')
    const planPath = '/api/operations/service-plans/' + plan.id
    await admin.goto(jobUrl)
    await admin.getByLabel('Ghi chú duyệt phương án').fill('Đồng ý sửa tại chỗ.')
    await submit(admin, 'Duyệt phương án dịch vụ', planPath + '/review')
    await tech.reload()
    const material = await issueMaterial(tech, admin, job.id, product, info)
    await tech.goto(jobUrl)
    await attachPaper(tech, 'Thỏa thuận dịch vụ đã ký')
    await submit(tech, 'Ghi nhận thực hiện phương án', planPath + '/execute')
    const firstId = await submitReport(tech, job.id, 1)
    const first = await openReport(admin, jobUrl, 1)
    await expect(first.getByRole('button', { name: 'Phê duyệt kết quả dịch vụ' })).toBeDisabled()
    await first.getByLabel('Ghi chú quyết định').fill(returnNote)
    await capture(admin, first.getByRole('button', { name: 'Yêu cầu làm lại dịch vụ' }), 'return-report', info)
    const returned = await submit(admin, 'Yêu cầu làm lại dịch vụ', jobPath + '/return')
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
    expect(sql(`SELECT id, status FROM service_plans WHERE job_id = ${job.id}`)).toBe(plan.id + '|APPLIED')
    expect(sql(`SELECT id, approved, coalesce(confirmed_by_user_id, 0), reviewed_by_user_id FROM service_reports
      WHERE job_id = ${job.id} ORDER BY revision`).split(/\r?\n/)).toEqual([
      `${firstId}|f|0|${fixture.adminId}`, `${secondId}|t|${ownerSession.user.id}|${fixture.adminId}`,
    ])
    expect(sql(`SELECT action FROM service_job_history WHERE job_id = ${job.id} ORDER BY id`).split(/\r?\n/)).toEqual([
      'ASSIGNED', 'STARTED', 'PLAN_PROPOSED', 'PLAN_APPROVED', 'PLAN_EXECUTED',
      'REPORT_SUBMITTED', 'RETURNED', 'REPORT_SUBMITTED', 'OWNER_CONFIRMED', 'CLOSED',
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
