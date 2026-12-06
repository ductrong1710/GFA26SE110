import { createServer } from 'node:net'
import { createInterface } from 'node:readline'
import { renameSync, writeFileSync } from 'node:fs'
import { join } from 'node:path'

const directory = process.env.E2E_MAILBOX
const port = Number(process.env.SMARTFARM_TEST_SMTP_PORT)
if (process.env.SMARTFARM_AUTOMATED_TEST !== '1' || port !== 5190 || !directory) {
  throw new Error('Start the mailbox through the disposable browser harness.')
}

let sequence = 0
async function receive(socket) {
  socket.setTimeout(15000, () => socket.destroy())
  socket.write('220 localhost test mailbox\r\n')
  let recipient = false
  let message
  const lines = createInterface({ input: socket, crlfDelay: Infinity })
  lines.on('error', () => socket.destroy())
  for await (const line of lines) {
    if (message && line !== '.') { message.push(line); continue }
    if (message) {
      const name = String(++sequence).padStart(8, '0') + '.eml'
      const temporary = join(directory, name + '.tmp')
      writeFileSync(temporary, message.join('\n'), { mode: 0o600, flag: 'wx' })
      renameSync(temporary, join(directory, name))
      message = undefined
      recipient = false
    } else if (line === 'DATA') {
      if (!recipient) { socket.write('503 Recipient required\r\n'); continue }
      message = []
      socket.write('354 Send message\r\n')
      continue
    } else if (line === 'QUIT') {
      socket.end('221 Bye\r\n')
      return
    } else if (/^(MAIL FROM:|RSET$)/i.test(line)) {
      recipient = false
    } else if (/^RCPT TO:/i.test(line)) {
      if (!/^RCPT TO:<[^<>@\s]+@(?:example\.com|[a-z0-9.-]+\.test)>$/i.test(line)) {
        socket.write('550 Use a reserved fixture address\r\n')
        continue
      }
      recipient = true
    } else if (!/^(EHLO |HELO |NOOP$)/i.test(line)) {
      socket.write('502 Command unavailable\r\n')
      continue
    }
    socket.write('250 OK\r\n')
  }
}

const server = createServer(socket => { receive(socket).catch(() => socket.destroy()) })
server.listen(port, '127.0.0.1', () => writeFileSync(join(directory, 'ready'), '', { flag: 'wx' }))
