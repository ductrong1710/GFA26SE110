import { getErrorMessage } from '../../utils/errorMessage'

export default function ApiState({ loading, error, reload }) {
  if (loading) return <p role="status" className="operations-note">Đang tải dữ liệu...</p>
  if (error) return <div role="alert" className="management-error"><p>{getErrorMessage(error)}</p>{reload && <button type="button" className="app-ui-button" onClick={reload}>Thử lại</button>}</div>
  return null
}

