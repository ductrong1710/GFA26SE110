import '../styles/electronic-rental.css'
import { useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { useAuth } from '../../../app/providers/AuthContext'
import { PERMISSIONS as P } from '../../../app/config/permissions'
import { DataTable, SectionCard, StatusBadge, TablePagination } from '../../../shared/ui'
import { formatVnd } from '../../../shared/utils/display'
import { zoneRenewalStatus } from '../utils/zoneRenewalStatus.js'
import { root, path, labels } from '../constants/electronicRental.js'
import { TermsDialog } from './ContractTermsDialog.jsx'

export function ElectronicRentalList() {
  const { can } = useAuth()
  const [page, setPage] = useState(1)
  const [showTerms, setShowTerms] = useState(false)
  const { loading, error, data } = useApiQuery(root, signal => api.request(root, { signal }))
  const pageSize = 10
  const count = data?.length ?? 0
  return <SectionCard title="Hợp đồng điện tử" actions={can(P.RENTALS_MANAGE) && <button type="button" onClick={() => setShowTerms(true)}>Cấu hình điều khoản</button>}>
    {showTerms && <TermsDialog close={() => setShowTerms(false)} />}
    <DataTable vietnamese caption="Hợp đồng điện tử" rowKey="id" loading={loading} error={error?.message}
      rows={data?.slice((page - 1) * pageSize, page * pageSize) ?? []} columns={[
        { key: 'id', header: 'Mã hợp đồng', render: id => 'HĐ-' + id },
        { key: 'snapshot', header: 'Trang trại', render: x => x.farmName },
        { key: 'zones', header: 'Số khu vực', render: (_, row) => row.snapshot.zones.length },
        { key: 'months', header: 'Thời hạn', render: (_, row) => Math.max(...row.snapshot.zones.map(x => x.rentalMonths)) + ' tháng' },
        { key: 'total', header: 'Tổng giá trị', render: (_, row) => formatVnd(row.rentalVnd + row.cropFlexVnd) },
        { key: 'paid', header: 'Đã thanh toán', render: (_, row) => formatVnd(row.depositVnd + row.cropFlexVnd + (row.balanceVerifiedAt ? row.balanceVnd : 0)) },
        { key: 'balanceVnd', header: 'Còn phải thanh toán', render: (value, row) => formatVnd(row.balanceVerifiedAt ? 0 : value) },
        { key: 'status', header: 'Trạng thái', render: value => <StatusBadge status={value} label={labels[value]} /> },
        { key: 'action', header: 'Thao tác', render: (_, row) => {
          const due = row.admin && row.zonePeriods?.filter(term => zoneRenewalStatus(term.endsAt) !== 'Còn hạn')
          const detail = path + '/' + row.id
          return <div className="rental-document-actions">
            <Link className="app-ui-button" style={{ whiteSpace: 'nowrap' }} to={detail}>Chi tiết</Link>
            {due?.length > 0 && <Link to={detail + '?renewZone=' + due[0].zoneId}>{due.length} Khu vực cần theo dõi</Link>}
          </div>
        } },
      ]} footer={count > pageSize && <TablePagination page={page} totalItems={count} totalPages={Math.ceil(count / pageSize)}
        pageSize={pageSize} onPageChange={setPage} label="Phân trang hợp đồng" itemLabel="hợp đồng" />} />
  </SectionCard>
}
