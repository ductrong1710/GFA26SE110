export const dayKey = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh', year: 'numeric', month: '2-digit', day: '2-digit' })
export function calendarRows(data) {
  return [...(data?.fieldTrips ?? []),
    ...(data?.installations ?? []).filter(row => !row.hasFieldTrip).map(row => ({ ...row, key: 'installation:' + row.id })),
    ...(data?.services ?? []).map(row => ({ ...row, key: 'service:' + row.id }))].map(row => ({
    ...row, start: row.tripStartAt ?? row.scheduledAt, end: row.tripEndAt ?? row.calendarEndAt ?? row.endAt ?? row.scheduledAt,
  }))
}
export function rowsForDay(rows, key) {
  return rows.filter(row => Number.isFinite(Date.parse(row.start)) && Number.isFinite(Date.parse(row.end)) && dayKey.format(new Date(row.start)) <= key && dayKey.format(new Date(row.end)) >= key)
}
