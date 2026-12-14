import { Link, useParams, useSearchParams } from 'react-router-dom'
import InventoryManagement from '../components/InventoryManagement'
import { PageHeader } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import '../../../shared/styles/management.css'
import '../../settings/styles/content-management.css'

import InventoryCategories from '../components/InventoryCategories'
import { CategoryContext, useInventoryCategories } from '../useInventoryCategories'
import InventoryLedger from '../components/InventoryLedger'

const tabs = { stock: 'Tồn kho thiết bị', categories: 'Danh mục thiết bị', sku: 'Danh mục SKU', batches: 'Lô hàng', history: 'Lịch sử kho', movements: 'Lịch sử biến động' }

export default function InventoryPage() {
  const [params, setParams] = useSearchParams()
  const tab = Object.hasOwn(tabs, params.get('tab')) ? params.get('tab') : 'stock'
  const { typeId } = useParams()
  const stock = useApiQuery('admin-inventory-products', signal => api.request('/api/admin/inventory/products', { signal }))
  const categories = useInventoryCategories()
  return <CategoryContext.Provider value={categories}>
    <main className={`app-ui app-ui-page content-management inventory-page${typeId ? '' : ' inventory-overview'}`}>
      {!typeId && <PageHeader title="Quản lý kho" />}
      {!typeId && <nav className="content-category-filters" aria-label="Mục quản lý kho">
        {Object.entries(tabs).map(([key, label]) =>
          <button key={key} type="button" aria-pressed={tab === key} onClick={() => setParams({ tab: key })}>{label}</button>)}
        <Link className="app-ui-button" to="/app/inventory/stock-requests">Yêu cầu xuất kho</Link>
      </nav>}
      {!typeId && tab === 'categories' ? <InventoryCategories />
        : !typeId && ['sku', 'batches', 'movements'].includes(tab)
          ? <InventoryLedger key={tab} tab={tab} stock={stock} />
          : <InventoryManagement key={typeId ?? tab} stock={stock} historyOnly={!typeId && tab === 'history'} typeId={typeId} />}
    </main>
  </CategoryContext.Provider>
}
