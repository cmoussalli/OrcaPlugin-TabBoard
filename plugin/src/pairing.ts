// Paired tablets. Pairing is opened by a person in Orca's TabBoard panel: it shows a 6-digit code
// for two minutes, the tablet sends it once, and gets back a random device token. From then on
// the tablet proves that token by signing each connection's nonce (HMAC-SHA256), so the token
// itself never crosses the network again. Tokens live in the plugin's encrypted secrets.
import { createHmac, randomBytes, randomInt, timingSafeEqual } from 'node:crypto'
import type { JsonValue, SecretsApi, StorageApi } from 'orca/host'

export const PAIRING_TTL_MS = 120_000
export const MAX_PAIR_ATTEMPTS = 5
export const MAX_DEVICES = 10

export type Device = { deviceId: string; name: string; pairedAt: number; lastSeenAt: number | null }
export type PairingWindow = { code: string; expiresAt: number }
export type PairResult = { ok: true; token: string } | { ok: false; code: 'pairing_closed' | 'pairing_failed' | 'too_many_devices' }

const DEVICES_KEY = 'devices'
const tokenKey = (deviceId: string) => `token:${deviceId}`

export function sign(token: string, nonce: string): string {
  return createHmac('sha256', token).update(nonce).digest('hex')
}

export function newNonce(): string {
  return randomBytes(24).toString('base64url')
}

function sameHex(a: string, b: string): boolean {
  if (a.length !== b.length || !/^[0-9a-f]+$/i.test(a)) return false
  return timingSafeEqual(Buffer.from(a, 'hex'), Buffer.from(b, 'hex'))
}

function isDevice(value: JsonValue): value is Device & { [k: string]: JsonValue } {
  return (
    !!value &&
    typeof value === 'object' &&
    !Array.isArray(value) &&
    typeof value.deviceId === 'string' &&
    typeof value.name === 'string' &&
    typeof value.pairedAt === 'number'
  )
}

export type RegistryDeps = {
  storage: StorageApi
  secrets: SecretsApi
  now?: () => number
  /** For tests: the next pairing code. */
  makeCode?: () => string
}

export class DeviceRegistry {
  private window: (PairingWindow & { attempts: number }) | null = null
  private readonly storage: StorageApi
  private readonly secrets: SecretsApi
  private readonly now: () => number
  private readonly makeCode: () => string
  /** Called after any change to the device list or the pairing window. */
  onChange: () => void = () => {}

  constructor(deps: RegistryDeps) {
    this.storage = deps.storage
    this.secrets = deps.secrets
    this.now = deps.now ?? Date.now
    this.makeCode = deps.makeCode ?? (() => String(randomInt(0, 1_000_000)).padStart(6, '0'))
  }

  async list(): Promise<Device[]> {
    const raw = await this.storage.get(DEVICES_KEY)
    if (!Array.isArray(raw)) return []
    return raw.filter(isDevice).map((d) => ({
      deviceId: d.deviceId,
      name: d.name,
      pairedAt: d.pairedAt,
      lastSeenAt: typeof d.lastSeenAt === 'number' ? d.lastSeenAt : null
    }))
  }

  private async save(devices: Device[]): Promise<void> {
    await this.storage.set(DEVICES_KEY, devices)
    this.onChange()
  }

  openPairing(): PairingWindow {
    this.window = { code: this.makeCode(), expiresAt: this.now() + PAIRING_TTL_MS, attempts: 0 }
    this.onChange()
    return { code: this.window.code, expiresAt: this.window.expiresAt }
  }

  closePairing(): void {
    if (!this.window) return
    this.window = null
    this.onChange()
  }

  pairing(): PairingWindow | null {
    if (this.window && this.window.expiresAt <= this.now()) this.window = null
    return this.window ? { code: this.window.code, expiresAt: this.window.expiresAt } : null
  }

  async pair(deviceId: string, name: string, code: string): Promise<PairResult> {
    const open = this.pairing()
    if (!open || !this.window) return { ok: false, code: 'pairing_closed' }
    if (code.trim() !== open.code) {
      this.window.attempts++
      if (this.window.attempts >= MAX_PAIR_ATTEMPTS) this.closePairing()
      return { ok: false, code: 'pairing_failed' }
    }
    const devices = (await this.list()).filter((d) => d.deviceId !== deviceId)
    if (devices.length >= MAX_DEVICES) return { ok: false, code: 'too_many_devices' }
    const token = randomBytes(32).toString('base64url')
    await this.secrets.set(tokenKey(deviceId), token)
    const cleanName = name.replace(/[\u0000-\u001f]/g, '').trim().slice(0, 64) || 'Tablet'
    devices.push({ deviceId, name: cleanName, pairedAt: this.now(), lastSeenAt: this.now() })
    this.window = null
    await this.save(devices)
    return { ok: true, token }
  }

  /** Whether `proof` signs `nonce` with this device's token. Unknown devices fail. */
  async verify(deviceId: string, nonce: string, proof: string): Promise<boolean> {
    const devices = await this.list()
    if (!devices.some((d) => d.deviceId === deviceId)) return false
    const token = await this.secrets.get(tokenKey(deviceId))
    if (!token) return false
    return sameHex(sign(token, nonce), proof)
  }

  async touch(deviceId: string): Promise<void> {
    const devices = await this.list()
    const device = devices.find((d) => d.deviceId === deviceId)
    if (!device) return
    device.lastSeenAt = this.now()
    await this.save(devices)
  }

  async revoke(deviceId: string): Promise<boolean> {
    const devices = await this.list()
    const left = devices.filter((d) => d.deviceId !== deviceId)
    await this.secrets.delete(tokenKey(deviceId))
    if (left.length === devices.length) return false
    await this.save(left)
    return true
  }
}
