import { useState } from 'react'
import { Alert, Button, Checkbox, ConfigProvider, Input, Radio } from 'antd'
import { Link, useNavigate, useParams } from 'react-router-dom'
import { api } from '../../../shared/api'
import { useApiQuery } from '../../../shared/hooks/useApiQuery'
import Breadcrumb from '../../../shared/components/Breadcrumb'
import ApiState from '../../../shared/components/ApiState'
import { SectionCard } from '../../../shared/ui'
import '../styles/allocation.css'

export default function StockDiscrepancyPage() {
  const { jobId, reportId } = useParams()
  const back = '/app/installation-jobs/' + jobId
  const path = '/api/installation-jobs/' + jobId + '/stock-preparation'
  const valid = [jobId, reportId].every(id => /^[1-9][0-9]*$/.test(id))
  const query = useApiQuery(path, signal => api.request(path, { signal }), valid)
  const view = query.data
  const active = view?.report?.status === 'Allocated' && String(view.report.id) === reportId && !view.receivedAt
  return <>
    <Breadcrumb parents={[{ to: '/app/installation-jobs', label: 'Công việc lắp đặt' },
      { to: back, label: 'Công việc #' + jobId }]} current="Báo thiếu hoặc hỏng tại kho" />
    <SectionCard title="Báo thiếu hoặc hỏng tại kho">
      <ApiState vietnamese {...query} />
      {(!valid || (view && !active)) && <p role="alert">Phiếu không còn ở trạng thái chờ nhận. Hãy kiểm tra lại yêu cầu cấp phát.</p>}
      {active && !query.error
        ? <IssueForm key={path + '/' + reportId} {...{ view, path, back }} />
        : <Link className="app-ui-button" to={back}>Về công việc</Link>}
    </SectionCard>
  </>
}

function IssueForm({ view, path, back }) {
  const navigate = useNavigate()
  const [draft, setDraft] = useState(new Map())
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const { report } = view
  const selected = [...draft].filter(([, row]) => row.checked)
  const ready = selected.length > 0 && selected.every(([, row]) => row.kind && row.note?.trim())
  function update(code, patch) {
    setDraft(prev => new Map(prev).set(code, { ...prev.get(code), ...patch }))
  }
  async function submit(event) {
    event.preventDefault()
    if (busy || !ready) return
    setBusy(true)
    setError('')
    try {
      const items = selected.map(([serial, row]) => ({ serial, reason: row.kind + ' · ' + row.note.trim() }))
      await api.request(path + '/discrepancy', { method: 'POST', retry: false,
        body: { reportId: report.id, expectedRevision: view.jobRevision, items } })
      navigate(back, { replace: true })
    } catch (err) { setError(err.message); setBusy(false) }
  }
  return <ConfigProvider theme={{ token: { colorPrimary: '#176346', colorPrimaryHover: '#114b35' } }}>
    <form className="pickup-form" onSubmit={submit}>
      <div><strong>{view.farmName} · Yêu cầu cấp phát #{report.id}</strong>
        <p>Chọn các mã cần đối soát. Với mỗi mã, chọn Thiếu hoặc Hỏng và mô tả tình trạng thực tế.</p></div>
      {report.entries.map(entry => {
        const type = view.types.find(t => t.id === entry.typeId)
        const line = view.requirements.find(l => l.lineId === entry.proposalLineId)
        const location = line?.equipmentScope === 'FARM' ? 'Toàn nông trại' : line?.zoneName
        return <section key={entry.proposalLineId ?? 'spare-' + entry.typeId}>
          <h3>{type?.name} · {type?.sku} · {line ? 'Chính' : 'Dự phòng'}{location && ' · ' + location}</h3>
          {entry.serials.map(code => {
            const row = draft.get(code) ?? {}
            return <div className="pickup-row" key={code} data-selected={!!row.checked}>
              <Checkbox disabled={busy} checked={!!row.checked} onChange={e => update(code, { checked: e.target.checked })}>
                <code>{code}</code>
              </Checkbox>
              {row.checked && <>
                <Radio.Group optionType="button" buttonStyle="solid" options={['Thiếu', 'Hỏng']}
                  disabled={busy} value={row.kind} onChange={e => update(code, { kind: e.target.value })} />
                <Input.TextArea autoSize={{ minRows: 1, maxRows: 4 }} aria-label={'Tình trạng ' + code}
                  placeholder="Mô tả tình trạng thực tế" maxLength={792} disabled={busy}
                  value={row.note ?? ''} onChange={e => update(code, { note: e.target.value })} />
              </>}
            </div>
          })}
        </section>
      })}
      {error && <Alert type="error" title={error} />}
      <footer><strong>Đã chọn {selected.length} thiết bị</strong>
        <Button disabled={busy} onClick={() => navigate(back)}>Hủy</Button>
        <Button type="primary" htmlType="submit" loading={busy} disabled={!ready}>Gửi báo cáo sự cố</Button>
      </footer>
    </form>
  </ConfigProvider>
}
