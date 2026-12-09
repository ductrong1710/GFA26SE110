import { session } from '../../../shared/api/session'

// Like incident drafts, placement drafts belong to the current login. Keeping them
// outside the route preserves browser history navigation without persisting GPS to disk.
const drafts = new Map()
let identity = session.identity()
session.subscribe(() => {
  const next = session.identity()
  if (identity === next) return
  identity = next
  drafts.clear()
})

export const loadPlacementDraft = key => drafts.get(key)
export const savePlacementDraft = (key, value) => drafts.set(key, value)
export const clearPlacementDraft = key => drafts.delete(key)
