import test from 'node:test'
import assert from 'node:assert/strict'
import { hasBackendPermission } from '../src/app/config/backendPermissions.js'
import { PERMISSIONS as P } from '../src/app/config/permissions.js'
import { ROLES } from '../src/app/config/roles.js'
import { normalizeUser, toBackendRoles } from '../src/shared/api/roles.js'

test('technician identity does not inherit retired operator or global administrative powers', () => {
  for (const permission of [P.USERS_MANAGE, P.FARMS_MANAGE, P.SENSORS_CREATE, P.DEVICES_CREATE, P.SENSORS_MANAGE, P.DEVICES_MANAGE, P.MISSIONS_CREATE, P.MISSIONS_MANAGE])
    assert.equal(hasBackendPermission(ROLES.TECHNICIAN, permission), false)
  assert.deepEqual(toBackendRoles([ROLES.TECHNICIAN]), ['Technician'])
  assert.equal(normalizeUser({ roles: ['Technician'] }).activeRole, ROLES.TECHNICIAN)
  assert.equal(normalizeUser({ roles: ['UavDeviceOperator'] }).activeRole, null)
})

test('UAV service operators receive only scoped service work permissions', () => {
  for (const role of [ROLES.TECHNICIAN, ROLES.AGRICULTURAL_ENGINEER]) {
    assert.equal(hasBackendPermission(role, P.UAV_SERVICES_VIEW), true)
    assert.equal(hasBackendPermission(role, P.UAV_SERVICES_WORK), true)
    for (const permission of [P.UAV_SERVICES_MANAGE, P.UAV_SERVICES_CREATE, P.UAV_SERVICES_ACCEPT, P.MISSIONS_MANAGE, P.FARMS_VIEW])
      assert.equal(hasBackendPermission(role, permission), false)
  }
  assert.equal(hasBackendPermission(ROLES.ADMINISTRATOR, P.UAV_SERVICES_MANAGE), true)
  assert.equal(hasBackendPermission(ROLES.FARM_OWNER, P.UAV_SERVICES_ACCEPT), true)
})
