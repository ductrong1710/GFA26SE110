export default function ApiState({ loading, error, reload }) {
  if (loading) return <p role="status" className="operations-note">Đang tải…</p>
  if (error) return <div role="alert" className="management-error"><p>{error.message}</p>{reload && <button type="button" className="app-ui-button" onClick={reload}>Thử lại</button>}</div>
  return null
}

