import { calculatePolygonArea } from '../../../shared/utils/geo'

export const number = value => value === '' || value == null ? null : Number(value)

export const ha = value => value == null ? 'Chưa xác định' : Number(value).toLocaleString('vi-VN', { maximumFractionDigits: 4 }) + ' ha'

export const polygonHa = boundary => boundary ? calculatePolygonArea(boundary) / 10000 : null

export const zonesHa = zones => zones.reduce((sum, zone) => sum + (polygonHa(zone.boundary) ?? number(zone.declaredAreaHa) ?? 0), 0)

export const declaredHa = farm => farm.declaredArea == null || farm.declaredArea === '' ? null : Number(farm.declaredArea) / (farm.areaUnit === 'm2' ? 10000 : 1)
