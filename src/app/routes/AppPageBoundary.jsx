import { Component } from 'react'
import Icon from '../../shared/components/Icon'
import '../../shared/styles/app-ui.css'

export function PageErrorState({ workspace = false }) {
  return <div className={`app-ui app-page-error${workspace ? '' : ' app-page-error--standalone'}`}>
    <section className="app-page-error__card" role="alert">
      <div className="app-page-error__illustration" aria-hidden="true">
        <span className="app-page-error__halo" />
        <span className="app-page-error__window"><i /><i /><i /></span>
        <span className="app-page-error__refresh"><Icon name="refresh" /></span>
      </div>
      <h1>Không thể tải nội dung</h1>
      <p className="app-page-error__message">Đã xảy ra sự cố khi hiển thị trang này. Vui lòng thử tải lại để tiếp tục công việc.</p>
      <button type="button" className="app-ui-button app-ui-button--primary app-page-error__reload"
        onClick={() => window.location.reload()}><Icon name="refresh" size={16} /> Tải lại trang</button>
      <p className="app-page-error__note">Các thay đổi chưa lưu có thể bị mất khi tải lại trang.</p>
    </section>
  </div>
}

// Keep workspace navigation available if a page render or lazy import fails.
export default class AppPageBoundary extends Component {
  state = { failed: false }

  static getDerivedStateFromError() { return { failed: true } }

  render() {
    if (!this.state.failed) return this.props.children
    return <PageErrorState workspace />
  }
}
