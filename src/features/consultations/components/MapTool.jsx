import Icon from '../../../shared/components/Icon'

export default function MapTool({ icon, label, onClick, disabled, pressed }) {
  return <button type="button" className="online-map-tool" title={label} aria-label={label}
    onClick={onClick} disabled={disabled} aria-pressed={pressed}><Icon name={icon} size={18} /></button>
}
