import { useEffect, useRef, useState } from 'react'
import { Link, useLocation } from 'react-router-dom'
import { displayVietnameseTime as time } from '../../../shared/utils/display'
import { canPreview } from '../../../shared/components/EvidenceImages'
import { VerificationTable } from './SurveyVerification'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import CatalogProductImage from '../../inventory/components/CatalogProductImage'
import ConsultationReportMap, { zoneColor } from './ConsultationReportMap'
import Icon from '../../../shared/components/Icon'
import { BoundaryPointList, boundaryLabel } from '../../../shared/components/FieldBoundaryEditor'
import { DataTable } from '../../../shared/ui'
import { validRentalMonths } from '../utils/surveySubmission'
import { cropFlexLabels, paidCropFlex } from '../../crop-management/utils/reportCropFlex'
import { rentalAmount, sumRentalMoney } from '../utils/reportRentalMoney.js'
import { reportStatus, hasTimeZone } from '../utils/reportDraft.js'
import { formatVnd, monthlyRental, periodRental, proposedQuantity } from '../utils/reportPricing.js'
import { measurementLabel, productMeasurements } from '../utils/reportMeasurements.js'
import { power, verification } from '../utils/reportVerification.js'
import { number, ha, polygonHa, declaredHa } from '../utils/surveyArea.js'
import { ReviewFacts, CropFlexFacts } from './ReportFacts.jsx'
import { ProposedDeviceMap } from './ProposedDeviceMap.jsx'
import { ReportRevisionChanges } from './ReportRevisionChanges.jsx'
import { ZoneReviewDialog } from './ZoneReviewDialog.jsx'

const reportReviewTabs = Object.entries({
  farm: 'Thông tin nông trại',
  zone: 'Thông tin khu vực',
  rental: 'Phương án thuê',
  history: 'Lịch sử báo cáo',
})

export function ReportReview({ row, record, content, surveyChannel, products, admin, inlineReport, versions = [], draftChecks,
  compactZones = false, onDevicePointsChange }) {
  const { hash } = useLocation()
  const [tab, setTab] = useState(hash.startsWith('#report-verify-') ? 'zone' : 'farm')
  const tabNavigation = useRef(null)
  const tabIndex = reportReviewTabs.findIndex(([key]) => key === tab)
  const previousTab = reportReviewTabs[tabIndex - 1]
  const nextTab = reportReviewTabs[tabIndex + 1]

  function changeTabFromFooter(key) {
    setTab(key)
    requestAnimationFrame(() => {
      const navigation = tabNavigation.current
      const scrollArea = navigation?.closest('.app-main')
      const button = navigation?.querySelector('button[aria-pressed="true"]')
      button?.focus({ preventScroll: true })
      if (scrollArea) scrollArea.scrollTop += navigation.getBoundingClientRect().top - scrollArea.getBoundingClientRect().top - 16
    })
  }
  const visible = group => !admin || tab === group
  const previous = versions.filter(item => item.revision < record?.revision).sort((a, b) => b.revision - a.revision)[0]
  useEffect(() => {
    if (tab !== 'zone' || !hash.startsWith('#report-verify-')) return
    const frame = requestAnimationFrame(() => document.getElementById(hash.slice(1))?.scrollIntoView?.())
    return () => cancelAnimationFrame(frame)
  }, [hash, record?.id, tab])
  const [selected, setSelected] = useState(() => admin ? content.zones[0]?.key ?? 'farm' : 'farm')
  const [photo, setPhoto] = useState(null)
  const [reviewZone, setReviewZone] = useState(null)
  const [farmMapOpen, setFarmMapOpen] = useState(false)
  const [deviceZoneKey, setDeviceZoneKey] = useState(null)
  const { zones } = content
  const zoneAreas = zones.map(zone => polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)).filter(area => area != null)
  const declared = declaredHa(content)
  const measured = polygonHa(content.boundary)
  const farmDevices = content.farmDevices
  const farmPricing = farmDevices?.pricing
  const recommendations = [...zones.flatMap(zone => zone.deviceRecommendations ?? []), ...(farmDevices?.devices ?? [])]
  const farmMonths = zones.length && zones.every(zone => validRentalMonths(zone.rentalMonths))
    ? Math.max(...zones.map(zone => Number(zone.rentalMonths))) : null
  const farmRental = farmPricing?.rentalTotalVnd ?? (farmMonths ? rentalAmount(farmDevices?.devices ?? [], farmMonths) : null)
  const totalCost = sumRentalMoney([...zones.map(periodRental), ...(farmDevices?.devices?.length ? [farmRental] : [])])
  const totalFees = sumRentalMoney(zones.map(zone => zone.cropFlexSnapshot?.enrollmentFeeVnd ?? 0))
  const grandTotal = sumRentalMoney([totalCost, totalFees])
  const bySku = new Map()
  for (const item of recommendations) {
    const sku = item.sku || products.find(product => product.id === item.publicContentId)?.sku
    const key = sku || item.publicContentId || item.productName
    const group = bySku.get(key) ?? { id: key, sku, name: item.productName ?? products.find(product => product.id === item.publicContentId)?.title, quantity: 0 }
    group.quantity += item.quantity
    bySku.set(key, group)
  }
  const requestedArea = number(row.farmArea)
  const areaDifference = (baseline, label) => baseline > 0 && measured != null
    ? label + ' · ' + ((measured - baseline) * 10000).toLocaleString('vi-VN', { maximumFractionDigits: 2, signDisplay: 'exceptZero' }) +
      ' m² (' + ((measured - baseline) / baseline * 100).toLocaleString('vi-VN', { maximumFractionDigits: 3, signDisplay: 'exceptZero' }) + '%)'
    : null
  const differences = [areaDifference(declared, 'So với diện tích khai báo'), areaDifference(requestedArea, 'So với diện tích theo yêu cầu')].filter(Boolean)
  const images = (content.images ?? []).filter(canPreview)
  const zoneColumns = [
    { key: 'name', header: 'Khu vực', render: (name, zone) => <button type="button" className="app-ui-button"
      onClick={() => { setSelected(zone.key); setReviewZone(zone) }}>{name || 'Khu vực'}</button> },
    { key: 'crop', header: 'Cây trồng' },
    { key: 'area', header: 'Diện tích', render: (_, zone) => ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)) },
    { key: 'devices', header: 'Số thiết bị', render: (_, zone) => (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0) },
    { key: 'boundary', header: 'Phương thức tạo ranh giới', render: (boundary, zone) => boundaryLabel(boundary, zone.fieldPoints, zone.boundaryMethod) },
    { key: 'verification', header: 'Xác minh', render: () => 'Chưa xác minh' },
  ]
  const renderZoneDevices = zone => {
    const items = zone.deviceRecommendations ?? []
    return <div key={zone.key} className="report-review-zone-body">
      <h4>{zone.name}</h4>
      {!items.length && <p>Chưa có thiết bị đề xuất.</p>}
        {items.length > 0 && <ul className="report-review-devices">{items.map((item, index) => {
          const product = products.find(entry => entry.id === item.publicContentId)
          const quantity = proposedQuantity(zones, item.publicContentId)
          return <li key={index}>
            {product?.hasImage ? <CatalogProductImage product={product} /> : <Icon name="sensor" size={24} />}
            <div><strong>{item.productName ?? product?.title ?? `Thiết bị #${item.publicContentId}`}</strong>
              <p>SKU {item.sku ?? product?.sku ?? '—'}</p>
              <p>{productMeasurements(item.measurementsJson ? item : product).map(measurementLabel).join(', ') || '—'}</p>
              {(item.technicalSpecifications ?? product?.technicalSpecifications) && <details><summary>Thông số kỹ thuật</summary>
                <p style={{ whiteSpace: 'pre-wrap' }}>{item.technicalSpecifications ?? product?.technicalSpecifications}</p>
              </details>}
              {item.installationLocation && <p>{item.installationLocation}</p>}
              {product && record?.status !== 'Approved' && <p>Kho hiện tại: {product.availableQuantity} · Tổng đề xuất: {quantity}</p>}
              {product && record?.status !== 'Approved' && product.availableQuantity < quantity && <p role="alert">Kho hiện tại không đủ cho đề xuất này.</p>}
              {product && item.monthlyRentVnd != null && product.estimatedMonthlyRentVnd !== item.monthlyRentVnd &&
                <p>Giá hiện hành: {formatVnd(product.estimatedMonthlyRentVnd)}/thiết bị/tháng.</p>}
            </div>
            <ReviewFacts fields={[
              ['Số lượng', item.quantity], ['Đơn giá thuê/tháng', formatVnd(item.monthlyRentVnd)],
              ['Thời hạn thuê', zone.rentalMonths ? zone.rentalMonths + ' tháng' : '—'],
              ['Thành tiền', formatVnd(rentalAmount([item], zone.rentalMonths ?? 0))],
            ]} />
          </li>
        })}</ul>}
        <ReviewFacts className="report-review-stats" fields={[
          ['Thời hạn thuê', zone.rentalMonths ? `${zone.rentalMonths} tháng` : null],
          ['Chi phí mỗi tháng', formatVnd(monthlyRental(zone))],
          ['Tổng tiền thuê Zone', formatVnd(periodRental(zone))],
        ]} />
        <CropFlexFacts zone={zone} />
    </div>
  }
  return <div className="online-report-summary report-review">
    {admin && <nav ref={tabNavigation} className="consultation-filters report-review-tab-nav" aria-label="Nội dung duyệt báo cáo">
      {reportReviewTabs
        .map(([key, label]) => <button key={key} type="button" aria-pressed={tab === key} onClick={() => setTab(key)}>{label}</button>)}
    </nav>}
    {visible('farm') && <>
    <section className="report-review-section">
      <h3>Thông tin chung báo cáo</h3>
      <ReviewFacts className="report-review-header-facts" fields={[
        ['Mã yêu cầu', '#' + row.id], ['Mã báo cáo', record ? '#' + record.id : 'Chưa lưu'],
        ['Phiên bản', record?.revision], ['Trạng thái', reportStatus[record?.status] ?? 'Chưa lập báo cáo'],
        ['Hình thức tư vấn', surveyChannel === 'ON_SITE' ? 'Khảo sát tại vườn' : 'Khảo sát trực tuyến miễn phí'],
        ['Kỹ sư phụ trách', record?.engineerName || row.engineerName],
        ['Thời gian tạo', record?.createdAt ? time(record.createdAt) : null],
        ['Vị trí theo yêu cầu', row.farmLocation], ['Diện tích theo yêu cầu', ha(row.farmArea)],
        ['Cây trồng theo yêu cầu', row.cropType],
        ...(record?.submittedAt ? [['Ngày gửi', time(record.submittedAt)]] : []),
        ...(record?.reviewedAt ? [['Thời điểm xử lý', time(record.reviewedAt)], ['Người xử lý', record.reviewerId ? 'Quản trị viên #' + record.reviewerId : null]] : []),
      ]} />
      <ReviewFacts fields={[
        ['Khách hàng', row.customerName], ['Điện thoại', row.phone], ['Email', row.email],
      ]} />
      <ReviewFacts className="report-review-notes" fields={[
        ['Nội dung yêu cầu của khách hàng', row.content],
        ...(record?.reviewNote ? [['Ghi chú xử lý', record.reviewNote]] : []),
      ]} />
    </section>
    <section className="report-review-section">
      <h3>Thông tin trang trại</h3>
      <ReviewFacts fields={[
        ['Tên trang trại', content.farmName || null], ['Địa chỉ', content.address],
        ['Cây trồng chính', content.crop], ['Nguồn thông tin', verification[content.verification]],
      ]} />
      <ReviewFacts className="report-review-stats" fields={[
        ['Diện tích khai báo', ha(declared)], ['Diện tích tính từ bản đồ', ha(measured)],
        ['Số khu vực canh tác', zones.length], ['Tổng diện tích các khu vực', ha(zoneAreas.length ? zoneAreas.reduce((a, b) => a + b, 0) : null)],
      ]} />
      {differences.length > 0 && <ul>{differences.map(value => <li key={value}>{value}</li>)}</ul>}
      <ReviewFacts className="report-review-notes" fields={[
        ['Tình trạng trang trại', content.description], ['Nhu cầu giám sát', content.monitoringNeeds],
        ['Ghi chú khảo sát', content.notes], ['Thời gian lắp đặt mong muốn', content.requestedInstallationAt ? time(
          hasTimeZone(content.requestedInstallationAt) ? content.requestedInstallationAt : content.requestedInstallationAt + '+07:00') : null],
      ].filter(([, value]) => value)} />
    </section>
    <section className="report-review-section">
      <h3>Ảnh minh chứng khảo sát</h3>
      {images.length ? <div className="report-review-photos">{images.map((image, index) => {
        const src = `data:${image.contentType};base64,${image.dataBase64}`
        const label = `Ảnh minh chứng khảo sát ${index + 1}`
        return <button key={index} type="button" className="app-ui-button" aria-label={`Xem ${label.toLowerCase()}`}
          onClick={() => setPhoto({ src, label })}><img src={src} alt={label} /></button>
      })}</div> : <p>Chưa có ảnh minh chứng khảo sát.</p>}
      {photo && <ManagementDialog title={photo.label} className="report-review-photo-dialog" closeLabel="Đóng ảnh" onClose={() => setPhoto(null)}>
        <img src={photo.src} alt={photo.label} />
      </ManagementDialog>}
    </section>
    {admin && <section className="report-review-section">
      <h3>Ranh giới nông trại</h3>
      <ConsultationReportMap farm={content} zones={[]} selected="farm" readOnly summary />
      <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
    </section>}
    </>}
    {visible('zone') && <section className="report-review-section">
      <h3>{compactZones ? 'Khu vực canh tác' : 'Bản đồ và khu vực canh tác'}</h3>
      {compactZones ? <>
        {(content.boundary || zones.some(zone => zone.boundary)) && <button type="button" className="app-ui-button"
          onClick={() => setFarmMapOpen(true)}><Icon name="mapPin" size={16} /> Xem bản đồ trang trại</button>}
        {zones.length ? <ul className="report-review-zone-list">
          {zones.map(zone => <li key={zone.key}>
            <div>
              <strong><i className="report-zone-swatch" style={{ background: zoneColor(zone.key) }} />{zone.name || 'Khu vực'}</strong>
              <span>{[zone.crop, ha(polygonHa(zone.boundary) ?? number(zone.declaredAreaHa)),
                (zone.deviceRecommendations ?? []).reduce((sum, item) => sum + item.quantity, 0) + ' thiết bị'].filter(Boolean).join(' · ')}</span>
            </div>
            <button type="button" className="app-ui-button" aria-label={'Xem chi tiết · ' + zone.name}
              onClick={() => setReviewZone(zone)}>Xem chi tiết <Icon name="chevron" size={16} /></button>
          </li>)}
        </ul> : <p>Chưa có khu vực canh tác.</p>}
        {farmMapOpen && <ManagementDialog title="Bản đồ trang trại" className="report-review-zone-dialog" onClose={() => setFarmMapOpen(false)}>
          <div className="report-review-zone-dialog__body">
            <ConsultationReportMap farm={content} zones={zones} selected="farm" readOnly summary />
            <p>{boundaryLabel(content.boundary, content.fieldPoints, content.boundaryMethod)}</p>
            <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
          </div>
        </ManagementDialog>}
      </> : <>
      <ConsultationReportMap farm={content} zones={zones} selected={selected} onSelect={setSelected} readOnly summary
        devicePoints={admin ? (content.devicePoints ?? []).filter(point => point.zoneKey === selected).map(point => ({ ...point,
          label: zones.find(zone => zone.key === point.zoneKey)?.deviceRecommendations?.find(item =>
            item.publicContentId === point.publicContentId)?.sku ?? '#' + point.publicContentId })) : undefined} />
      <p>{boundaryLabel(content.boundary, content.fieldPoints, content.boundaryMethod)}</p>
      <BoundaryPointList shape={content} label="Tọa độ · Trang trại" />
      {zones.filter(zone => !admin || zone.key === selected).map(zone => <BoundaryPointList key={zone.key} shape={zone} label={'Tọa độ · ' + zone.name} />)}
      {admin && <ProposedDeviceMap content={content} products={products} zoneKey={selected} showMap={false} />}
      <DataTable caption="Tổng hợp khu vực" columns={zoneColumns} rows={zones} rowKey="key" vietnamese />
      </>}
      {reviewZone && (compactZones ? <ZoneReviewDialog key={reviewZone.key} zone={reviewZone}
        checks={draftChecks ?? record?.surveyChecks} content={content} products={products}
        onDevicePointsChange={onDevicePointsChange} devices={renderZoneDevices(reviewZone)} onClose={() => setReviewZone(null)} />
        : <ManagementDialog title={reviewZone.name} closeLabel="Đóng hộp thoại" onClose={() => setReviewZone(null)}>
        <ReviewFacts fields={[
          ['Cây trồng', reviewZone.crop], ['Giai đoạn sinh trưởng', reviewZone.growth],
          ['Diện tích', ha(polygonHa(reviewZone.boundary) ?? number(reviewZone.declaredAreaHa))],
          ['Địa hình', reviewZone.terrain?.trim()], ['Tình trạng canh tác', reviewZone.cropCondition], ['Mô tả khu vực', reviewZone.description],
          ['Nguồn điện', power[reviewZone.power]], ['Ghi chú nguồn điện', reviewZone.powerNotes],
          ['Nguồn thông tin', verification[reviewZone.verification]], ['Ghi chú kỹ thuật', reviewZone.notes],
          ['Chức năng đo', [...new Set((reviewZone.deviceRecommendations ?? []).flatMap(item =>
            productMeasurements(item.measurementsJson ? item : products.find(product => product.id === item.publicContentId))))].map(measurementLabel).join(', ')],
        ].filter(([, value]) => value)} />
        <BoundaryPointList shape={reviewZone} />
      </ManagementDialog>)}
    </section>}
    {visible('rental') && <section className="report-review-section">
      <h3>Đề xuất kỹ thuật</h3>
      <ReviewFacts className="report-review-stats" fields={[
        ['Tổng số khu vực', zones.length], ['Tổng số thiết bị', recommendations.reduce((sum, item) => sum + item.quantity, 0)],
        ['Tổng chi phí thuê dự kiến', formatVnd(totalCost)],
      ]} />
      {content.rentalMonths && <p>Thời hạn thuê của báo cáo: {content.rentalMonths} tháng</p>}
      {!compactZones && !!farmDevices?.devices?.length && <div className="report-review-zone-body">
        <h4>Thiết bị dùng chung cấp nông trại</h4>
        <p>Thời hạn thuê: {farmPricing?.rentalMonths ?? '—'} tháng · Thành tiền: {formatVnd(farmPricing?.rentalTotalVnd)}</p>
        <ul className="report-review-devices report-review-farm-devices" aria-label="Thiết bị dùng chung cấp nông trại">
          {farmDevices.devices.map(item => <li key={item.publicContentId}><div>
              <strong>{item.productName ?? item.sku}</strong>
              <p>Số lượng {item.quantity} · {formatVnd(item.monthlyRentVnd)}/tháng mỗi thiết bị</p>
            </div></li>)}
        </ul>
        <p>Bước duyệt phương án thiết bị cấp trang trại hiện chỉ khả dụng trong môi trường kiểm thử cô lập.</p>
      </div>}
      {!compactZones && <DataTable caption="Phương án thuê theo khu vực" rows={zones} rowKey="key" vietnamese columns={[
        { key: 'name', header: 'Khu vực', render: (name, zone) => <span><i className="report-zone-swatch"
          style={{ background: zoneColor(zone.key) }} />{name || 'Khu vực'}</span> },
        zoneColumns[3],
        { key: 'rentalMonths', header: 'Thời hạn thuê', render: months => months ? months + ' tháng' : '—' },
        { key: 'cost', header: 'Chi phí thuê', render: (_, zone) => <>{formatVnd(periodRental(zone))}
          {paidCropFlex(zone.cropFlexSnapshot) && <small className="report-zone-package">{cropFlexLabels[zone.cropFlexSnapshot.packageCode]}</small>}</> },
        { key: 'details', header: 'Chi tiết', render: (_, zone) => <button type="button" className="app-ui-button"
          aria-label={'Xem thiết bị · ' + zone.name} aria-expanded={deviceZoneKey === zone.key} onClick={() => setDeviceZoneKey(deviceZoneKey === zone.key ? null : zone.key)}>Xem thiết bị</button> },
      ]} />}
      {!compactZones && zones.filter(zone => zone.key === deviceZoneKey).map(renderZoneDevices)}
      {bySku.size > 0 && <><h4>Tổng hợp thiết bị theo SKU</h4>
        <DataTable caption="Tổng hợp thiết bị theo SKU" rows={[...bySku.values()]} vietnamese
          columns={[{ key: 'sku', header: 'SKU' }, { key: 'name', header: 'Tên thiết bị' }, { key: 'quantity', header: 'Tổng số lượng', align: 'end' }]} /></>}
      <p className="report-review-total">Tổng chi phí thuê dự kiến <strong>{formatVnd(totalCost)}</strong></p>
      {totalFees > 0 && <>
        <p className="report-review-total">Tổng phí đăng ký CropFlex <strong>{formatVnd(totalFees)}</strong></p>
        <p className="report-review-total">Tổng chi phí dự kiến <strong>{formatVnd(grandTotal)}</strong></p>
      </>}
    </section>}
    {admin && tab === 'history' && <section className="report-review-section">
      <h3>Phiên bản báo cáo</h3>
      {previous && <ReportRevisionChanges consultationId={row.id} previous={previous} content={content} />}
      <DataTable caption="Lịch sử báo cáo" rows={versions} rowKey="id" vietnamese columns={[
        { key: 'revision', header: 'Phiên bản', render: (revision, item) => <Link to={'/app/consultations/' + row.id +
          (inlineReport ? '?section=survey&reportId=' : '/survey/') + item.id}>
          Phiên bản {revision}</Link> },
        { key: 'status', header: 'Trạng thái', render: value => reportStatus[value] ?? 'Không xác định' },
        { key: 'submittedAt', header: 'Thời điểm gửi', render: value => value ? time(value) : '—' },
        { key: 'reviewNote', header: 'Ghi chú xử lý' },
      ]} />
    </section>}
    {visible('zone') && !!(draftChecks ?? record?.surveyChecks)?.length && <section className="report-review-section">
      <h3>Thông tin cần xác minh</h3>
      {zones.map(zone => <span key={zone.key} id={'report-verify-' + zone.key} />)}
      <VerificationTable clientPageSize={compactZones ? 5 : undefined}
        verification={{ checks: draftChecks ?? record?.surveyChecks, results: record?.approvedVerification?.results ?? [] }} />
    </section>}
    {admin && <nav className="report-review-tab-footer" aria-label="Chuyển mục báo cáo">
      {previousTab && <button type="button" className="app-ui-button" onClick={() => changeTabFromFooter(previousTab[0])}>
        ← {previousTab[1]}
      </button>}
      {nextTab && <button type="button" className="app-ui-button report-review-next" onClick={() => changeTabFromFooter(nextTab[0])}>
        {nextTab[1]} →
      </button>}
    </nav>}
  </div>
}
