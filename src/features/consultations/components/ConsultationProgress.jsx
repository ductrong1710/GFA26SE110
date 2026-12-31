import { Dropdown } from 'antd'
import Icon from '../../../shared/components/Icon'

const toolIcons = { return: 'swap', end: 'close', farm: 'mapPin' }

export function ConsultationTools({ tools, activeTool, onSelect }) {
  const items = tools.map(({ value, label }) => ({
    key: value,
    label,
    icon: <Icon name={toolIcons[value]} size={17} />,
    danger: value === 'end',
  }))
  return <Dropdown trigger={['click']} placement="bottomRight" classNames={{ root: 'consultation-tool-menu' }}
    menu={{ items, onClick: ({ key }) => onSelect(activeTool === key ? '' : key) }}>
    <button type="button" className="app-ui-button consultation-more" aria-haspopup="menu">
      <Icon name="more" size={16} /> Thao tác khác <Icon name="down" size={14} />
    </button>
  </Dropdown>
}

const consultationPhases = ['Phân công', 'Tư vấn', 'Khảo sát', 'Phương án', 'Hồ sơ lắp đặt']

export function ConsultationProgress({ admin, phase, approved, closed, depositComplete }) {
  const phases = admin ? [...consultationPhases.slice(0, 4), 'Đặt cọc', consultationPhases[4]] : consultationPhases
  return <ol className={`consultation-dashboard__progress${admin ? ' consultation-dashboard__progress--admin' : ''}`} aria-label="Tiến độ tư vấn">
    {phases.map((label, index) => {
      const complete = admin && index === 4 ? depositComplete : index < phase || (index === phase && approved)
      const current = index === phase && !complete && !closed
      return <li key={label} data-state={complete ? 'complete' : current ? 'current' : 'upcoming'}
        aria-current={current ? 'step' : undefined}>
        <span className="consultation-dashboard__step" aria-hidden="true">{complete ? '✓' : index + 1}</span>
        {label}
        {complete && <span className="sr-only"> (đã qua)</span>}
      </li>
    })}
  </ol>
}
