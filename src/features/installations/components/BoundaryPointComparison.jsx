import { useState } from 'react'
import { boundaryVertices } from '../../../shared/components/FieldBoundaryEditor'

const surveyVertices = boundary => boundaryVertices(boundary).map((point, index) => ({
  ...point, id: 'AE-' + (index + 1), originPointId: 'AE-' + (index + 1), source: 'DRAWN', status: 'CONFIRMED',
}))

export function PointComparison({ reference, shape, expanded = false }) {
  const [full, setFull] = useState(false)
  const original = surveyVertices(reference)
  const actual = boundaryVertices(shape.boundary, shape.points)
  const matches = new Map()
  const added = []
  for (const [index, point] of actual.entries()) {
    const same = original.find(old => old.latitude === point.latitude && old.longitude === point.longitude)
    const origin = point.originPointId ?? (point.id ? undefined : same?.id)
    if (origin && !matches.has(origin)) matches.set(origin, { point, index })
    else added.push({ point, index })
  }
  const coordinate = point => point ? point.latitude + ', ' + point.longitude : '—'
  function position(point) {
    if (!expanded || !point) return coordinate(point)
    const format = value => full ? String(value) : Number(value).toFixed(7)
    return <span className="bm-pair" title={coordinate(point)}>
      <span>{format(point.latitude)}</span><span>{format(point.longitude)}</span>
    </span>
  }
  function row(old, current) {
    const p = current?.point
    const state = old && p ? coordinate(old) === coordinate(p) ? 'Giữ nguyên' : 'Thay đổi' : old ? 'Đã xóa' : 'Thêm mới'
    const source = !p ? '—' : p.source === 'GPS' && !p.adjusted ? 'GPS do KTV đo'
      : p.source === 'MANUAL' || p.adjusted || state !== 'Giữ nguyên' ? 'KTV chỉnh sửa thủ công' : 'Kế thừa từ AE'
    return <tr key={old?.id ?? 'ktv-' + current.index}>
      <th scope="row">{old ? 'P' + old.id.slice(3) : 'KTV P' + (current.index + 1)}</th>
      <td>{position(old)}</td><td>{position(p)}</td><td>{source}</td>
      <td><span className="bm-state" data-state={state}>{state}</span></td>
    </tr>
  }
  if (expanded) return <>
    <div className="bm-toolbar">
      <h3>Đối chiếu tọa độ</h3>
      <button type="button" className="app-ui-button" onClick={() => setFull(!full)}>
        {full ? 'Rút gọn tọa độ' : 'Xem đủ chữ số'}
      </button>
    </div>
    <div className="bm-scroll" role="region" aria-label="Bảng tọa độ" tabIndex={0}>
      <table aria-label="Đối chiếu tọa độ">
        <thead><tr><th scope="col">Điểm</th>
          {['Khảo sát', 'Thực tế'].map(label => <th key={label} scope="col">{label}
            <span className="bm-pair"><span>Vĩ độ</span><span>Kinh độ</span></span>
          </th>)}
          <th scope="col">Nguồn tọa độ</th><th scope="col">Trạng thái</th>
        </tr></thead>
        <tbody>{original.map(point => row(point, matches.get(point.id)))}{added.map(point => row(null, point))}</tbody>
      </table>
    </div>
  </>
  return <details className="boundary-point-list">
    <summary>Đối chiếu tọa độ</summary><div style={{ overflowX: 'auto' }}>
      <table><thead><tr><th>Điểm</th><th>Khảo sát</th><th>Thực tế</th><th>Nguồn tọa độ</th><th>Trạng thái</th></tr></thead>
        <tbody>{original.map(point => row(point, matches.get(point.id)))}{added.map(point => row(null, point))}</tbody>
      </table>
    </div>
  </details>
}
