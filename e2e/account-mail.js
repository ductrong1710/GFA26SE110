import { expect } from '@playwright/test'
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'

function unpack(message) {
  const split = message.indexOf('\n\n')
  if (split === -1) return []
  const header = message.slice(0, split).replace(/\n[\t ]+/g, ' ')
  const body = message.slice(split + 2)
  const boundary = header.match(/\bboundary="?([^";\s]+)"?/i)?.[1]
  if (boundary) {
    return body.split('--' + boundary).slice(1).filter(part => !part.startsWith('--'))
      .flatMap(part => unpack(part.trimStart()))
  }
  const type = header.match(/^Content-Type:\s*([^;\s]+)/im)?.[1] ?? 'text/plain'
  const encoding = header.match(/^Content-Transfer-Encoding:\s*(\S+)/im)?.[1].toLowerCase()
  const data = encoding === 'base64' ? Buffer.from(body, 'base64')
    : encoding === 'quoted-printable' ? Buffer.from(body.replace(/=\n/g, '').replace(/=([a-f0-9]{2})/gi,
      (_, value) => String.fromCharCode(parseInt(value, 16))), 'latin1')
      : Buffer.from(body)
  return [{ type, data }]
}

export function accountMessages(email) {
  const directory = process.env.E2E_MAILBOX
  if (!directory || process.env.SMARTFARM_AUTOMATED_TEST !== '1') throw new Error('Run with the isolated browser mailbox.')
  return readdirSync(directory).filter(name => name.endsWith('.eml')).sort()
    .map(name => readFileSync(join(directory, name), 'utf8').replace(/\r\n/g, '\n'))
    .filter(mail => mail.split('\n').includes('To: ' + email.toLowerCase()))
    .map(mail => {
      const parts = unpack(mail)
      return {
        plain: parts.find(x => x.type === 'text/plain')?.data.toString('utf8') ?? '',
        html: parts.find(x => x.type === 'text/html')?.data.toString('utf8'),
        logo: parts.find(x => x.type === 'image/png')?.data,
      }
    })
}

export function setupLink(mail) {
  return mail.plain.match(/https?:\/\/\S+\/dat-lai-mat-khau#setup=[a-fA-F0-9]{64}/)?.[0]
}

export async function waitForSetup(email) {
  await expect.poll(() => accountMessages(email).filter(setupLink).length, { timeout: 15000 }).toBe(1)
  return accountMessages(email).find(setupLink)
}

export async function completeFixtureAccount(email, password) {
  const link = new URL(setupLink(await waitForSetup(email)))
  const api = process.env.E2E_API_URL
  const expected = process.env.E2E_PAID_FIXTURE === '1' ? 'http://127.0.0.1:5192' : 'http://127.0.0.1:5179'
  if (link.origin !== expected || !['http://127.0.0.1:5189', 'http://127.0.0.1:5191'].includes(api)) {
    throw new Error('Expected an isolated account setup link.')
  }
  const response = await fetch(api + '/api/auth/reset-password', {
    method: 'POST', redirect: 'error', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ token: new URLSearchParams(link.hash.slice(1)).get('setup'), newPassword: password }),
  })
  expect(response.status).toBe(200)
}

export async function postFixtureAccount(request, url, options) {
  const { email, password, ...profile } = options.data
  const response = await request.post(url, { ...options, data: { email, ...profile } })
  if (response.status() === 201) await completeFixtureAccount(email, password)
  return response
}
