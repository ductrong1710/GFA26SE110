import { Fragment } from 'react'
import { DatePicker } from 'antd'
import dayjs from 'dayjs'
import EvidenceImages from '../../../shared/components/EvidenceImages'
import { vietnamDateTimeInput } from '../../../shared/utils/display'
import { earliestInstallationMinute, disabledInstallationTime } from '../utils/installationDateInput.js'
import { farmChecks, farmCheckFields } from '../utils/reportVerification.js'
import { installationDate } from '../utils/surveySubmission.js'
import { Intake } from './ReportFacts.jsx'
import { farmFieldPlaceholders, Field, VerificationChoices } from './SurveyReportFields.jsx'

export default function SurveyFarmFields({ row, form, adjustment, expansion, surveyChannel, allowedSources,
  fieldErrors, change, validateSurveySelection, onReading }) {
  const FarmFields = adjustment ? 'fieldset' : Fragment
  const installationTime = vietnamDateTimeInput(installationDate(form?.requestedInstallationAt))
  return <FarmFields {...(adjustment ? { disabled: true, className: "online-report-fieldset" } : {})}>
    <Intake row={row} />
    {expansion ? <p>Ranh giới chính thức của trang trại và các khu vực hiện có được dùng để đối chiếu.</p> : <div className="online-report-fields">
      {[['farmName', 'Tên trang trại'], ['address', 'Địa chỉ trang trại'], ['declaredArea', 'Diện tích khai báo', 'number'],
        ['areaUnit', 'Đơn vị', undefined, { ha: 'ha', m2: 'm²' }], ['crop', 'Cây trồng chính'],
        ['verification', 'Nguồn thông tin', undefined, allowedSources],
        ...(surveyChannel !== 'ON_SITE' || form.isCropConversion ? [['description', 'Tình trạng trang trại', 'textarea']] : []),
        ['monitoringNeeds', 'Nhu cầu giám sát', 'textarea']].map(([name, label, type, options]) =>
        <Field key={name} {...{ name, label, type, options }} record={form} change={change} error={fieldErrors[name]} placeholder={farmFieldPlaceholders[name]} />)}
    </div>}
    <div className="online-report-fields">
      <label>Thời gian lắp đặt mong muốn
        <DatePicker className="online-report-installation-picker" size="large"
          data-report-field="requestedInstallationAt" aria-label="Thời gian lắp đặt mong muốn"
          aria-invalid={fieldErrors.requestedInstallationAt ? true : undefined}
          status={fieldErrors.requestedInstallationAt ? 'error' : undefined}
          disabled={Boolean(adjustment)} placeholder="Chọn ngày và giờ"
          format="DD/MM/YYYY HH:mm" showTime={{ format: 'HH:mm' }} showNow={false}
          disabledDate={date => date.isBefore(earliestInstallationMinute(), 'day')}
          disabledTime={disabledInstallationTime}
          value={installationTime ? dayjs(installationTime) : null}
          onChange={value => {
            const next = value?.format('YYYY-MM-DDTHH:mm') ?? ''
            if (!next || installationDate(next)?.getTime() > Date.now()) change('requestedInstallationAt', next)
          }} />
        {fieldErrors.requestedInstallationAt && <small className="online-field-error" role="alert">{fieldErrors.requestedInstallationAt}</small>}
      </label>
    </div>
    <EvidenceImages vietnamese surveyUpload={surveyChannel === 'ON_SITE'} images={form.images}
      validateSelection={surveyChannel === 'ON_SITE' ? validateSurveySelection : undefined}
      onChange={images => change('images', images)} onBusyChange={onReading} />
    {surveyChannel === 'ON_SITE' && !expansion && !form.isCropConversion &&
      <VerificationChoices fields={farmCheckFields(form)} checks={farmChecks(form)}
        change={checks => change('verifiedFarmChecks', checks)} />}
  </FarmFields>
}
