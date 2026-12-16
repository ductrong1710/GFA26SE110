import { createContext, useContext } from 'react'
import { api } from '../../shared/api'
import { useApiQuery } from '../../shared/hooks/useApiQuery'
import { root } from './utils/inventoryCatalog'

export const CategoryContext = createContext(null)
export const categoryPath = root + '/categories'

export function useInventoryCategories(enabled = true) {
  const shared = useContext(CategoryContext)
  const local = useApiQuery('inventory-categories', signal => api.request(categoryPath, { signal }),
    enabled && !shared, 0, { keepDataOnReload: true })
  return shared ?? local
}
