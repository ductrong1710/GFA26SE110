import { SectionCard } from '../../../shared/ui'
import { displayVietnameseTime, formatVnd } from '../../../shared/utils/display'

export function RentalRetrieval({ row, acceptance }) {
  const info = row.cancellation
  const groups = Map.groupBy(info?.serials ?? [], device => device.equipmentScope === 'FARM' ? 'FARM' : device.zoneId)
  return <SectionCard title="Đã hủy – Chờ thu hồi thiết bị">
    <p>Thiết bị đang chờ thu hồi tại {row.snapshot.farmName}.</p>
    {info && <>
      <h3>Thông tin hủy</h3>
      <dl className="rental-finance">
        <div><dt>Thời điểm hủy</dt><dd>{displayVietnameseTime(info.cancelledAt)}</dd></div>
        <div><dt>Kết quả liên hệ</dt><dd>{info.contactOutcome === 'DECLINED' ? 'Khách không còn nhu cầu thanh toán' : 'Không liên hệ được khách'}</dd></div>
        <div><dt>Lý do hủy</dt><dd className="rental-payment-reference">{info.reason}</dd></div>
      </dl>
      <h3>Thông tin tài chính</h3>
      <dl className="rental-finance">
        <div><dt>Tiền thuê chưa thanh toán</dt><dd>{formatVnd(row.balanceVnd)}</dd></div>
        <div><dt>Tiền cọc đã thu</dt><dd>{formatVnd(info.depositVnd)}</dd></div>
        {info.cropFlexVnd > 0 && <div><dt>Phí CropFlex đã thu</dt><dd>{formatVnd(info.cropFlexVnd)}</dd></div>}
      </dl>
      {info.forfeitureApplies && <p>{info.cropFlexVnd > 0
        ? 'Theo hợp đồng đã ký, các khoản cọc và phí CropFlex đã thu không được hoàn lại.'
        : 'Theo hợp đồng đã ký, tiền đặt cọc đã thu không được hoàn lại.'}</p>}
      {info.financialReviewRequired && <p role="status">Cần quản trị viên xử lý tài chính.</p>}
      <h3>Thông tin thu hồi</h3>
      <p>Phạm vi ghi lúc hủy · Yêu cầu #{info.retrievalRequestId} · {row.snapshot.farmName}</p>
      {[...groups].map(([zoneId, devices]) => <details key={zoneId ?? 'unknown'} className="rental-equipment-group">
        <summary>{zoneId === 'FARM' ? 'Thiết bị dùng chung cấp nông trại' :
          acceptance?.zones?.find(zone => zone.id === zoneId)?.name ?? 'Khu vực #' + (zoneId ?? '—')} · {devices.length} thiết bị</summary>
        <ul>{devices.map(device => {
          const name = acceptance?.devices?.find(item => item.serialId === device.stockSerialId)?.name
          return <li key={device.stockSerialId}>{name && <>{name} · </>}Số sê-ri <strong className="rental-payment-reference">{device.serial}</strong></li>
        })}</ul>
      </details>)}
    </>}
  </SectionCard>
}
