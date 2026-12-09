import { Button } from 'antd'
import { Link, useHref, useLinkClickHandler } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'

export default function ConsultationButton({ className = 'consultation-trigger', pill = false }) {
  const destination = '/tu-van'
  const href = useHref(destination)
  const handleClick = useLinkClickHandler(destination)
  if (pill) return <Button
    className={className}
    shape="round"
    href={href}
    onClick={handleClick}
    icon={<Icon name="arrow" size={15} />}
    iconPlacement="end"
  >Tư vấn thiết bị</Button>

  return <Link className={className} to={destination}>Tư vấn thiết bị <Icon name="arrow" size={15} /></Link>
}
