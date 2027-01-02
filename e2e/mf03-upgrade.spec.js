import { expect, test } from '@playwright/test'
import { readFile, writeFile } from 'node:fs/promises'
import { join } from 'node:path'
import { assertIncidentTestRun, signIn } from './incident-test-run.js'

const baseline = '20261207120000_Mf01ReturnVisitScope'
const latest = '20261208183136_Mf03ElectronicAcceptance'
const stage = process.env.E2E_UPGRADE_STAGE
const work = 'Đã kiểm tra đầu nối trước khi nâng cấp.'
const newDescription = 'Báo theo nông trại sau nâng cấp.'

function seedHistoricalRows(sql, f, ownerId) {
  sql(`BEGIN;
    WITH tech AS (INSERT INTO users (email,full_name,password_hash,is_active,created_at)
      SELECT 'upgrade-ktv@example.test','KTV cũ',password_hash,true,now() FROM users WHERE id = ${ownerId} RETURNING id)
      INSERT INTO user_roles (user_id,role_id) SELECT tech.id,r.id FROM tech,roles r WHERE r.name = 'Technician';
    INSERT INTO device_incidents (farm_id,reporter_id,description,reported_at,status,device_code)
      VALUES (${f.farmId},${ownerId},'Mất dữ liệu tại vườn.',now(),'OPEN','');
    INSERT INTO device_incidents (farm_id,reporter_id,description,reported_at,status,device_code,rental_device_assignment_id)
      SELECT ${f.farmId},${ownerId},'Lỗi thiết bị hợp đồng giấy.',now(),'OPEN',code,id
      FROM rental_device_assignments WHERE id = ${f.assignmentId};
    WITH incident AS (INSERT INTO device_incidents (farm_id,reporter_id,description,reported_at,status,device_code,
      electronic_rental_id,installation_setup_id,installed_zone_id)
      SELECT ${f.farmId},${ownerId},'Cảm biến mất kết nối.',now(),'OPEN',d."DeviceCode",${f.electronicRentalId},s."Id",s."ZoneId"
      FROM installation_device_setups s JOIN installation_stock_serials ss ON ss."Id" = s."StockSerialId"
      JOIN inventory_devices d ON d."Id" = ss."InventoryDeviceId" WHERE ss."Id" = ${f.serialId} RETURNING id),
    job AS (INSERT INTO service_jobs (incident_id,technician_id,type,status,scheduled_at,scheduled_end_at,created_at,revision)
      SELECT incident.id,u.id,'REPAIR','REWORK',now(),now()+interval '2 hours',now(),7
      FROM incident,users u WHERE u.email = 'upgrade-ktv@example.test' RETURNING *),
    report AS (INSERT INTO service_reports (job_id,revision,technician_id,created_at,cause,work,components,test_results,notes,
      connectivity_passed,operation_passed,approved,reviewed_by_user_id,reviewed_at,review_note)
      SELECT id,1,technician_id,now(),'Đầu nối lỏng.','${work}','Không có','Vận hành chưa đạt.','Cần làm lại.',
        true,false,false,${f.adminId},now(),'Kiểm tra lại.' FROM job RETURNING id)
      INSERT INTO service_job_history (job_id,action,user_id,technician_id,scheduled_at,created_at,note)
      SELECT job.id,'RETURNED',${f.adminId},job.technician_id,job.scheduled_at,now(),'Trả báo cáo #' || report.id FROM job,report;
    INSERT INTO stock_movements ("DeviceId","ActorId","CreatedAt","PreviousStatus","Status","InstallationStockReportId")
      SELECT "InventoryDeviceId",${f.adminId},now(),'Available','Issued',"ReportId" FROM installation_stock_serials WHERE "Id" = ${f.serialId};
    INSERT INTO inventory_devices ("ProductId","StockImportId","DeviceCode","ImportDate","Status")
      SELECT "ProductId","StockImportId",'MF03-31-SPARE',CURRENT_DATE,'Available' FROM inventory_devices ORDER BY "Id" LIMIT 1;
    COMMIT;`)
}

// Compare complete historical rows, ignoring only the columns added by the upgrade.
function snapshot(sql, lastIncident) {
  const tables = ['device_incidents', 'service_jobs', 'service_job_history', 'service_reports', 'stock_movements',
    'inventory_devices', 'installation_stock_serials', 'installation_device_setups', 'rental_contracts', 'rental_device_assignments']
  const data = {}
  for (const table of tables) {
    const exclude = table === 'device_incidents'
      ? " - '{client_request_id,detected_at,payload_hash,reported_impact,reported_zone_id,symptom_code}'::text[]"
      : table === 'service_jobs' ? " - '{departure_at,response_deadline_at,electronic_acceptance}'::text[]"
        : table === 'service_reports' ? " - '{disputed_at,disputed_by_user_id,dispute_note}'::text[]"
        : table === 'stock_movements' ? " - 'service_material_serial_id'" : ''
    const filter = table === 'device_incidents' ? 'WHERE id <= ' + lastIncident : ''
    data[table] = JSON.parse(sql(`SELECT json_build_object('count',count(*),'hash',md5(string_agg(row::text,'|' ORDER BY row::text)))
      FROM (SELECT to_jsonb(t)${exclude} AS row FROM ${table} t ${filter}) rows`))
  }
  const stock = sql('SELECT "Status",count(*) FROM inventory_devices GROUP BY "Status" ORDER BY "Status"')
  const keys = sql(`SELECT conrelid::regclass::text || ':' || conname || ':' || pg_get_constraintdef(oid)
    FROM pg_constraint WHERE contype='f' AND convalidated AND conrelid IN (${tables.map(t => "'" + t + "'::regclass").join(',')})
    ORDER BY 1`).split(/\r?\n/)
  return { data, stock, keys }
}

async function createIncident(page, button) {
  const [response] = await Promise.all([
    page.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/device-incidents')),
    button.click(),
  ])
  expect(response.status()).toBe(201)
  return (await response.json()).data
}

test('preserves historical service records across the ' + (stage ?? 'isolated') + ' deployment', async ({ page, browser, request, baseURL }, info) => {
  test.skip(!process.env.E2E_UPGRADE_BASELINE, 'Requires the isolated upgrade rehearsal.')
  expect(['baseline', 'old-client', 'current', 'rollback']).toContain(stage)
  const sql = await assertIncidentTestRun(request, baseURL, process.env.E2E_API_URL)
  const fixture = JSON.parse(process.env.E2E_INCIDENT_CONTEXT)
  const current = stage === 'current'
  const width = current ? 390 : stage === 'rollback' ? 768 : 1440
  await page.setViewportSize({ width, height: 900 })
  page.setDefaultTimeout(10000)
  const session = await signIn(page.context(), fixture.ownerEmail, process.env.E2E_API_URL, baseURL)
  const migration = sql('SELECT max("MigrationId") FROM "__EFMigrationsHistory"')
  expect(migration).toBe(stage === 'baseline' ? baseline : latest)
  const stateFile = join(process.env.E2E_MAILBOX, 'upgrade.json')
  let state
  if (stage === 'baseline') {
    seedHistoricalRows(sql, fixture, session.user.id)
    const last = Number(sql('SELECT max(id) FROM device_incidents'))
    const before = snapshot(sql, last)
    expect(before.data.device_incidents.count).toBe(3)
    expect(before.data.stock_movements.count).toBe(1)
    expect(before.data.service_reports.count).toBe(1)
    state = { last, before, database: process.env.E2E_TEST_DATABASE, job: Number(sql('SELECT id FROM service_jobs')) }
  } else {
    state = JSON.parse(await readFile(stateFile, 'utf8'))
    expect(state.database).toBe(process.env.E2E_TEST_DATABASE)
    expect(sql('SELECT electronic_acceptance FROM service_jobs WHERE id = ' + state.job)).toBe('f')
    expect(sql('SELECT count(*) FROM device_incidents')).toBe(String({ 'old-client': 3, current: 4, rollback: 5 }[stage]))
  }
  await page.goto(current ? '/app/service-jobs/' + state.job : '/app/service-jobs?jobId=' + state.job)
  const revision = page.getByRole('button', { name: /^(View report revision|Xem phiên bản báo cáo) 1$/ })
  await revision.click()
  await expect(page.getByText(work, { exact: true })).toBeVisible()
  await page.getByText(work, { exact: true }).scrollIntoViewIfNeeded()
  await page.screenshot({ path: info.outputPath('report-' + width + '.png'), animations: 'disabled' })
  const bundle = await page.locator('script[type="module"][src]').first().getAttribute('src')
  if (stage === 'baseline') state.legacyBundle = bundle
  else if (current) expect(bundle).not.toBe(state.legacyBundle)
  else expect(bundle).toBe(state.legacyBundle)

  if (stage === 'old-client') {
    await page.goto('/app/device-incidents')
    await page.getByRole('combobox', { name: /Rental contract|Hợp đồng thuê/ }).selectOption(String(fixture.paperContractId))
    await page.getByRole('combobox', { name: /Assigned device|Thiết bị được giao/ }).selectOption(String(fixture.assignmentId))
    await page.getByRole('textbox', { name: /Incident description|Mô tả sự cố/ }).fill('Thiết bị mất tín hiệu sau nâng cấp.')
    const created = await createIncident(page, page.getByRole('button', { name: /^(Report incident|Gửi báo cáo sự cố)$/ }))
    expect(created).toMatchObject({ rentalDeviceAssignmentId: fixture.assignmentId, status: 'OPEN' })
    state.paper = created.id
    const adminContext = await browser.newContext({ baseURL, viewport: { width, height: 900 } })
    try {
      await signIn(adminContext, process.env.SEED_ADMIN_EMAIL, process.env.E2E_API_URL, baseURL)
      const admin = await adminContext.newPage()
      await admin.goto('/app/device-incidents')
      await admin.getByRole('button', { name: 'Open incident #' + created.id, exact: true }).click()
      const form = admin.getByRole('form', { name: 'Service assignment' })
      await form.getByLabel('Technician').selectOption({ label: 'KTV cũ' })
      await form.getByLabel('Appointment').fill(new Date(Date.now() + 3 * 86400000).toISOString().slice(0, 10) + 'T10:00')
      await form.getByLabel('Assignment note').fill('Kiểm tra thiết bị tại nông trại.')
      const [response] = await Promise.all([
        admin.waitForResponse(r => r.request().method() === 'POST' && r.url().endsWith('/api/device-incidents/' + created.id + '/jobs')),
        form.getByRole('button', { name: 'Create service job' }).click(),
      ])
      expect(response.status()).toBe(400)
      const alert = form.getByRole('alert')
      await expect(alert).toHaveText('Nhập giờ rời trụ sở trong tương lai, giờ đến nông trại và giờ về trụ sở theo đúng thứ tự.')
      expect(sql('SELECT count(*) FROM service_jobs WHERE incident_id = ' + created.id)).toBe('0')
      await alert.scrollIntoViewIfNeeded()
      await admin.screenshot({ path: info.outputPath('legacy-assignment-error.png'), animations: 'disabled' })
    } finally { await adminContext.close() }
  }
  if (current) {
    await page.goto('/app/device-incidents/' + state.paper)
    await expect(page.getByText('Thiết bị mất tín hiệu sau nâng cấp.', { exact: true })).toBeVisible()
    await page.goto('/app/device-incidents/new?farmId=' + fixture.farmId)
    await page.getByLabel('Mô tả sự cố').fill(newDescription)
    await page.getByText(/^Triệu chứng và tác động/).click()
    await page.getByLabel('Loại triệu chứng').selectOption('DATA_LOSS')
    const record = await createIncident(page, page.getByRole('button', { name: 'Gửi báo cáo sự cố' }))
    expect(record).toMatchObject({ farmId: fixture.farmId, symptomCode: 'DATA_LOSS', rentalDeviceAssignmentId: null })
    state.newIncident = record.id
  }
  if (stage === 'rollback') {
    await page.goto('/app/device-incidents')
    await page.getByRole('button', { name: new RegExp('^(Open incident|Mở sự cố) #' + state.newIncident + '$') }).click()
    const detail = page.getByRole('region', { name: new RegExp('#' + state.newIncident + '$') })
    await expect(detail.getByText(newDescription, { exact: true })).toBeVisible()
    await detail.scrollIntoViewIfNeeded()
    await page.screenshot({ path: info.outputPath('rollback-incident.png'), animations: 'disabled' })
    expect(sql(`SELECT symptom_code FROM device_incidents WHERE id = ${state.newIncident}`)).toBe('DATA_LOSS')
  }
  let deniedInventoryRead = null
  let materialRequests = null
  let serviceMovements = null
  if (stage !== 'baseline') {
    const denied = await request.get(baseURL + '/api/admin/inventory/history', {
      headers: { Authorization: 'Bearer ' + session.accessToken },
    })
    deniedInventoryRead = denied.status()
    expect(deniedInventoryRead).toBe(403)
    materialRequests = Number(sql('SELECT count(*) FROM service_material_requests'))
    serviceMovements = Number(sql('SELECT count(*) FROM stock_movements WHERE service_material_serial_id IS NOT NULL'))
    expect(materialRequests).toBe(0)
    expect(serviceMovements).toBe(0)
  }
  const observed = snapshot(sql, state.last)
  expect(observed.data).toEqual(state.before.data)
  expect(observed.stock).toBe(state.before.stock)
  expect(observed.keys).toEqual(expect.arrayContaining(state.before.keys))
  await writeFile(stateFile, JSON.stringify(state))
  const evidencePath = info.outputPath('upgrade-evidence.json')
  await writeFile(evidencePath, JSON.stringify({
    stage, database: state.database, migration, bundle, viewportWidth: width,
    historicalRows: observed.data, inventory: observed.stock, foreignKeys: observed.keys,
    legacyForeignKeys: state.before.keys.length, incidents: Number(sql('SELECT count(*) FROM device_incidents')),
    jobRevision: Number(sql('SELECT revision FROM service_jobs')), deniedInventoryRead, materialRequests, serviceMovements,
  }, null, 2) + '\n')
  await info.attach('upgrade-evidence', { contentType: 'application/json', path: evidencePath })
  console.log(`Verified ${stage} on ${state.database}, schema ${migration}, bundle ${bundle}.`)
})
