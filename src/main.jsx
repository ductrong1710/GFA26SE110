import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router-dom'
import { ConfigProvider } from 'antd'
import vietnameseLocale from 'antd/locale/vi_VN'
import dayjs from 'dayjs'
import 'dayjs/locale/vi'
import { ToastContainer } from 'react-toastify'
import 'react-toastify/dist/ReactToastify.css'
import './index.css'
import App from './App.jsx'
import { AuthProvider } from './app/providers/AuthProvider'
import { APP_NAME } from './app/config/api'
import { PageErrorState } from './app/routes/AppPageBoundary'

if (APP_NAME) document.title = APP_NAME
dayjs.locale('vi')

const viVN = vietnameseLocale.default ?? vietnameseLocale
const locale = {
  ...viVN,
  Empty: { ...viVN.Empty, description: 'Không có dữ liệu' },
  Table: { ...viVN.Table, emptyText: 'Không có dữ liệu' },
  Modal: { ...viVN.Modal, okText: 'Xác nhận', justOkText: 'Đóng' },
  Form: {
    ...viVN.Form,
    defaultValidateMessages: {
      ...viVN.Form.defaultValidateMessages,
      required: 'Vui lòng nhập thông tin này.',
    },
  },
}

const router = createBrowserRouter([{ path: '*', errorElement: <PageErrorState />, element: <>
  <AuthProvider><App /></AuthProvider>
  <ToastContainer position="top-right" autoClose={3000} newestOnTop closeOnClick={false} pauseOnFocusLoss
    ariaLabel="Thông báo (Alt+T)" closeButton={({ closeToast, theme }) =>
      <button type="button" className={`Toastify__close-button Toastify__close-button--${theme}`}
        aria-label="Đóng thông báo" onClick={event => { event.stopPropagation(); closeToast(true) }}>
        <svg aria-hidden="true" viewBox="0 0 14 16" width="14" height="16">
          <path d="M7 6.6 3.1 2.7 1.7 4.1 5.6 8l-3.9 3.9 1.4 1.4L7 9.4l3.9 3.9 1.4-1.4L8.4 8l3.9-3.9-1.4-1.4z" />
        </svg>
      </button>} />
</> }])

createRoot(document.getElementById('root')).render(<StrictMode>
  <ConfigProvider locale={locale}><RouterProvider router={router} /></ConfigProvider>
</StrictMode>)
