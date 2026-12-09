import { displayVietnameseTime } from '../../../shared/utils/display'

export const date = value => value ? displayVietnameseTime(value) : '—'
