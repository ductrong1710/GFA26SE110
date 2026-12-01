import EvidenceImages from './EvidenceImages'

export function PaperGroup({ label, images = [], onChange, onBusyChange }) {
  return <fieldset><legend>{label}</legend><EvidenceImages images={images} onChange={onChange} onBusyChange={onBusyChange} /></fieldset>
}
