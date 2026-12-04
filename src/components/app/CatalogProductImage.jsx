import { useEffect, useState } from 'react'
import { api } from '../../services/api'
import { useApiQuery } from '../../services/api/useApiQuery'

export default function CatalogProductImage({ product, inventory = false, imagePath }) {
  const [url, setUrl] = useState('')
  const path = imagePath ?? ((inventory ? '/api/admin/inventory/products/' : '/api/consultations/rental-catalog/') + product.id + '/image')
  const query = useApiQuery(path + ':' + product.revision, signal =>
    api.request(path, { signal, responseType: 'blob' }), product.hasImage)
  useEffect(() => {
    if (!query.data) return
    const objectUrl = URL.createObjectURL(query.data)
    setUrl(objectUrl)
    return () => URL.revokeObjectURL(objectUrl)
  }, [query.data])
  return product.hasImage && url ? <img src={url} alt="" width="56" height="56" style={{ objectFit: 'contain' }} /> : null
}
