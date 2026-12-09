// With no explicit API URL, use the current origin and its /api proxy.
export function readApiConfig(env, origin) {
  const url = new URL(env.VITE_API_BASE_URL?.trim() || origin)
  if (!['https:', 'http:'].includes(url.protocol) || url.username || url.password || url.search || url.hash) {
    throw new Error('VITE_API_BASE_URL must be an HTTP(S) API URL without credentials, query, or fragment.')
  }
  const timeout = Number(env.VITE_API_TIMEOUT || 10_000)
  if (!Number.isSafeInteger(timeout) || timeout <= 0) throw new Error('VITE_API_TIMEOUT must be a positive integer in milliseconds.')
  return { baseUrl: url.href.replace(/\/+$/, ''), timeout }
}

const config = readApiConfig(import.meta.env, globalThis.location.origin)
export const API_BASE_URL = config.baseUrl
export const API_TIMEOUT = config.timeout
export const APP_NAME = import.meta.env.VITE_APP_NAME?.trim()
