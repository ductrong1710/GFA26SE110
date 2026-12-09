export function Facts({ fields }) {
  return <dl className="consultation-dashboard__facts">{fields.map(([label, value]) =>
    <div key={label}><dt>{label}</dt><dd>{value ?? '—'}</dd></div>)}</dl>
}
