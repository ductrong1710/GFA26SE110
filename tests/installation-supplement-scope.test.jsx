import { afterEach, expect, it } from 'vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { ShortageList } from '../src/features/installations/components/FieldFaults'

afterEach(cleanup)
it('separates failed test results from actual replacement and uninstalled quantities', () => {
  render(<ShortageList zones={[{ id: 1, name: 'Zone A' }]} rows={[
    { lineId: 1, zoneId: 1, name: 'Cảm biến', sku: 'SKU-A', required: 3, passed: 1, retained: 2, missing: 1, replacementRequired: 1 },
    { lineId: 2, zoneId: 1, name: 'Gateway', sku: 'SKU-B', required: 1, passed: 0, retained: 1, missing: 0, replacementRequired: 0 },
  ]} />)
  expect(screen.getByText(/Kiểm thử đạt 1\/3.*Đã lắp và giữ lại 2\/3.*Cần cấp bổ sung 1.*Thay thiết bị lỗi: 1/)).toBeTruthy()
  expect(screen.getByText(/Kiểm thử đạt 0\/1.*Đã lắp và giữ lại 1\/1.*Cần cấp bổ sung 0/)).toBeTruthy()
})
