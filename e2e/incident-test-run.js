import { expect } from '@playwright/test'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { dirname, join } from 'node:path'
import { assertIsolatedApi, restrictBrowserApi } from './test-isolation.js'

export const photo = {
  name: 'minh-chung.png', mimeType: 'image/png',
  buffer: Buffer.from('iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jCfoAAAAASUVORK5CYII=', 'base64'),
}

export async function signIn(context, email, origin, baseURL) {
  await restrictBrowserApi(context, baseURL, origin)
  const login = await context.request.post(origin + '/api/auth/login', {
    data: { email, password: process.env.SEED_ADMIN_PASSWORD },
  })
  expect(login.status()).toBe(200)
  const session = (await login.json()).data
  await context.addInitScript(value => localStorage.setItem('smartfarm.api.session', JSON.stringify(value)), session)
  return session
}

export async function assertIncidentTestRun(request, baseURL, origin) {
  await assertIsolatedApi(origin)
  const proxy = await request.get(baseURL + '/api/public-contacts')
  expect(proxy.headers()['x-smartfarm-test-run']).toBe(process.env.SMARTFARM_TEST_RUN_ID)
  const cluster = dirname(process.env.E2E_MAILBOX)
  expect(cluster).toMatch(/postgres-[a-f0-9]{32}$/)
  const port = readFileSync(join(cluster, 'data', 'postmaster.pid'), 'utf8').split(/\r?\n/)[3]
  expect(process.env.TEST_POSTGRES_CONNECTION?.startsWith(`Host=127.0.0.1;Port=${port};Database=postgres;Username=auth_test;`)).toBe(true)
  const database = process.env.E2E_PAID_FIXTURE === '1' ? process.env.E2E_TEST_DATABASE : 'postgres'
  if (process.env.E2E_PAID_FIXTURE === '1') expect(database).toMatch(/^farm_auth_tests_[a-f0-9]{16}$/)
  const password = /;Password=([^;]+);/.exec(process.env.TEST_POSTGRES_CONNECTION)[1]
  const query = sql => execFileSync(process.env.TEST_POSTGRES_PSQL,
    ['-XAt', '-h', '127.0.0.1', '-p', port, '-d', database, '-U', 'auth_test', '-v', 'ON_ERROR_STOP=1', '-f', '-'],
    { input: sql, encoding: 'utf8', windowsHide: true, env: { ...process.env, PGCLIENTENCODING: 'UTF8', PGPASSWORD: password } }).trim()
  expect(query("select current_database() || ':' || inet_server_port()")).toBe(database + ':' + port)
  return query
}
