import { formatVnd as formatLegacyVnd } from '../../../shared/utils/display'
import { validRentalMonths } from './surveySubmission'
import { cropFlexQuote, rentalAmount } from '../../crop-management/utils/reportCropFlex'

export const formatVnd = value => formatLegacyVnd(value).replace(/\s*VNĐ$/, ' ₫')

export const monthlyRental = zone => rentalAmount(zone.deviceRecommendations ?? [], 1)

export const periodRental = zone => zone.estimatedRentalTotalVnd != null && zone.cropFlexSnapshot
  ? zone.estimatedRentalTotalVnd : zone.expansionTerm ? cropFlexQuote(zone)?.rentalBaseVnd : (validRentalMonths(zone.rentalMonths) ? rentalAmount(zone.deviceRecommendations ?? [], zone.rentalMonths) : null)

export const rentalPriceChanged = (item, product) => item.monthlyRentVnd !== product.estimatedMonthlyRentVnd ||
  (item.priceRevision != null && product.revision != null && item.priceRevision !== product.revision)

export const proposedQuantity = (zones, id) => zones.flatMap(zone => zone.deviceRecommendations ?? [])
  .filter(item => item.publicContentId === id).reduce((sum, item) => sum + item.quantity, 0)
