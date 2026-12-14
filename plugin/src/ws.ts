// A minimal RFC 6455 WebSocket server endpoint, with no dependencies: Orca runs the worker from
// source and installs nothing from npm. It handles what the TabBoard app needs: the upgrade
// handshake, text frames (fragmented or not), ping/pong and close. Clients must mask their frames.
import { createHash } from 'node:crypto'
import type { IncomingMessage } from 'node:http'
import type { Duplex } from 'node:stream'

const GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11'
/** Largest message accepted from a tablet. Actions are small; this only stops abuse. */
export const MAX_MESSAGE_BYTES = 256 * 1024

// A plain object, not an enum: Orca strips types without compiling, and enums are not types.
export const Op = {
  Continuation: 0x0,
  Text: 0x1,
  Binary: 0x2,
  Close: 0x8,
  Ping: 0x9,
  Pong: 0xa
} as const
export type Op = (typeof Op)[keyof typeof Op]

export function acceptKey(key: string): string {
  return createHash('sha1').update(key + GUID).digest('base64')
}

/** Encodes one unmasked server frame (servers never mask). */
export function encodeFrame(op: Op, payload: Buffer, fin = true): Buffer {
  const len = payload.length
  let header: Buffer
  if (len < 126) {
    header = Buffer.alloc(2)
    header[1] = len
  } else if (len < 65536) {
    header = Buffer.alloc(4)
    header[1] = 126
    header.writeUInt16BE(len, 2)
  } else {
    header = Buffer.alloc(10)
    header[1] = 127
    header.writeBigUInt64BE(BigInt(len), 2)
  }
  header[0] = (fin ? 0x80 : 0) | op
  return Buffer.concat([header, payload])
}

export type Frame = { fin: boolean; op: Op; payload: Buffer }

/** Incremental frame decoder: feed it chunks, it returns the complete frames they finish. */
export class FrameDecoder {
  private buffer: Buffer = Buffer.alloc(0)

  push(chunk: Buffer): Frame[] {
    this.buffer = this.buffer.length ? Buffer.concat([this.buffer, chunk]) : chunk
    const frames: Frame[] = []
    for (;;) {
      const frame = this.next()
      if (!frame) return frames
      frames.push(frame)
    }
  }

  private next(): Frame | null {
    const b = this.buffer
    if (b.length < 2) return null
    const fin = (b[0] & 0x80) !== 0
    if ((b[0] & 0x70) !== 0) throw new ProtocolError(1002, 'reserved bits set')
    const op = (b[0] & 0x0f) as Op
    const masked = (b[1] & 0x80) !== 0
    if (!masked) throw new ProtocolError(1002, 'client frames must be masked')
    let len = b[1] & 0x7f
    let offset = 2
    if (len === 126) {
      if (b.length < 4) return null
      len = b.readUInt16BE(2)
      offset = 4
    } else if (len === 127) {
      if (b.length < 10) return null
      const big = b.readBigUInt64BE(2)
      if (big > BigInt(MAX_MESSAGE_BYTES)) throw new ProtocolError(1009, 'frame too large')
      len = Number(big)
      offset = 10
    }
    if (len > MAX_MESSAGE_BYTES) throw new ProtocolError(1009, 'frame too large')
    if (b.length < offset + 4 + len) return null
    const mask = b.subarray(offset, offset + 4)
    const payload = Buffer.from(b.subarray(offset + 4, offset + 4 + len))
    for (let i = 0; i < payload.length; i++) payload[i] ^= mask[i & 3]
    this.buffer = b.subarray(offset + 4 + len)
    return { fin, op, payload }
  }
}

export class ProtocolError extends Error {
  // Explicit field, not a constructor parameter property: type stripping cannot emit those.
  readonly closeCode: number
  constructor(closeCode: number, message: string) {
    super(message)
    this.closeCode = closeCode
  }
}

export type WsConnectionEvents = {
  onText(text: string): void
  onClose(code: number, reason: string): void
}

/** One accepted WebSocket. Text messages only; binary is refused with 1003. */
export class WsConnection {
  private readonly decoder = new FrameDecoder()
  private fragments: Buffer[] = []
  private fragmentBytes = 0
  private closed = false
  private lastSeen = Date.now()
  private readonly socket: Duplex
  private readonly events: WsConnectionEvents
  readonly remoteAddress: string

  constructor(socket: Duplex, events: WsConnectionEvents, remoteAddress: string) {
    this.socket = socket
    this.events = events
    this.remoteAddress = remoteAddress
    socket.on('data', (chunk: Buffer) => this.onData(chunk))
    socket.on('close', () => this.finish(1006, 'socket closed'))
    socket.on('error', () => this.finish(1006, 'socket error'))
  }

  get idleMs(): number {
    return Date.now() - this.lastSeen
  }

  get isOpen(): boolean {
    return !this.closed
  }

  sendText(text: string): void {
    if (this.closed) return
    this.socket.write(encodeFrame(Op.Text, Buffer.from(text, 'utf8')))
  }

  ping(): void {
    if (this.closed) return
    this.socket.write(encodeFrame(Op.Ping, Buffer.alloc(0)))
  }

  close(code = 1000, reason = ''): void {
    if (this.closed) return
    const body = Buffer.alloc(2 + Buffer.byteLength(reason))
    body.writeUInt16BE(code, 0)
    body.write(reason, 2)
    this.socket.write(encodeFrame(Op.Close, body))
    this.socket.end()
    this.finish(code, reason)
  }

  private finish(code: number, reason: string): void {
    if (this.closed) return
    this.closed = true
    this.socket.destroy()
    this.events.onClose(code, reason)
  }

  private onData(chunk: Buffer): void {
    this.lastSeen = Date.now()
    let frames: Frame[]
    try {
      frames = this.decoder.push(chunk)
    } catch (error) {
      const code = error instanceof ProtocolError ? error.closeCode : 1002
      this.close(code, error instanceof Error ? error.message : 'protocol error')
      return
    }
    for (const frame of frames) {
      if (this.closed) return
      this.onFrame(frame)
    }
  }

  private onFrame(frame: Frame): void {
    switch (frame.op) {
      case Op.Ping:
        this.socket.write(encodeFrame(Op.Pong, frame.payload))
        return
      case Op.Pong:
        return
      case Op.Close: {
        const code = frame.payload.length >= 2 ? frame.payload.readUInt16BE(0) : 1005
        this.close(code === 1005 ? 1000 : code)
        return
      }
      case Op.Binary:
        this.close(1003, 'text frames only')
        return
      case Op.Text:
      case Op.Continuation: {
        if (frame.op === Op.Text && this.fragments.length) {
          this.close(1002, 'new message before the last one ended')
          return
        }
        if (frame.op === Op.Continuation && !this.fragments.length) {
          this.close(1002, 'continuation without a message')
          return
        }
        this.fragments.push(frame.payload)
        this.fragmentBytes += frame.payload.length
        if (this.fragmentBytes > MAX_MESSAGE_BYTES) {
          this.close(1009, 'message too large')
          return
        }
        if (!frame.fin) return
        const text = Buffer.concat(this.fragments).toString('utf8')
        this.fragments = []
        this.fragmentBytes = 0
        this.events.onText(text)
        return
      }
      default:
        this.close(1002, 'unknown opcode')
    }
  }
}

/** Completes the upgrade handshake, or answers 400 and returns false. */
export function acceptUpgrade(request: IncomingMessage, socket: Duplex): boolean {
  const key = request.headers['sec-websocket-key']
  const upgrade = String(request.headers.upgrade ?? '').toLowerCase()
  const version = request.headers['sec-websocket-version']
  if (upgrade !== 'websocket' || typeof key !== 'string' || version !== '13') {
    socket.end('HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\n')
    return false
  }
  socket.write(
    'HTTP/1.1 101 Switching Protocols\r\n' +
      'Upgrade: websocket\r\n' +
      'Connection: Upgrade\r\n' +
      `Sec-WebSocket-Accept: ${acceptKey(key)}\r\n\r\n`
  )
  return true
}
