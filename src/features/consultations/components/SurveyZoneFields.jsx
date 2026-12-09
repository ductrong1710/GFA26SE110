import { power, zoneCheckFields, observedZoneCheckKinds } from '../utils/reportVerification.js'
import { number } from '../utils/surveyArea.js'
import { Field, VerificationChoices, zoneFieldPlaceholders } from './SurveyReportFields.jsx'

export default function SurveyZoneFields({ zoneDraft, adjustment, allowedSources, surveyChannel, fieldErrors, changeZone, zoneNameRef }) {
  const observedZone = zoneDraft?.verification === 'ON_SITE_OBSERVED'
  const zoneFields = fields => fields.map(([name, label, type, options]) =>
    <Field key={name} {...{ name, label, type, options }} record={zoneDraft} change={changeZone} error={fieldErrors[name]} inputRef={name === 'name' ? zoneNameRef : undefined} placeholder={zoneFieldPlaceholders[name]} />)
  return <fieldset disabled={Boolean(adjustment)}><legend>Thông tin khu vực</legend><div className="online-report-fields">
    {zoneFields([['name', 'Tên khu vực'], ['crop', 'Loại cây trồng'],
      ['growth', 'Tuổi cây hoặc giai đoạn sinh trưởng'], ['description', 'Mô tả khu vực', 'textarea'],
      ['cropCondition', 'Tình trạng cây trồng', 'textarea'], ['verification', 'Nguồn thông tin', undefined, allowedSources], ['notes', 'Ghi chú kỹ thuật', 'textarea']])}
    {!zoneDraft.boundary && <div>
      {zoneFields([['declaredAreaHa', 'Diện tích dự kiến (ha)', 'number']])}
      {zoneDraft.declaredAreaHa != null && zoneDraft.declaredAreaHa !== '' &&
        (number(zoneDraft.declaredAreaHa) <= 0 || number(zoneDraft.declaredAreaHa) > 1e12) &&
        <p role="alert">Diện tích phải lớn hơn 0 và không vượt quá 10¹² ha.</p>}
    </div>}
    {zoneFields([['power', 'Nguồn điện', undefined, { '': 'Chọn tình trạng nguồn điện', ...power }], ['powerNotes', 'Ghi chú cấp nguồn', 'textarea']])}
  </div>
    {surveyChannel === 'ON_SITE' && <VerificationChoices fields={zoneCheckFields(zoneDraft)
      .filter(([kind]) => !observedZone || kind === 'name' || !observedZoneCheckKinds.includes(kind))}
      checks={zoneDraft.verifiedChecks ?? []} change={checks => changeZone('verifiedChecks', checks)}
      automatic={observedZone ? observedZoneCheckKinds : []} />}
  </fieldset>
}
