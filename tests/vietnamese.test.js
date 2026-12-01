import test from 'node:test'
import assert from 'node:assert/strict'
import { apiMessage, displayStatus } from '../src/utils/vietnamese.js'
import { workflowText } from '../src/utils/workflowText.js'
import { getNavigationForRole } from '../src/config/navigation.js'
import { HUMAN_ROLES } from '../src/config/roles.js'

test('Vietnamese workflow labels do not change transport values or user-entered notes', () => {
  const record = { status: 'AWAITING_OWNER', note: 'My device reads 20 C', code: 'SENSOR-A' }
  assert.equal(displayStatus(record.status), 'Chờ chủ nông trại duyệt')
  assert.equal(record.status, 'AWAITING_OWNER')
  assert.equal(workflowText(record.note), record.note)
  assert.equal(workflowText('Job #8: My device reads 20 C'), 'Công việc #8: My device reads 20 C')
  assert.equal(workflowText('Plan #12: APPROVED'), 'Phương án #12: Đã duyệt')
  assert.equal(workflowText('Service assignment awaiting response'), 'Phân công dịch vụ chờ phản hồi')
  assert.equal(workflowText('Scheduled maintenance is due for device SENSOR-A. Job #8: Inspect'), 'Thiết bị SENSOR-A đã đến hạn bảo trì. Công việc #8: Inspect')
})

test('Vietnamese errors retain field requirements and give an actionable workflow reason', () => {
  assert.equal(apiMessage('Password must be at least 12 characters.', 400), 'Mật khẩu phải có ít nhất 12 ký tự.')
  assert.equal(apiMessage('Return received materials before revising the plan.', 409), 'Cần trả vật tư đã nhận trước khi sửa phương án.')
  assert.equal(apiMessage('Vui lòng nhập tên.', 400), 'Vui lòng nhập tên.')
  assert.doesNotMatch(apiMessage('SQL connection secret', 500), /SQL|secret/)
})

test('all human roles receive localized navigation without exposing administrator controls', () => {
  for (const role of HUMAN_ROLES) {
    const items = getNavigationForRole(role)
    assert.ok(items.length > 0)
    assert.ok(items.every(item => /[À-ỹ]/.test(item.label)))
    assert.equal(new Set(items.map(item => item.path)).size, items.length)
    if (role !== 'ADMINISTRATOR') assert.ok(!items.some(item => item.path === '/app/users'))
  }
})
