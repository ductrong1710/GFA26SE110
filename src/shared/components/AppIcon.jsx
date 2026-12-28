import Icon from './Icon'

const paths = {
  route: <><circle cx="5" cy="5" r="2" /><circle cx="19" cy="19" r="2" /><path d="M7 5h8.5a3.5 3.5 0 0 1 0 7h-7a3.5 3.5 0 0 0 0 7H17" /></>,
  devices: <><rect x="3" y="4" width="18" height="16" rx="2" /><path d="M3 12h18M7 8h.01M7 16h.01M13 8h4m-4 8h4" /></>,
  inventory: <><rect x="3" y="4" width="18" height="5" rx="1" /><path d="M5 9v10a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V9m-9 4h4" /></>,
  database: <><ellipse cx="12" cy="5" rx="8" ry="3" /><path d="M4 5v14c0 4 16 4 16 0V5M4 12c0 4 16 4 16 0" /></>,
  mission: <><circle cx="5" cy="6" r="2" /><circle cx="19" cy="18" r="2" /><path d="M7 6h8a4 4 0 0 1 0 8H9a2 2 0 0 0 0 4h8" /></>,
  lock: <><rect x="5" y="10" width="14" height="11" rx="2" /><path d="M8 10V7a4 4 0 0 1 8 0v3m-4 5v2" /></>,
  users: <><circle cx="9" cy="8" r="3" /><path d="M3 21v-2a6 6 0 0 1 12 0v2M16 5a3 3 0 0 1 0 6m2 4a5 5 0 0 1 3 4v2" /></>,
  logout: <><path d="M10 4H4v16h6m4-12 4 4-4 4m-6-4h12" /></>,
}

export default function AppIcon({ name, size = 20 }) {
  return paths[name]
    ? <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>
    : <Icon name={name} size={size} />
}

