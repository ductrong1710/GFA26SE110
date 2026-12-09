import Icon from '../../../shared/components/Icon'
import MapTool from './MapTool'

export default function MapAddressSearch({ state, showLocation }) {
  const { address, results, searching, searchError, searchForm, searchInput,
    searchTimer, search, closeSearch, changeAddress, pasteAddress } = state
  return <form className="online-map-search" ref={searchForm} onSubmit={event => {
    event.preventDefault()
    search(address.trim())
  }} onKeyDown={event => {
    if (event.key !== 'Escape' || !(searching || searchError || results.length || searchTimer.current)) return
    event.preventDefault()
    closeSearch()
    searchInput.current?.focus()
  }}>
    <div className="online-map-search-input">
      <Icon name="search" size={17} />
      <input type="search" aria-label="Tìm địa chỉ" placeholder="Nhập địa chỉ hoặc dán liên kết Google Maps..." ref={searchInput}
        value={address} maxLength={2048} autoComplete="off"
        onChange={event => changeAddress(event.target.value, !event.nativeEvent.isComposing)}
        onCompositionEnd={event => changeAddress(event.currentTarget.value)} />
      <MapTool icon="clipboard" label="Dán từ clipboard" onClick={pasteAddress} />
      {address && <MapTool icon="close" label="Xóa nội dung tìm kiếm" onClick={() => changeAddress('')} />}
      <button type="submit" className="app-ui-button app-ui-button--primary online-search-submit">Tìm kiếm</button>
    </div>
    {(searching || searchError) && <div className="online-search-feedback" role="status">
      {searching ? <><span className="online-search-spinner" aria-hidden="true" />Đang tìm địa chỉ…</> : searchError}
    </div>}
    {results.length > 0 && <ul aria-label="Địa chỉ gợi ý">{results.map(result => <li key={`${result.latitude},${result.longitude}:${result.address}`}>
      <button type="button" onClick={() => {
        showLocation(result.latitude, result.longitude, result.extent)
        changeAddress(result.address, false)
        searchInput.current?.focus()
      }}><Icon name="mapPin" size={16} /><span><strong>{result.name}</strong>{result.address}</span></button>
    </li>)}
      <li className="online-map-search-attribution"><a href="https://www.openstreetmap.org/copyright">© Những người đóng góp cho OpenStreetMap</a></li>
    </ul>}
  </form>
}
