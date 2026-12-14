import { assert, test } from 'orca/testing'
import type { JsonValue, SecretsApi, StorageApi } from 'orca/host'
import { DeviceRegistry, MAX_PAIR_ATTEMPTS, PAIRING_TTL_MS, sign } from './pairing.ts'

function memory(): { storage: StorageApi; secrets: SecretsApi } {
  const store = new Map<string, JsonValue>()
  const secrets = new Map<string, string>()
  return {
    storage: {
      get: async (k) => store.get(k) ?? null,
      set: async (k, v) => void store.set(k, v),
      delete: async (k) => void store.delete(k),
      keys: async () => [...store.keys()],
      onDidChange: () => ({ dispose() {} })
    },
    secrets: {
      get: async (k) => secrets.get(k) ?? null,
      set: async (k, v) => void secrets.set(k, v),
      delete: async (k) => void secrets.delete(k)
    }
  }
}

test('pairs with the shown code, then verifies signed nonces', async () => {
  const registry = new DeviceRegistry({ ...memory(), makeCode: () => '123456' })
  assert.deepEqual(await registry.pair('dev1', 'Tab', '123456'), { ok: false, code: 'pairing_closed' })
  registry.openPairing()
  const result = await registry.pair('dev1', 'Galaxy Tab', '123456')
  assert.equal(result.ok, true)
  if (!result.ok) return
  assert.equal(registry.pairing(), null, 'a code works once')
  assert.equal(await registry.verify('dev1', 'nonce-1', sign(result.token, 'nonce-1')), true)
  assert.equal(await registry.verify('dev1', 'nonce-2', sign(result.token, 'nonce-1')), false)
  assert.equal(await registry.verify('dev2', 'nonce-1', sign(result.token, 'nonce-1')), false)
  assert.equal((await registry.list())[0].name, 'Galaxy Tab')
})

test('closes pairing after too many wrong codes', async () => {
  const registry = new DeviceRegistry({ ...memory(), makeCode: () => '123456' })
  registry.openPairing()
  for (let i = 0; i < MAX_PAIR_ATTEMPTS; i++) {
    assert.deepEqual(await registry.pair('dev1', 'Tab', '000000'), { ok: false, code: 'pairing_failed' })
  }
  assert.equal(registry.pairing(), null)
  assert.deepEqual(await registry.pair('dev1', 'Tab', '123456'), { ok: false, code: 'pairing_closed' })
})

test('codes expire', async () => {
  let now = 1000
  const registry = new DeviceRegistry({ ...memory(), makeCode: () => '123456', now: () => now })
  registry.openPairing()
  now += PAIRING_TTL_MS + 1
  assert.deepEqual(await registry.pair('dev1', 'Tab', '123456'), { ok: false, code: 'pairing_closed' })
})

test('revoking forgets the token', async () => {
  const registry = new DeviceRegistry({ ...memory(), makeCode: () => '123456' })
  registry.openPairing()
  const result = await registry.pair('dev1', 'Tab', '123456')
  if (!result.ok) throw new Error('pairing failed')
  assert.equal(await registry.revoke('dev1'), true)
  assert.equal(await registry.verify('dev1', 'n', sign(result.token, 'n')), false)
  assert.deepEqual(await registry.list(), [])
})
