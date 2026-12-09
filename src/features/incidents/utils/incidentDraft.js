import { session } from '../../../shared/api/session'

const prefix = 'smartfarm.incident-draft:'
const drafts = new Map()
let identity = session.identity()

session.subscribe(() => {
  const next = session.identity()
  if (identity === next) return
  identity = next
  drafts.clear()
  try {
    for (const key of Object.keys(sessionStorage)) {
      if (key.startsWith(prefix)) sessionStorage.removeItem(key)
    }
  } catch { /* Storage may be unavailable. */ }
})

export function loadIncidentDraft(key) {
  if (drafts.has(key)) return drafts.get(key)
  let saved
  try { saved = JSON.parse(sessionStorage.getItem(prefix + key)) } catch { /* Start with the form defaults. */ }
  return saved ? { ...saved, images: [], missingImages: saved.imageCount || 0 } : null
}

export function saveIncidentDraft(key, draft) {
  drafts.set(key, draft)
  const { images, missingImages, ...fields } = draft
  try {
    sessionStorage.setItem(prefix + key, JSON.stringify({ ...fields, imageCount: images.length + missingImages }))
  } catch { /* The in-memory draft remains available in this tab. */ }
}

export function clearIncidentDraft(key) {
  drafts.delete(key)
  try { sessionStorage.removeItem(prefix + key) } catch { /* Storage may be unavailable. */ }
}

export async function incidentSubmission(body, images, previous, previousImages) {
  const signature = JSON.stringify(body)
  const imageTypes = images.map(image => image.contentType).join(',')
  // Persist only digests. Image bytes stay in the tab's memory.
  const hashes = crypto.subtle ? await Promise.all(images.map(async image => {
    const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(image.dataBase64))
    return hex(new Uint8Array(digest))
  })) : null
  if (previous?.signature === signature && previous.imageTypes === imageTypes) {
    const sameImages = hashes && previous.hashes
      ? hashes.every((value, index) => previous.hashes[index] === value)
      : !previousImages || images.every((image, index) => previousImages[index]?.dataBase64 === image.dataBase64)
    // After a reload without Web Crypto, retry with the old key and let the API verify the bytes.
    if (sameImages) return previous
  }
  return { signature, imageTypes, hashes, key: hex(crypto.getRandomValues(new Uint8Array(16))) }
}

function hex(bytes) {
  return Array.from(bytes, byte => byte.toString(16).padStart(2, '0')).join('')
}
