import L from 'leaflet'

export const CONSULTATION_MAX_ZOOM = 22
export const SATELLITE_NATIVE_ZOOM = 18

const fallbackLevels = 3
const cacheLimit = 512

function loadImage(url) {
  return new Promise(resolve => {
    const image = new Image()
    const timer = setTimeout(() => settle(false), 6000)
    function settle(loaded) {
      clearTimeout(timer)
      image.onload = image.onerror = null
      if (!loaded) image.removeAttribute('src')
      resolve(loaded ? image : null)
    }
    image.onload = () => settle(true)
    image.onerror = () => settle(false)
    image.src = url
  })
}

export function consultationSatelliteLayer(url, attribution) {
  // Esri's blankTile flag makes missing imagery fail image decoding instead of returning a gray image.
  const cache = new Map()
  function getImage(x, y, z) {
    const key = [z, y, x].join('/')
    if (cache.has(key)) return cache.get(key)
    if (cache.size >= cacheLimit) cache.delete(cache.keys().next().value)
    const image = loadImage(L.Util.template(url, { x, y, z }) + '?blankTile=false')
    cache.set(key, image)
    return image
  }

  const layer = L.gridLayer({
    attribution, maxNativeZoom: SATELLITE_NATIVE_ZOOM, maxZoom: CONSULTATION_MAX_ZOOM,
    keepBuffer: 3, updateWhenIdle: true, updateWhenZooming: false,
  })
  const unloaded = new WeakSet()
  layer.on('tileunload', ({ tile }) => unloaded.add(tile))
  layer.createTile = function createTile(coords, done) {
    const tile = document.createElement('canvas')
    const size = layer.getTileSize()
    tile.width = size.x
    tile.height = size.y
    const context = tile.getContext('2d')

    async function paint() {
      if (!context) return false
      for (let depth = 0; depth <= Math.min(fallbackLevels, coords.z); depth++) {
        const scale = 2 ** depth
        const x = Math.floor(coords.x / scale)
        const y = Math.floor(coords.y / scale)
        const image = await getImage(x, y, coords.z - depth)
        if (unloaded.has(tile)) return false
        if (!image) continue
        // The target tile occupies one quadrant of its parent (or a smaller cell of an ancestor).
        const width = image.naturalWidth / scale
        const height = image.naturalHeight / scale
        context.drawImage(image, (coords.x - x * scale) * width, (coords.y - y * scale) * height,
          width, height, 0, 0, size.x, size.y)
        tile.dataset.sourceZoom = String(coords.z - depth)
        return true
      }
      return false
    }

    paint().then(available => {
      if (!unloaded.has(tile)) done(available ? null : new Error('Satellite tile unavailable'), tile)
    }).catch(error => {
      if (!unloaded.has(tile)) done(error, tile)
    })
    return tile
  }
  return { layer, retry: () => { cache.clear(); layer.redraw() } }
}
