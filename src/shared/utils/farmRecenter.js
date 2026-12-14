import L from 'leaflet'

export function addFarmRecenter(map, bounds, maxZoom = 21) {
  const control = L.control({ position: 'topleft' })
  control.onAdd = () => {
    const button = L.DomUtil.create('button', 'farm-map-recenter-control leaflet-bar')
    button.type = 'button'
    button.setAttribute('aria-label', 'Về nông trại')
    button.title = 'Về nông trại'
    button.disabled = !bounds.isValid()
    button.innerHTML = '<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false"><circle cx="12" cy="12" r="7.25"/><circle cx="12" cy="12" r="2.3"/><path d="M12 1.75v3.1M12 19.15v3.1M1.75 12h3.1m14.3 0h3.1"/></svg>'
    L.DomEvent.disableClickPropagation(button)
    L.DomEvent.on(button, 'click', event => {
      L.DomEvent.stop(event)
      if (bounds.isValid()) map.fitBounds(bounds, { padding: [24, 24], maxZoom, animate: false })
    })
    return button
  }
  return control.addTo(map)
}
