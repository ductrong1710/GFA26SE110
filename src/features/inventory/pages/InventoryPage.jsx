import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import InventoryManagement from '../components/InventoryManagement'
import { PageHeader } from '../../../shared/ui'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import '../../../shared/styles/management.css'
import '../../settings/styles/content-management.css'

const tabs = { stock: 'Tồn kho thiết bị', history: 'Lịch sử kho' }

export default function InventoryPage() {
  const [tab, setTab] = useState('stock')
  const { typeId } = useParams()
  const stock = useApiQuery('admin-inventory-products', signal => api.request('/api/admin/inventory/products', { signal }))
  return <main className={`app-ui app-ui-page content-management inventory-page${typeId ? '' : ' inventory-overview'}`}>
    {!typeId && <PageHeader title="Quản lý kho" />}
    {!typeId && <nav className="content-category-filters" aria-label="Mục quản lý kho">
      {Object.entries(tabs).map(([key, label]) =>
        <button key={key} type="button" aria-pressed={tab === key} onClick={() => setTab(key)}>{label}</button>)}
      <Link className="app-ui-button" to="/app/inventory/stock-requests">Yêu cầu xuất kho</Link>
    </nav>}
    <InventoryManagement key={typeId ?? tab} stock={stock} historyOnly={!typeId && tab === 'history'} typeId={typeId} />
  </main>
}
