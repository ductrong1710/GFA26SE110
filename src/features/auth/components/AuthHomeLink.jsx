import { Link } from 'react-router-dom'
import Icon from '../../../shared/components/Icon'
import '../styles/auth-entry.css'

export default function AuthHomeLink() {
  return <Link className="auth-home-link" to="/">
    <Icon name="home" size={20} />
    Quay về trang chủ
  </Link>
}

export function AccountBrand({ showHomeLink = true }) {
  return <div className="account-brand-group">
    <Link className="account-brand auth-wordmark" to="/" aria-label="Smart Farm trang chủ">
      <span className="wordmark-mark" aria-hidden="true"><i /><i /><i /></span>Smart Farm
    </Link>
    {showHomeLink && <AuthHomeLink />}
  </div>
}
