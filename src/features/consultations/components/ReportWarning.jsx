import Icon from '../../../shared/components/Icon'

export function ReportWarning({ children, ...props }) {
  return <div className="online-report-warning" data-tone="warning" role="alert" {...props}>
    <Icon name="info" size={18} />
    <div>{children}</div>
  </div>
}
