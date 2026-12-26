import { useEffect, useRef, useState } from 'react'
import { api } from '../../../shared/api'
import { showToast } from '../../../shared/utils/toast'
import { validateLatitude, validateLongitude } from '../../../shared/utils/geo'

const notFound = 'Không tìm thấy địa chỉ phù hợp. Vui lòng thử từ khóa khác.'
const noResponse = 'Dịch vụ tìm kiếm địa chỉ đang không phản hồi. Vui lòng thử lại.'
const connectionError = 'Không thể kết nối đến dịch vụ tìm kiếm. Vui lòng thử lại.'
const searchBusy = 'Dịch vụ tìm kiếm đang bận. Vui lòng thử lại sau.'
const missingPin = 'Không thể xác định vị trí từ liên kết này. Vui lòng sử dụng liên kết chia sẻ vị trí cụ thể.'
const invalidLink = 'Liên kết Google Maps không hợp lệ.'
const locationErrors = { 400: invalidLink, 422: missingPin, 504: noResponse, 502: connectionError }
const coordinatePair = /^([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)$/
const coordinatePrefix = /^[+-]?\d+(?:\.\d*)?\s*(?:,\s*[+-]?[\d.]*)?$/
const linkInput = /^(?:[a-z][a-z\d+.-]*:\/\/|(?:maps\.app\.goo\.gl|(?:www\.|maps\.)?google\.com(?:\.vn)?)\/)/i
const linkPrefix = /^(?:https?:|(?:www\.)?(?:maps\.app\.goo\.gl|(?:maps\.)?google\.com(?:\.vn)?))/i

export function useMapAddressSearch(readOnly, locate) {
  const searchInput = useRef(null)
  const searchForm = useRef(null)
  const searchTimer = useRef(null)
  const searchRequest = useRef(null)
  const [address, setAddress] = useState('')
  const [results, setResults] = useState([])
  const [searchError, setSearchError] = useState('')
  const [searching, setSearching] = useState(false)

  useEffect(() => {
    if (readOnly) return
    const handleOutside = event => {
      if (searchForm.current && !searchForm.current.contains(event.target)) closeSearch()
    }
    document.addEventListener('pointerdown', handleOutside)
    return () => {
      document.removeEventListener('pointerdown', handleOutside)
      cancelSearch()
    }
  }, [readOnly])

  async function search(query) {
    closeSearch()
    if (!query) { setSearchError('Vui lòng nhập địa chỉ cần tìm.'); return }
    const coordinates = query.match(coordinatePair)
    if (coordinates) {
      const [, lat, lng] = coordinates
      if (!validateLatitude(lat) || !validateLongitude(lng)) { setSearchError('Tọa độ không hợp lệ.'); return }
      locate(lat, lng)
      return
    }
    const sharedUrl = query.split(/\s+/).find(value => linkInput.test(value))
    const link = sharedUrl && (/^[a-z][a-z\d+.-]*:\/\//i.test(sharedUrl) ? sharedUrl : 'https://' + sharedUrl)
    if (!link && (query.length < 3 || query.length > 200)) {
      setSearchError('Vui lòng nhập từ 3 đến 200 ký tự để tìm địa chỉ.')
      return
    }
    setSearching(true)
    const controller = new AbortController()
    searchRequest.current = controller
    const timeout = window.setTimeout(() => controller.abort(), 8000)
    try {
      if (link) {
        const result = await api.request('/api/consultation-location/google-maps', {
          method: 'POST', body: { link },
          signal: controller.signal, toast: false,
        })
        if (searchRequest.current !== controller) return
        if (!validateLatitude(result?.latitude) || !validateLongitude(result?.longitude)) {
          setSearchError(missingPin)
          return
        }
        locate(result.latitude, result.longitude)
        showToast('success', 'Đã xác định vị trí từ liên kết Google Maps')
        return
      }
      const matches = await api.get('/api/consultation-location/search', { q: query }, controller.signal)
      if (searchRequest.current !== controller) return
      setResults(matches)
      if (!matches.length) setSearchError(notFound)
    } catch (error) {
      if (searchRequest.current === controller) {
        if (controller.signal.aborted || error.status === 504) setSearchError(noResponse)
        else if (link) setSearchError(locationErrors[error.status] || connectionError)
        else if (error.status === 503) setSearchError('Dịch vụ tìm địa chỉ chưa được cấu hình. Hãy liên hệ quản trị viên hoặc nhập tọa độ.')
        else setSearchError(error.status === 429 ? searchBusy : connectionError)
      }
    }
    finally {
      window.clearTimeout(timeout)
      if (searchRequest.current === controller) { searchRequest.current = null; setSearching(false) }
    }
  }

  function cancelSearch() {
    window.clearTimeout(searchTimer.current)
    searchTimer.current = null
    const pending = searchRequest.current
    searchRequest.current = null
    pending?.abort()
  }

  function closeSearch() {
    cancelSearch()
    setSearching(false)
    setResults([])
    setSearchError('')
  }

  function changeAddress(value, suggest = true) {
    closeSearch()
    setAddress(value)
    const query = value.trim()
    if (suggest && query.length >= 3 && query.length <= 200 && !coordinatePrefix.test(query) &&
      !linkPrefix.test(query) && !query.split(/\s+/).some(part => linkInput.test(part))) {
      searchTimer.current = window.setTimeout(() => search(query), 500)
    }
  }

  async function pasteAddress() {
    try {
      changeAddress((await navigator.clipboard.readText()).trim().slice(0, 2048))
    } catch {
      setSearchError('Chọn ô tìm kiếm và nhấn Ctrl + V để dán.')
    }
    searchInput.current?.focus()
  }

  return { address, results, searching, searchError, setSearchError, searchForm, searchInput,
    searchTimer, search, closeSearch, changeAddress, pasteAddress }
}
