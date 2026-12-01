import { expect } from '@playwright/test'

export async function runMission(page, farm, uav, gateway, sensor, completed = false, gatewayKey) {
  await page.goto('/app/missions/create')
  const next = () => page.getByRole('button', { name: "Sau", exact: true }).click()
  await page.getByLabel("Tên nhiệm vụ").fill('Orchard moisture collection')
  await page.getByRole('radio', { name: new RegExp(farm.name) }).check()
  await next()
  await page.getByLabel("Khu vực nhiệm vụ").selectOption(String(sensor.zoneId))
  await page.getByRole('checkbox', { name: "Chọn " + sensor.deviceCode }).check()
  await next()
  await page.getByRole('button', { name: "Tự gom nhóm cảm biến" }).click()
  await next()
  await page.getByRole('button', { name: "Tạo tuyến từ các điểm" }).click()
  await next()
  await next()
  await page.getByRole('radio', { name: new RegExp(uav.code) }).check()
  await next()
  await page.getByRole('radio', { name: new RegExp(gateway.code) }).check()
  await next()
  const day = new Date(Date.now() + 86400000).toISOString().slice(0, 10)
  await page.getByLabel("Giờ dự kiến (Việt Nam, không bắt buộc)").fill(day + 'T10:00')
  await page.getByLabel("Giờ kết thúc dự kiến (Việt Nam)").fill(day + 'T11:00')
  await page.getByLabel("Mục đích nhiệm vụ").fill('Check orchard irrigation coverage')
  await page.getByRole('button', { name: "Lưu nhiệm vụ", exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Orchard moisture collection' })).toBeVisible()
  await expect(page.getByText(/Check orchard irrigation coverage/)).toBeVisible()
  await expect(page.locator('p').filter({ hasText: "Khu vực nhiệm vụ" })).toContainText('South orchard')
  async function record(status, note) {
    await page.getByRole('button', { name: "Cập nhật trạng thái nhiệm vụ" }).click()
    await page.getByLabel("Trạng thái báo cáo").selectOption(status)
    await page.getByRole('textbox', { name: "Ghi chú vận hành", exact: true }).fill(note)
    if (status === 'COMPLETED') await page.getByRole('checkbox', { name: "Xác nhận chuyến bay đã kết thúc nhưng chưa có kết quả thu thập" }).check()
    await page.getByRole('button', { name: "Lưu báo cáo trạng thái" }).click()
    await expect(page.locator('.monitor-meta [data-status="' + status + '"]')).toBeVisible()
  }
  await record('RUNNING', 'Owner observed takeoff')
  await expect(page.getByText("Chưa kết nối luồng vị trí trực tiếp.")).toBeVisible()
  if (completed) {
    const missionId = Number(new URL(page.url()).pathname.split('/').at(-1))
    const sendPosition = async (values) => {
      const response = await page.request.post(process.env.E2E_API_URL + '/api/device/telemetry', {
        headers: { 'X-Gateway-Code': gateway.code, 'X-Api-Key': gatewayKey },
        data: { missionId, uavId: uav.id, gatewayId: gateway.id, recordedAt: new Date().toISOString(), ...values },
      })
      expect(response.status()).toBe(201)
    }
    const history = page.getByRole('table', { name: "Nhiệm vụ telemetry history" })
    await sendPosition({ latitude: 10.501, longitude: 105.701, altitudeM: 15, batteryPercent: 73, currentWaypointNo: 1, flightStatus: 'AUTO' })
    await expect(history.getByRole('cell', { name: 'AUTO', exact: true })).toBeVisible({ timeout: 20000 })
    await expect(page.getByRole('meter', { name: "Pin", exact: true })).toHaveAttribute('aria-valuenow', '73')
    await expect(page.locator('svg title').filter({ hasText: "Vị trí thiết bị bay · dữ liệu đã ghi nhận" })).toHaveCount(1)
    await expect(page.locator('svg title').filter({ hasText: "Điểm hành trình 1 · Current waypoint" })).toHaveCount(1)
    await sendPosition({ latitude: 10.502, longitude: 105.702, flightStatus: 'HOVER' })
    const latest = history.getByRole('row').filter({ hasText: 'HOVER' })
    await expect(latest.getByRole('cell', { name: '10.502', exact: true })).toBeVisible({ timeout: 20000 })
    await expect(latest.getByRole('cell', { name: "Chưa khả dụng", exact: true })).toHaveCount(3)
    await expect(page.getByRole('img', { name: 'Battery: Unknown battery level', exact: true })).toBeVisible()
    await expect(history.getByRole('row')).toHaveCount(3)
    await record('COMPLETED', 'Observed safe landing; collection outcome unavailable.')
    await page.reload()
    await expect(page.locator('.monitor-meta [data-status="COMPLETED"]')).toBeVisible()
    await expect(page.getByText("Xác nhận hoàn tất thủ công", { exact: true })).toBeVisible()
    await expect(page.getByText("Cảm biến mục tiêu 0/1", { exact: true })).toBeVisible()
    return
  }
  await record('FAILED', 'Dock connector intermittently loses power.')
  await page.reload()
  await expect(page.locator('.mission-error').filter({ hasText: 'Dock connector intermittently loses power.' })).toBeVisible()
  await page.getByRole('link', { name: "Báo sự cố thiết bị" }).click()
  await expect(page.getByText(/Nhiệm vụ liên kết #\d+: Orchard moisture collection/)).toBeVisible()
}
