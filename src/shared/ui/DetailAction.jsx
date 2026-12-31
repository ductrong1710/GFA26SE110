import { Link } from 'react-router-dom'
import Icon from '../components/Icon'
import './detail-action.css'

export default function DetailAction({ as: Element = 'button', className = '', ...props }) {
  const Control = props.to != null ? Link : Element
  return <Control type={Control === 'button' ? 'button' : undefined}
    className={`detail-action ${className}`.trim()} {...props}>
    Chi tiết <Icon name="chevron" size={14} />
  </Control>
}
