import { useEffect, useState } from 'react'
import EmptyState from './EmptyState'
import TablePagination from './TablePagination'
import '../styles/app-ui.css'

function cellValue(value, missingValue) {
  if (value === null || value === undefined) return missingValue
  if (typeof value === 'boolean') return value ? 'Có' : 'Không'
  return typeof value === 'string' || typeof value === 'number' ? value : '—'
}

// Controlled table: the caller owns sorting, filtering, pagination, and permissions.
export default function DataTable({ columns = [], rows = [], rowKey = 'id', caption = 'Bảng dữ liệu', loading = false, vietnamese = false,
  error, errorAction, emptyState, missingValue = '—', sort, onSortChange, onRowClick, footer, clientPageSize = 0, className = '', ...props }) {
  const [clientPage, setClientPage] = useState(1)
  const clientPages = clientPageSize > 0 ? Math.max(1, Math.ceil(rows.length / clientPageSize)) : 1
  const currentPage = Math.min(clientPage, clientPages)
  const displayedRows = clientPageSize > 0 ? rows.slice((currentPage - 1) * clientPageSize, currentPage * clientPageSize) : rows
  useEffect(() => { setClientPage(1) }, [rows.length, clientPageSize])
  const getRowKey = typeof rowKey === 'function' ? rowKey : (row) => row[rowKey]
  return <div {...props} className={`app-ui app-ui-data-table ${className}`}>
    <div className="app-ui-table-scroll" role="region" aria-label={vietnamese ? `Vùng cuộn: ${caption}` : `Vùng cuộn của ${caption}`} tabIndex={0}>
      <table aria-busy={loading}>
        <caption className="app-ui-sr-only">{caption}</caption>
        <thead><tr>{columns.map((column) => {
          const sortable = column.sortable && typeof onSortChange === 'function'
          const direction = sort?.key === column.key ? sort.direction : null
          return <th key={column.key} scope="col" data-align={column.align ?? 'start'}
            aria-sort={sortable ? direction === 'asc' ? 'ascending' : direction === 'desc' ? 'descending' : 'none' : undefined}>
            {sortable ? <button type="button" className="app-ui-table-sort" onClick={() => onSortChange({ key: column.key, direction: direction === 'asc' ? 'desc' : 'asc' })}>
              {column.header}<span aria-hidden="true">{direction === 'asc' ? '↑' : direction === 'desc' ? '↓' : '↕'}</span>
            </button> : column.header}
          </th>
        })}</tr></thead>
        <tbody>{loading || error || !rows.length ? <tr><td colSpan={Math.max(1, columns.length)}>
          {loading ? <p className="app-ui-loading" role="status">{vietnamese ? 'Đang tải dữ liệu…' : 'Đang tải dữ liệu...'}</p>
            : error ? <div role="alert"><EmptyState title={vietnamese ? 'Không thể tải dữ liệu' : 'Không thể tải dữ liệu'} description={error} actions={errorAction} /></div>
              : emptyState ?? <EmptyState title={vietnamese ? 'Chưa có dữ liệu' : 'Không tìm thấy kết quả.'} description={vietnamese ? undefined : 'Hãy điều chỉnh bộ lọc hoặc thử lại sau.'} />}
        </td></tr> : displayedRows.map((row) => <tr key={getRowKey(row)} data-clickable={Boolean(onRowClick)} onClick={onRowClick ? (event) => { if (!event.target.closest('button, a, input, select, textarea')) onRowClick(row) } : undefined}>{columns.map((column) => <td key={column.key} data-column-label={typeof column.header === 'string' ? column.header : undefined} data-align={column.align ?? 'start'}>
          {column.render ? column.render(row[column.key], row) : cellValue(row[column.key], missingValue)}
        </td>)}</tr>)}</tbody>
      </table>
    </div>
    {(footer || (clientPageSize > 0 && rows.length > 0)) && <div className="app-ui-table-footer">{footer}{clientPageSize > 0 && rows.length > 0 && <TablePagination page={currentPage} totalPages={clientPages} pageSize={clientPageSize} totalItems={rows.length} onPageChange={setClientPage} label={`Phân trang ${caption}`} />}</div>}
  </div>
}
