import { ConfigProvider } from 'antd'
import viVN from 'antd/locale/vi_VN'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { createBrowserRouter, RouterProvider } from 'react-router-dom'
import { ToastContainer } from 'react-toastify'
import 'react-toastify/dist/ReactToastify.css'
import './index.css'
import App from './App.jsx'
import { AuthProvider } from './context/AuthProvider'
import { APP_NAME } from './config/api'

if (APP_NAME) document.title = APP_NAME

const router = createBrowserRouter([{ path: '*', element: <>
  <AuthProvider><App /></AuthProvider>
  <ToastContainer position="top-right" autoClose={3000} newestOnTop closeOnClick={false} pauseOnFocusLoss />
</> }])

createRoot(document.getElementById('root')).render(<StrictMode><ConfigProvider locale={viVN}><RouterProvider router={router} /></ConfigProvider></StrictMode>)
