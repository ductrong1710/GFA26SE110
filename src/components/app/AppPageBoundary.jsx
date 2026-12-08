import { Component } from 'react'
import { Link } from 'react-router-dom'
import { EmptyState } from './ui'

// Keep workspace navigation available if a page render or lazy import fails.
export default class AppPageBoundary extends Component {
  state = { failed: false }

  static getDerivedStateFromError() { return { failed: true } }

  render() {
    if (!this.state.failed) return this.props.children
    return <div role="alert"><EmptyState title="Không thể hiển thị trang này"
      description="Quay về tổng quan hoặc tải lại trang. Tải lại sẽ bỏ các thay đổi chưa lưu và giữ phiên đăng nhập."
      actions={<><button className="app-ui-button" onClick={() => window.location.reload()}>Tải lại trang</button>
        <Link className="app-ui-button" to="/app/dashboard">Về trang tổng quan</Link></>} /></div>
  }
}
