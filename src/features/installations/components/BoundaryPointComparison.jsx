import { boundaryVertices } from '../../../shared/components/FieldBoundaryEditor'

const surveyVertices = boundary => boundaryVertices(boundary).map((point, index) => ({
  ...point, id: 'AE-' + (index + 1), originPointId: 'AE-' + (index + 1), source: 'DRAWN', status: 'CONFIRMED',
}))

export function PointComparison({ reference, shape }) {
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
  function row(old, current) {
    const p = current?.point
    const state = old && p ? coordinate(old) === coordinate(p) ? 'Giữ nguyên' : 'Thay đổi' : old ? 'Đã xóa' : 'Thêm mới'
    const source = !p ? '—' : p.source === 'GPS' && !p.adjusted ? 'GPS do KTV đo'
      : p.source === 'MANUAL' || p.adjusted || state !== 'Giữ nguyên' ? 'KTV chỉnh sửa thủ công' : 'Kế thừa từ AE'
    return <tr key={old?.id ?? 'ktv-' + current.index}>
      <th scope="row">{old ? 'P' + old.id.slice(3) : 'KTV P' + (current.index + 1)}</th>
      <td>{coordinate(old)}</td><td>{coordinate(p)}</td><td>{source}</td><td>{state}</td>
    </tr>
  }
  return <details className="boundary-point-list">
    <summary>Đối chiếu tọa độ</summary><div style={{ overflowX: 'auto' }}>
      <table><thead><tr><th>Điểm</th><th>Khảo sát</th><th>Thực tế</th><th>Nguồn tọa độ</th><th>Trạng thái</th></tr></thead>
        <tbody>{original.map(point => row(point, matches.get(point.id)))}{added.map(point => row(null, point))}</tbody>
      </table>
    </div>
  </details>
}
