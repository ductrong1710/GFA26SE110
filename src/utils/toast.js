import { toast } from 'react-toastify'

export function showToast(type, message, options) {
  if (!message) return
  if (options === undefined) toast[type](message)
  else toast[type](message, options)
}
