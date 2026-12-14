// The tablet-facing server: plain HTTP for a quick reachability check, and WebSocket for the
// live protocol (src/wire.ts). Every connection must pair or authenticate before it sees data.
import { createServer, type IncomingMessage, type Server } from 'node:http'
import type { Duplex } from 'node:stream'
import { runAction, type ActionDeps } from './actions.ts'
import type { Collector } from './collector.ts'
import { newNonce, type DeviceRegistry } from './pairing.ts'
import { WsConnection, acceptUpgrade } from './ws.ts'
import { PROTOCOL_VERSION, parseClientMessage, type ErrorCode, type ServerMsg } from './wire.ts'

export const AUTH_TIMEOUT_MS = 15_000
export const HEARTBEAT_MS = 15_000
export const IDLE_LIMIT_MS = 45_000
export const MAX_CONNECTIONS = 16

export type ClientInfo = { deviceId: string; name: string; address: string; connectedAt: number }

type Client = {
  ws: WsConnection
  nonce: string
  deviceId: string | null
  name: string
  connectedAt: number
  authTimer: ReturnType<typeof setTimeout> | null
}

export type ServerDeps = {
  registry: DeviceRegistry
  collector: Collector
  actions: Omit<ActionDeps, 'collector'>
  identity: () => { serverId: string; serverName: string }
  log: (message: string) => void
  /** Called when the set of authenticated tablets changes. */
  onClientsChanged: (clients: ClientInfo[]) => void
}

export class TabBoardServer {
  private http: Server | null = null
  private readonly clients = new Set<Client>()
  private heartbeat: ReturnType<typeof setInterval> | null = null
  private readonly deps: ServerDeps
  port: number | null = null

  constructor(deps: ServerDeps) {
    this.deps = deps
    deps.collector.listener = {
      onSection: (name, data, rev) => this.broadcast({ t: 'section', name, data, rev }),
      onActivity: (item) => this.broadcast({ t: 'activity', item })
    }
  }

  get listening(): boolean {
    return this.http?.listening === true
  }

  connected(): ClientInfo[] {
    return [...this.clients]
      .filter((c) => c.deviceId)
      .map((c) => ({ deviceId: c.deviceId as string, name: c.name, address: c.ws.remoteAddress, connectedAt: c.connectedAt }))
  }

  start(port: number, host: string): Promise<void> {
    return new Promise((resolve, reject) => {
      const http = createServer((req, res) => {
        if (req.method === 'GET' && (req.url === '/' || req.url === '/tabboard')) {
          const { serverId, serverName } = this.deps.identity()
          res.writeHead(200, { 'content-type': 'application/json', 'cache-control': 'no-store' })
          res.end(JSON.stringify({ svc: 'tabboard', v: PROTOCOL_VERSION, serverId, name: serverName, ws: '/ws' }))
          return
        }
        res.writeHead(404, { 'content-type': 'text/plain' })
        res.end('Not found')
      })
      http.on('upgrade', (req: IncomingMessage, socket: Duplex) => this.onUpgrade(req, socket))
      http.once('error', reject)
      http.listen(port, host, () => {
        http.off('error', reject)
        http.on('error', (error) => this.deps.log(`TabBoard: server error: ${error.message}`))
        this.http = http
        this.port = port
        this.heartbeat = setInterval(() => this.beat(), HEARTBEAT_MS)
        resolve()
      })
    })
  }

  async stop(): Promise<void> {
    if (this.heartbeat) clearInterval(this.heartbeat)
    this.heartbeat = null
    for (const client of this.clients) client.ws.close(1001, 'server stopping')
    this.clients.clear()
    const http = this.http
    this.http = null
    this.port = null
    if (http) await new Promise<void>((resolve) => http.close(() => resolve()))
    this.changed()
  }

  /** Drops the connections of a device that was just revoked. */
  disconnectDevice(deviceId: string): void {
    for (const client of this.clients) {
      if (client.deviceId === deviceId) {
        this.send(client, { t: 'error', code: 'revoked', message: 'This tablet was removed in Orca' })
        client.ws.close(4001, 'revoked')
      }
    }
  }

  private onUpgrade(req: IncomingMessage, socket: Duplex): void {
    if (req.url !== '/ws') {
      socket.end('HTTP/1.1 404 Not Found\r\nConnection: close\r\n\r\n')
      return
    }
    if (this.clients.size >= MAX_CONNECTIONS) {
      socket.end('HTTP/1.1 503 Service Unavailable\r\nConnection: close\r\n\r\n')
      return
    }
    if (!acceptUpgrade(req, socket)) return
    const address = req.socket.remoteAddress ?? 'unknown'
    const client: Client = { ws: null as unknown as WsConnection, nonce: newNonce(), deviceId: null, name: '', connectedAt: Date.now(), authTimer: null }
    client.ws = new WsConnection(
      socket,
      {
        onText: (text) => void this.onMessage(client, text),
        onClose: () => {
          if (client.authTimer) clearTimeout(client.authTimer)
          const wasReady = client.deviceId !== null
          this.clients.delete(client)
          if (wasReady) this.changed()
        }
      },
      address
    )
    this.clients.add(client)
    client.authTimer = setTimeout(() => {
      if (!client.deviceId) this.fail(client, 'auth_failed', 'Took too long to authenticate')
    }, AUTH_TIMEOUT_MS)
    const { serverId, serverName } = this.deps.identity()
    this.send(client, { t: 'challenge', v: PROTOCOL_VERSION, serverId, serverName, nonce: client.nonce })
  }

  private async onMessage(client: Client, text: string): Promise<void> {
    const msg = parseClientMessage(text)
    if (!msg) {
      if (!client.deviceId) this.fail(client, 'bad_message', 'Unrecognised message')
      else this.send(client, { t: 'error', code: 'bad_message', message: 'Unrecognised message' })
      return
    }
    const { registry, collector } = this.deps

    if (!client.deviceId) {
      if (msg.t !== 'auth' && msg.t !== 'pair') return this.fail(client, 'bad_message', 'Authenticate first')
      if (msg.v !== PROTOCOL_VERSION) return this.fail(client, 'unsupported_version', `This TabBoard plugin speaks protocol ${PROTOCOL_VERSION}`)
      if (msg.t === 'pair') {
        const result = await registry.pair(msg.deviceId, msg.deviceName, msg.code)
        if (!result.ok) {
          const message =
            result.code === 'pairing_closed'
              ? 'Pairing is not open: press "Pair a tablet" in Orca\'s TabBoard panel'
              : result.code === 'too_many_devices'
                ? 'Too many tablets are paired; remove one in Orca first'
                : 'Wrong pairing code'
          return this.fail(client, result.code, message)
        }
        this.send(client, { t: 'paired', deviceId: msg.deviceId, token: result.token, serverId: this.deps.identity().serverId })
        this.deps.log(`TabBoard: paired ${msg.deviceName} (${client.ws.remoteAddress})`)
        return this.ready(client, msg.deviceId, msg.deviceName)
      }
      const ok = await registry.verify(msg.deviceId, client.nonce, msg.proof)
      if (!ok) return this.fail(client, 'auth_failed', 'This tablet is not paired with this PC any more')
      const device = (await registry.list()).find((d) => d.deviceId === msg.deviceId)
      await registry.touch(msg.deviceId)
      return this.ready(client, msg.deviceId, device?.name ?? 'Tablet')
    }

    switch (msg.t) {
      case 'resync':
        this.send(client, { t: 'snapshot', ...collector.snapshot() })
        return
      case 'action': {
        try {
          const data = await runAction({ ...this.deps.actions, collector }, msg.name, msg.params)
          this.send(client, { t: 'result', id: msg.id, ok: true, data })
          if (msg.name !== 'terminal.read') {
            collector.addActivity({
              kind: 'action',
              title: `${client.name}: ${msg.name}`,
              detail: null,
              workspaceId: typeof msg.params.workspaceId === 'string' ? msg.params.workspaceId : null,
              agentKey: typeof msg.params.agentKey === 'string' ? msg.params.agentKey : null,
              tone: 'accent'
            })
          }
        } catch (error) {
          const code = (error as { code?: string }).code ?? 'action_failed'
          const message = error instanceof Error ? error.message : String(error)
          this.send(client, { t: 'result', id: msg.id, ok: false, error: { code, message } })
        }
        return
      }
      default:
        this.send(client, { t: 'error', code: 'bad_message', message: 'Already authenticated' })
    }
  }

  private ready(client: Client, deviceId: string, name: string): void {
    if (client.authTimer) clearTimeout(client.authTimer)
    client.authTimer = null
    client.deviceId = deviceId
    client.name = name
    this.send(client, { t: 'ready', deviceId, actionsAllowed: this.deps.actions.actionsAllowed() })
    this.send(client, { t: 'snapshot', ...this.deps.collector.snapshot() })
    this.changed()
  }

  private fail(client: Client, code: ErrorCode, message: string): void {
    this.send(client, { t: 'error', code, message })
    client.ws.close(4000, code)
  }

  private send(client: Client, msg: ServerMsg): void {
    client.ws.sendText(JSON.stringify(msg))
  }

  private broadcast(msg: ServerMsg): void {
    const text = JSON.stringify(msg)
    for (const client of this.clients) if (client.deviceId) client.ws.sendText(text)
  }

  private beat(): void {
    for (const client of this.clients) {
      if (client.ws.idleMs > IDLE_LIMIT_MS) client.ws.close(1001, 'no answer to pings')
      else client.ws.ping()
    }
  }

  private changed(): void {
    const clients = this.connected()
    this.deps.collector.setActive(clients.length > 0)
    this.deps.onClientsChanged(clients)
  }
}
