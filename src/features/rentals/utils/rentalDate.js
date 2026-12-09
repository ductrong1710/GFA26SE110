const rentalDate = new Intl.DateTimeFormat('vi-VN', { dateStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh' })

export const dateOnly = value => value ? rentalDate.format(new Date(value)) : '—'
