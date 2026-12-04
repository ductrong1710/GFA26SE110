import { useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import InventoryManagement from '../../components/app/InventoryManagement'
import { PageHeader } from '../../components/app/ui'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'
import '../../styles/management.css'
import '../../styles/content-management.css'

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
