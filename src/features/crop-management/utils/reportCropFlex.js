export const cropFlexLabels = {
  NONE: 'Không đăng ký CropFlex', BASIC: 'CropFlex Basic',
  STANDARD: 'CropFlex Standard', PREMIUM: 'CropFlex Premium',
}
export const paidCropFlex = choice => Boolean(choice && choice.packageCode !== 'NONE')
