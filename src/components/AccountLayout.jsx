import { AccountBrand } from './AuthHomeLink'

export default function AccountLayout({ children, recovery = false }) {
  return <main className={recovery ? "account-screen account-screen--login auth-entry account-screen--recovery" : "account-screen account-screen--login auth-entry"}>
    <div className="account-card">
      <section className="account-form-panel">
        <AccountBrand />
        {children}
      </section>
      <aside className="account-visual" aria-label="UAV thu thập dữ liệu cảm biến trên nông trại">
        <img src="/images/auth/smart-farm-field-uav.png" alt="UAV bay trên cánh đồng nông trại thông minh" />
        <div className="account-visual-content">
          <span className="eyebrow">SMART FARM · MẠNG LƯỚI NÔNG TRẠI</span>
          <h2>Xin chào, nhà vườn!</h2>
          <p>Cùng kết nối cảm biến và chăm sóc cánh đồng thông minh hơn.</p>
        </div>
      </aside>
    </div>
  </main>
}
