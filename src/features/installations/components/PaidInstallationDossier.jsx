import { useMemo, useState } from 'react'
import { Link } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'
import ApiState from '../../../shared/components/ApiState'
import InstallationSurveySnapshot from './InstallationSurveySnapshot'
import ManagementDialog from '../../../shared/components/ManagementDialog'
import { DataTable, SectionCard } from '../../../shared/ui'

const accountLabels = { NEW: 'Chưa có tài khoản', EXISTING: 'Dùng tài khoản chủ nông trại hiện có', BLOCKED: 'Tài khoản cần được kiểm tra' }

export default function PaidInstallationDossier({ proposalId, onConfirmed, requestLink, accountActionOnly = false }) {
  const query = useApiQuery(`paid-installation-dossier:${proposalId}`, signal =>
    api.request(`/api/installation-dossiers/${proposalId}/paid`, { signal }))
  const [dialog, setDialog] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const data = query.data
  const needsConfirmation = data?.status === 'WAITING_CONFIRMATION' && !data.installationRequestId
  const surveyZones = useMemo(() => data?.zones.map(zone => ({
    ...data.survey.zones.find(x => x.key === zone.sourceZoneKey), surveyZoneId: zone.surveyZoneId,
  })) ?? [], [data])

  function open() {
    setError('')
    setDialog(true)
  }

  async function confirm(event) {
    event.preventDefault()
    if (busy || !needsConfirmation || data.accountStatus === 'BLOCKED') return
    setBusy(true)
    setError('')
    try {
      const result = await api.request(`/api/installation-dossiers/${proposalId}/confirm-paid`, { method: 'POST', retry: false,
        body: { expectedRevision: data.revision } })
      setDialog(false)
      query.reload()
      onConfirmed(result)
    } catch (err) { setError(err.message) }
    finally { setBusy(false) }
  }

  if (accountActionOnly) {
    if (query.error) return <ApiState vietnamese {...query} />
    if (!needsConfirmation || data.accountStatus === 'EXISTING') return null
    const canCreate = Boolean(data.email && data.accountStatus === 'NEW')
    return <SectionCard title="Tài khoản khách hàng" description={data.email}
      actions={canCreate && <button type="button" className="app-ui-button app-ui-button--primary" disabled={busy} onClick={confirm}>
        {busy ? 'Đang tạo tài khoản…' : 'Tạo tài khoản cho khách hàng'}
      </button>}>
      {canCreate
        ? <p>Hệ thống sẽ dùng email này để gửi hướng dẫn thiết lập tài khoản chủ nông trại và tạo yêu cầu lắp đặt.</p>
        : <p role="status">{data.email ? 'Email này chưa đủ điều kiện để cấp tài khoản chủ nông trại. Kiểm tra email và vai trò của tài khoản hiện có.' : 'Hồ sơ cần có email khách hàng để cấp tài khoản chủ nông trại.'}</p>}
      {error && <p role="alert">{error}</p>}
    </SectionCard>
  }

  return <SectionCard title="Hồ sơ lắp đặt" className="consultation-dossier">
    <ApiState vietnamese {...query} />
    {data && <div className="consultation-dossier__body">
      <p className="consultation-dossier__status" role="status">{needsConfirmation ? 'Đã nhận cọc nhưng hồ sơ lắp đặt chưa được xác nhận. Kiểm tra thông tin trước khi xác nhận thủ công.' : 'Đã xác nhận hồ sơ lắp đặt'}</p>
      <section>
        <h3>Thông tin khách hàng</h3>
        <DossierFacts fields={[
          ['Họ tên', data.customerName], ['Email', data.email || 'Chưa có email'],
          ['Số điện thoại', data.phone], ['Tài khoản', accountLabels[data.accountStatus]],
        ]} />
      </section>
      <section className="consultation-dossier__survey">
      <h3>Thông tin trang trại và khảo sát</h3>
      <InstallationSurveySnapshot survey={data.survey} zones={surveyZones} useReportMap />
      </section>
      <section>
      <h3>Phương án thuê theo khu vực</h3>
      {data.zones.map(zone => <section className="consultation-dossier__zone" key={zone.surveyZoneId}>
        <header><h4>{zone.name}</h4><span>{zone.rentalMonths} tháng · Tổng thuê <strong>{formatVnd(zone.rentalTotalVnd)}</strong></span></header>
        <DataTable vietnamese caption={'Thiết bị tại ' + zone.name} rows={zone.devices.map(({ snapshot, termTotalVnd }, index) => ({ ...snapshot, termTotalVnd, id: index }))} columns={[
          { key: 'productName', header: 'Thiết bị' },
          { key: 'sku', header: 'SKU', render: value => value || '—' },
          { key: 'quantity', header: 'Số lượng', align: 'end' },
          { key: 'monthlyRentVnd', header: 'Đơn giá thuê/tháng', align: 'end', render: formatVnd },
          ...(zone.devices.some(device => device.termTotalVnd != null)
            ? [{ key: 'termTotalVnd', header: 'Thành tiền', align: 'end', render: formatVnd }] : []),
        ]} />
        {zone.cropFlex?.enrollmentFeeVnd > 0 && <div className="consultation-dossier__cropflex">
          <h5>CropFlex</h5>
          <DossierFacts fields={[
            ['Gói', zone.cropFlex.packageCode], ['Phí', formatVnd(zone.cropFlex.enrollmentFeeVnd)],
            ['Hạn mức hỗ trợ', formatVnd(zone.cropFlex.supportLimitVnd)],
          ]} />
        </div>}
      </section>)}
      </section>
      <section>
      <h3>Chứng từ thanh toán PayOS</h3>
      <div className="consultation-dossier__payment">
      <section><h4>Chi tiết các khoản tiền</h4><DossierFacts fields={[
        ['Tổng tiền thuê', formatVnd(data.payment.rentalVnd)], ['Đặt cọc', formatVnd(data.payment.depositVnd)],
        ...(data.payment.cropFlexFeeVnd > 0 ? [['Phí CropFlex', formatVnd(data.payment.cropFlexFeeVnd)]] : []), ['Đã thanh toán', formatVnd(data.payment.amountPaidVnd)],
        ['Tiền thuê còn lại', formatVnd(data.payment.remainingVnd)],
      ]} /></section>
      <section><h4>Thông tin giao dịch và xác nhận</h4><DossierFacts fields={[
        ['Mã giao dịch', data.payment.orderCode],
        ['Thời điểm thanh toán', displayVietnameseTime(data.payment.paidAt)], ['Giữ kho', 'Đã xác nhận'],
        ['Lịch lắp đặt khách đề nghị', displayVietnameseTime(data.requestedInstallationAt)],
        ['Trang trại triển khai', data.farmId ? `${data.survey.farmName} (#${data.farmId})` : 'Sẽ tạo mới từ báo cáo đã duyệt'],
      ]} /></section>
      </div>
      </section>
      <div className="app-ui-actions consultation-dossier__actions">
      {data.installationRequestId
        ? <Link className="app-ui-button" to={requestLink?.(data.installationRequestId) ?? `/app/installation-requests/${data.installationRequestId}`}>Mở yêu cầu lắp đặt</Link>
        : needsConfirmation && <button type="button" className="app-ui-button app-ui-button--primary" disabled={data.accountStatus === 'BLOCKED'} onClick={open}>Xác nhận hồ sơ lắp đặt</button>}
      </div>
      {dialog && needsConfirmation && <ManagementDialog title="Xác nhận hồ sơ lắp đặt" onClose={() => setDialog(false)} closeDisabled={busy} closeLabel="Đóng">
        <form className="management-form" onSubmit={confirm}>
          <p>{data.accountStatus === 'NEW' ? 'Sẽ cấp tài khoản chủ nông trại.' : 'Sẽ sử dụng tài khoản chủ nông trại hiện có.'}</p>
          <p>Sẽ tạo trang trại và các khu vực mới từ báo cáo đã duyệt.</p>
          {error && <p role="alert">{error}</p>}
          <button type="submit" className="app-ui-button app-ui-button--primary" disabled={busy}>Xác nhận hồ sơ</button>
        </form>
      </ManagementDialog>}
    </div>}
  </SectionCard>
}

function DossierFacts({ fields }) {
  return <dl className="consultation-dossier__facts">{fields.map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
}
