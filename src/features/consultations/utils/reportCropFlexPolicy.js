import { paidCropFlex } from '../../crop-management/utils/reportCropFlex'

export const staleCropFlex = (zone, policy) => paidCropFlex(zone?.cropFlex) &&
  Boolean(policy && zone.cropFlex.policyVersionId !== policy.policyVersionId)
