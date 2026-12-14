// LAN discovery: while the server listens, a small JSON beacon is broadcast over UDP so the
// tablet can list this PC without typing an address. It carries no secrets.
import { createSocket, type Socket } from 'node:dgram'
import os from 'node:os'
import { DISCOVERY_PORT, PROTOCOL_VERSION, type Beacon } from './wire.ts'

export const BEACON_INTERVAL_MS = 2000

export type LanAddress = { address: string; broadcast: string; name: string }

/** IPv4 LAN addresses with their subnet broadcast, virtual adapters (WSL, Hyper-V, Docker) last. */
export function lanAddresses(interfaces = os.networkInterfaces()): LanAddress[] {
  const list: LanAddress[] = []
  for (const [name, entries] of Object.entries(interfaces)) {
    for (const e of entries ?? []) {
      if (e.family !== 'IPv4' || e.internal) continue
      const ip = e.address.split('.').map(Number)
      const mask = e.netmask.split('.').map(Number)
      const broadcast = ip.map((octet, i) => (octet | (~mask[i] & 255)) & 255).join('.')
      list.push({ address: e.address, broadcast, name })
    }
  }
  const virtual = (n: string) => /vEthernet|WSL|Hyper-V|docker|VirtualBox|VMware|Loopback|tailscale|ZeroTier/i.test(n)
  return list.sort((a, b) => Number(virtual(a.name)) - Number(virtual(b.name)))
}

export class DiscoveryBeacon {
  private socket: Socket | null = null
  private timer: ReturnType<typeof setInterval> | null = null
  private readonly info: () => Omit<Beacon, 'svc' | 'v' | 'addresses'>
  private readonly log: (message: string) => void

  constructor(info: () => Omit<Beacon, 'svc' | 'v' | 'addresses'>, log: (message: string) => void) {
    this.info = info
    this.log = log
  }

  start(): void {
    if (this.socket) return
    const socket = createSocket({ type: 'udp4', reuseAddr: true })
    socket.on('error', (error) => {
      this.log(`TabBoard: discovery beacon stopped: ${error.message}`)
      this.stop()
    })
    socket.bind(0, () => {
      socket.setBroadcast(true)
      this.send()
    })
    this.socket = socket
    this.timer = setInterval(() => this.send(), BEACON_INTERVAL_MS)
  }

  stop(): void {
    if (this.timer) clearInterval(this.timer)
    this.timer = null
    this.socket?.close()
    this.socket = null
  }

  private send(): void {
    const socket = this.socket
    if (!socket) return
    const addresses = lanAddresses()
    const beacon: Beacon = { svc: 'tabboard', v: PROTOCOL_VERSION, ...this.info(), addresses: addresses.map((a) => a.address) }
    const payload = Buffer.from(JSON.stringify(beacon))
    const targets = new Set(addresses.map((a) => a.broadcast))
    targets.add('255.255.255.255')
    for (const target of targets) {
      socket.send(payload, DISCOVERY_PORT, target, () => {
        /* A failed send on one adapter is not worth a log line every 2 s. */
      })
    }
  }
}
