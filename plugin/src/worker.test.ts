// End to end: the real worker over a mock Orca host, with a real WebSocket client acting as the
// tablet (Node's global WebSocket).
import { assert, mockHost, mountWorker, test } from 'orca/testing'
import { sign } from './pairing.ts'
import * as main from './worker.ts'

type Msg = Record<string, any>

function tablet(port: number) {
  const ws = new WebSocket(`ws://127.0.0.1:${port}/ws`)
  const inbox: Msg[] = []
  const waiters: ((m: Msg) => void)[] = []
  ws.addEventListener('message', (e) => {
    const msg = JSON.parse(String(e.data)) as Msg
    const waiter = waiters.shift()
    if (waiter) waiter(msg)
    else inbox.push(msg)
  })
  const next = (): Promise<Msg> =>
    inbox.length
      ? Promise.resolve(inbox.shift() as Msg)
      : new Promise((resolve, reject) => {
          const timer = setTimeout(() => reject(new Error('no message in 5 s')), 5000)
          waiters.push((m) => {
            clearTimeout(timer)
            resolve(m)
          })
        })
  /** Skips messages until one of type `t` arrives. */
  const until = async (t: string): Promise<Msg> => {
    for (;;) {
      const m = await next()
      if (m.t === t) return m
    }
  }
  const send = (m: Msg) => ws.send(JSON.stringify(m))
  const closed = new Promise<void>((resolve) => ws.addEventListener('close', () => resolve()))
  return { ws, next, until, send, closed }
}

const WORKSPACES = {
  workspaces: [
    { id: 'ws-1', kind: 'worktree', name: 'feature-x', project: 'Demo', projectId: 'p1', path: '/demo', branch: 'feature-x', hostId: 'local', status: { state: 'working', unread: false, terminalCount: 1, lastActivityAt: 1 } }
  ],
  truncated: false
}
const AGENTS = { agents: [{ terminalId: 'term-1', title: 'Build the thing', agent: 'claude', state: 'working', stateStartedAt: 10, sessionId: 's1', task: null }] }

test('pairs a tablet, streams sections, and guards replies', async () => {
  process.env.ORCA_CLI_COMMAND = '' // Never reach a real Orca from a test.
  const port = 48000 + Math.floor(Math.random() * 1000)
  const host = mockHost({
    settings: { port, bindAddress: '127.0.0.1', discovery: false, cliPath: 'Z:/no/such/orca.exe' },
    results: {
      'workspace.list': WORKSPACES,
      'agents.list': AGENTS,
      'project.list': { projects: [], truncated: false },
      'automation.list': { automations: [], truncated: false },
      'agent.listSessions': { sessions: [], truncated: false },
      'terminal.read': { lines: ['hello'], truncated: false },
      'terminal.sendText': { accepted: true }
    }
  })
  const worker = await mountWorker(main, { host, hooks: ['agent.tool.after'], events: ['agent.status.changed'] })
  try {
    const status = await worker.request('tabboard.status')
    assert.equal(status.listening, true, `server should listen: ${status.error}`)

    // Wrong code with pairing closed: refused and closed.
    const stranger = tablet(port)
    const challenge0 = await stranger.until('challenge')
    assert.equal(challenge0.v, 1)
    stranger.send({ t: 'pair', v: 1, deviceId: 'evil', deviceName: 'x', code: '000000' })
    assert.equal((await stranger.until('error')).code, 'pairing_closed')
    await stranger.closed

    // Pair for real.
    const opened = await worker.request('tabboard.pair.open')
    const code = opened.pairing?.code as string
    const t1 = tablet(port)
    await t1.until('challenge')
    t1.send({ t: 'pair', v: 1, deviceId: 'tab-1', deviceName: 'Galaxy Tab', code })
    const paired = await t1.until('paired')
    assert.equal(typeof paired.token, 'string')
    assert.equal((await t1.until('ready')).actionsAllowed, true)
    const snapshot = await t1.until('snapshot')
    assert.equal(snapshot.sections.server.serverName.length > 0, true)

    // Polling starts once a tablet is connected: agents arrive as a section.
    let agents: Msg
    do agents = await t1.until('section')
    while (agents.name !== 'agents' || !agents.data.some((a: Msg) => a.key === 't:term-1'))
    const agent = agents.data.find((a: Msg) => a.key === 't:term-1')
    assert.equal(agent.workspaceName, 'feature-x')

    // A read action works.
    t1.send({ t: 'action', id: 'r1', name: 'terminal.read', params: { terminalId: 'term-1', maxLines: 5 } })
    const read = await t1.until('result')
    assert.deepEqual([read.id, read.ok, read.data.lines], ['r1', true, ['hello']])

    // A reply to a working agent is refused...
    t1.send({ t: 'action', id: 'r2', name: 'agent.reply', params: { agentKey: 't:term-1', text: 'yes' } })
    const refused = await t1.until('result')
    assert.deepEqual([refused.ok, refused.error.code], [false, 'not_waiting'])

    // ...and accepted once Orca reports it blocked.
    await worker.emit('agent.status.changed', { workspaceId: 'ws-1', paneKey: 'pane-1', terminalId: 'term-1', state: 'blocked', receivedAt: Date.now() })
    assert.equal((await t1.until('activity')).item.tone, 'warning')
    t1.send({ t: 'action', id: 'r3', name: 'agent.reply', params: { agentKey: 't:term-1', text: 'yes' } })
    const accepted = await t1.until('result')
    assert.equal(accepted.ok, true, JSON.stringify(accepted.error))
    const sends = host.calls.filter((c) => c.method === 'terminal.sendText')
    assert.deepEqual(sends.at(-1)?.params, { terminalId: 'term-1', text: 'yes', enter: true })

    // Tool calls show up in the feed.
    await worker.hooks.fire('agent.tool.after', { agent: 'claude', workspaceId: 'ws-1', terminalId: 'term-1', tool: 'Bash', input: { command: 'dotnet test' } })
    let tool: Msg
    do tool = await t1.until('activity')
    while (tool.item.kind !== 'agent.tool')
    assert.equal(tool.item.detail, 'dotnet test')
    t1.ws.close()
    await t1.closed

    // Reconnect with the token: a signed nonce, no pairing.
    const t2 = tablet(port)
    const challenge = await t2.until('challenge')
    t2.send({ t: 'auth', v: 1, deviceId: 'tab-1', proof: sign(paired.token, challenge.nonce) })
    assert.equal((await t2.until('ready')).deviceId, 'tab-1')

    // Revoking drops it.
    await worker.request('tabboard.device.revoke', { deviceId: 'tab-1' })
    assert.equal((await t2.until('error')).code, 'revoked')
    await t2.closed

    // And its token no longer works.
    const t3 = tablet(port)
    const c3 = await t3.until('challenge')
    t3.send({ t: 'auth', v: 1, deviceId: 'tab-1', proof: sign(paired.token, c3.nonce) })
    assert.equal((await t3.until('error')).code, 'auth_failed')
    await t3.closed
  } finally {
    await worker.deactivate()
  }
})
