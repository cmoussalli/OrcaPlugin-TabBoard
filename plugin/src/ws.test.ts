import { assert, test } from 'orca/testing'
import { FrameDecoder, Op, acceptKey, encodeFrame } from './ws.ts'

/** A client frame: always masked, as RFC 6455 requires. */
function clientFrame(op: number, payload: Buffer, fin = true): Buffer {
  const mask = Buffer.from([0x11, 0x22, 0x33, 0x44])
  const masked = Buffer.from(payload)
  for (let i = 0; i < masked.length; i++) masked[i] ^= mask[i & 3]
  let header: Buffer
  if (payload.length < 126) {
    header = Buffer.from([(fin ? 0x80 : 0) | op, 0x80 | payload.length])
  } else {
    header = Buffer.alloc(4)
    header[0] = (fin ? 0x80 : 0) | op
    header[1] = 0x80 | 126
    header.writeUInt16BE(payload.length, 2)
  }
  return Buffer.concat([header, mask, masked])
}

test('computes the RFC 6455 accept key', () => {
  assert.equal(acceptKey('dGhlIHNhbXBsZSBub25jZQ=='), 's3pPLMBiTxaQ9kYGzzhZRbK+xOo=')
})

test('decodes masked text frames split across chunks', () => {
  const decoder = new FrameDecoder()
  const frame = clientFrame(Op.Text, Buffer.from('{"t":"resync"}'))
  assert.deepEqual(decoder.push(frame.subarray(0, 3)), [])
  const frames = decoder.push(frame.subarray(3))
  assert.equal(frames.length, 1)
  assert.equal(frames[0].op, Op.Text)
  assert.equal(frames[0].payload.toString(), '{"t":"resync"}')
})

test('decodes 16-bit lengths and several frames in one chunk', () => {
  const decoder = new FrameDecoder()
  const big = Buffer.alloc(1000, 'a')
  const frames = decoder.push(Buffer.concat([clientFrame(Op.Text, big, false), clientFrame(Op.Continuation, Buffer.from('b'))]))
  assert.equal(frames.length, 2)
  assert.equal(frames[0].fin, false)
  assert.equal(frames[0].payload.length, 1000)
  assert.equal(frames[1].payload.toString(), 'b')
})

test('refuses unmasked client frames', () => {
  const decoder = new FrameDecoder()
  assert.throws(() => decoder.push(encodeFrame(Op.Text, Buffer.from('x'))))
})

test('encodes server frames with the right length header', () => {
  assert.equal(encodeFrame(Op.Text, Buffer.alloc(10))[1], 10)
  assert.equal(encodeFrame(Op.Text, Buffer.alloc(300))[1], 126)
  assert.equal(encodeFrame(Op.Text, Buffer.alloc(70000))[1], 127)
})
