import { session } from '../../../shared/api/session'

const prefix = 'smartfarm.material-draft:'
const drafts = new Map()
let identity = session.identity()
session.subscribe(() => {
  const next = session.identity()
  if (identity === next) return
  identity = next
  drafts.clear()
  try {
    for (const key of Object.keys(sessionStorage)) if (key.startsWith(prefix)) sessionStorage.removeItem(key)
  } catch { /* Storage can be unavailable. */ }
})

export function readDraft(key) {
  if (drafts.has(key)) return drafts.get(key)
  try { return JSON.parse(sessionStorage.getItem(prefix + key)) } catch { return null }
}

export function writeDraft(key, draft) {
  if (draft) drafts.set(key, draft)
  else drafts.delete(key)
  try {
    if (draft) sessionStorage.setItem(prefix + key, JSON.stringify(draft))
    else sessionStorage.removeItem(prefix + key)
  } catch { /* Keep the in-memory draft. */ }
}

export function parseSerials(text) {
  return text.split(/\r?\n/).map(code => code.trim()).filter(Boolean)
}

export function validateDraft(draft, catalog, selectingSerials) {
  const errors = {}
  if (!selectingSerials && !draft.reason.trim()) errors.reason = 'Nhập lý do đề nghị vật tư.'
  const products = new Set()
  const serials = new Set()
  draft.lines.forEach((line, i) => {
    if (selectingSerials) {
      const codes = parseSerials(line.codes)
      if (codes.length !== line.quantity) errors[i] = `Nhập đủ ${line.quantity} serial, mỗi dòng một mã.`
      else if (codes.some(code => code.length > 120 || /\p{Cc}/u.test(code))) errors[i] = 'Serial tối đa 120 ký tự và không chứa ký tự điều khiển.'
      for (const code of codes) {
        if (serials.has(code)) errors[i] = 'Mỗi serial chỉ được khai một lần.'
        serials.add(code)
      }
    } else {
      if (!catalog.some(p => p.productId === Number(line.productId))) errors[i] = 'Chọn SKU đang hoạt động.'
      else if (products.has(Number(line.productId))) errors[i] = 'Mỗi SKU chỉ xuất hiện một lần.'
      else if (!/^\d+$/.test(line.quantity) || Number(line.quantity) < 1 || Number(line.quantity) > 2147483647)
        errors[i] = 'Nhập số lượng nguyên từ 1 đến 2.147.483.647.'
      products.add(Number(line.productId))
    }
  })
  return errors
}
