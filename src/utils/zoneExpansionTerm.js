// Preview only. The approved quote uses the server's date, price snapshot and policy.
export function estimateExpansionTerm(expansion, now = new Date(), installationStart) {
  const date = new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Ho_Chi_Minh' })
  const requested = installationStart && !/(?:Z|[+-]\d{2}:\d{2})$/i.test(installationStart)
    ? new Date(installationStart + '+07:00') : new Date(installationStart || now)
  const start = new Date(date.format(requested > now ? requested : now) + 'T00:00:00Z')
  const contractEnd = new Date(date.format(new Date(expansion.contractEndsAt)) + 'T00:00:00Z')
  const dayMs = 86400000
  const atMonth = count => {
    const month = new Date(Date.UTC(start.getUTCFullYear(), start.getUTCMonth() + count, 1))
    const length = new Date(Date.UTC(month.getUTCFullYear(), month.getUTCMonth() + 1, 0)).getUTCDate()
    month.setUTCDate(Math.min(start.getUTCDate(), length))
    return month.getTime()
  }
  const availableMonths = (contractEnd.getUTCFullYear() - start.getUTCFullYear()) * 12 + contractEnd.getUTCMonth() - start.getUTCMonth()
  if (contractEnd <= start) return { numerator: 0, denominator: 1 }
  const end = expansion.months > availableMonths ? contractEnd
    : new Date(Math.min(contractEnd.getTime(), atMonth(expansion.months) + expansion.days * dayMs))
  let months = (end.getUTCFullYear() - start.getUTCFullYear()) * 12 + end.getUTCMonth() - start.getUTCMonth()
  if (atMonth(months) > end) months--
  const denominator = (atMonth(months + 1) - atMonth(months)) / dayMs
  return { numerator: months * denominator + (end - atMonth(months)) / dayMs, denominator }
}
