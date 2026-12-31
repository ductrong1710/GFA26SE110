export const base = '/api/mf01/schedules'
export const pathFor = s => base + '/' + s.kind + '/' + s.id
export const allowed = (s, action) => s?.allowedActions?.includes(action)
export const staleMessage = 'Lịch hoặc phân công đã thay đổi. Hãy kiểm tra dữ liệu mới trước khi tiếp tục.'
