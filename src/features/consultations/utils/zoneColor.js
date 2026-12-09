const colors = ['#36c4eb', '#ffae58', '#c2a2ff', '#f278a8', '#b5d75b', '#ffda61', '#51d3bb', '#91acff']
export const zoneColor = key => colors[Array.from(String(key)).reduce((hash, char) => (hash * 31 + char.charCodeAt(0)) >>> 0, 0) % colors.length]
