import { useState } from 'react'
import Icon from '../../../shared/components/Icon'

export function InventorySpecifications({ text }) {
  const [expanded, setExpanded] = useState(false)
  const lines = text?.split(/\r?\n/).filter(line => line.trim()) ?? []
  const pairs = lines.map(line => line.match(/^\s*(?:[-•]\s+)?([^:]+):\s*(\S.*)$/))
  return <section className="inventory-detail-specs">
    <div className="inventory-detail-specs-heading">
      <h2><Icon name="clipboard" size={17} /> Thông số kỹ thuật</h2>
      <button type="button" className="app-ui-button" aria-expanded={expanded} aria-controls="inventory-specifications"
        onClick={() => setExpanded(value => !value)}>
        {expanded ? 'Thu gọn' : 'Xem thông số'} <Icon name="chevron" size={14} />
      </button>
    </div>
    <div id="inventory-specifications" hidden={!expanded}>
      {lines.length > 0 && pairs.every(Boolean) ? <dl>{pairs.map(([, name, value], index) =>
        <div key={index}><dt>{name.trim()}</dt><dd>{value}</dd></div>)}</dl>
        : <p className="inventory-specifications-text">{text || 'Chưa có thông số kỹ thuật.'}</p>}
    </div>
  </section>
}
