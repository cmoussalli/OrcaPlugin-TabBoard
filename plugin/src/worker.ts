// TabBoard's worker. It stays running while the plugin is enabled (it has a status bar item),
// serves the tablet protocol on the LAN, and answers the TabBoard panel in Orca.
import { randomUUID } from 'node:crypto'
import os from 'node:os'
import type { OrcaWorkerApi } from 'orca/worker'
import type { PanelStatus } from './protocol.ts'
import { createCliRunner } from './cli.ts'
import { Collector } from './collector.ts'
import { DiscoveryBeacon, lanAddresses } from './discovery.ts'
import { DeviceRegistry } from './pairing.ts'
import { TabBoardServer, type ClientInfo } from './server.ts'
import { DEFAULT_PORT } from './wire.ts'

export const PLUGIN_VERSION = '0.1.0'

type Settings = {
  port: number
  bindAddress: string
  discovery: boolean
  allowActions: boolean
  serverName: string
  cliPath: string
}

async function readSettings(orca: OrcaWorkerApi): Promise<Settings> {
  const s = await orca.settings.get()
  const port = typeof s.port === 'number' && s.port >= 1024 && s.port <= 65535 ? s.port : DEFAULT_PORT
  return {
    port,
    bindAddress: typeof s.bindAddress === 'string' && s.bindAddress.trim() ? s.bindAddress.trim() : '0.0.0.0',
    discovery: s.discovery !== false,
    allowActions: s.allowActions !== false,
    serverName: typeof s.serverName === 'string' && s.serverName.trim() ? s.serverName.trim() : os.hostname(),
    cliPath: typeof s.cliPath === 'string' ? s.cliPath.trim() : ''
  }
}

async function serverId(orca: OrcaWorkerApi): Promise<string> {
  const stored = await orca.storage.get('serverId')
  if (typeof stored === 'string' && stored) return stored
  const id = randomUUID()
  await orca.storage.set('serverId', id)
  return id
}

let shutdown: (() => Promise<void>) | null = null

export default async function activate(orca: OrcaWorkerApi): Promise<void> {
  let settings = await readSettings(orca)
  const id = await serverId(orca)
  let lastError: string | null = null
  let pairingTimer: ReturnType<typeof setTimeout> | null = null

  const cli = createCliRunner(() => settings.cliPath || null)
  const registry = new DeviceRegistry({ storage: orca.storage, secrets: orca.secrets })
  const collector = new Collector({
    host: orca.host,
    hostMinor: orca.api.minor,
    cli,
    log: (m) => orca.log(m),
    server: {
      serverId: id,
      serverName: settings.serverName,
      platform: process.platform,
      hostApi: `${orca.api.major}.${orca.api.minor}`,
      pluginVersion: PLUGIN_VERSION,
      actionsAllowed: settings.allowActions,
      startedAt: Date.now()
    }
  })
  const server = new TabBoardServer({
    registry,
    collector,
    actions: { host: orca.host, cli, actionsAllowed: () => settings.allowActions },
    identity: () => ({ serverId: id, serverName: settings.serverName }),
    log: (m) => orca.log(m),
    onClientsChanged: (clients) => {
      void updateStatusBar(clients)
      void postStatus()
    }
  })
  const beacon = new DiscoveryBeacon(() => ({ serverId: id, name: settings.serverName, port: settings.port }), (m) => orca.log(m))

  async function status(): Promise<PanelStatus> {
    const online = new Map(server.connected().map((c) => [c.deviceId, c]))
    const devices = (await registry.list()).map((d) => ({
      ...d,
      online: online.has(d.deviceId),
      address: online.get(d.deviceId)?.address ?? null
    }))
    return {
      listening: server.listening,
      port: settings.port,
      addresses: lanAddresses().map(({ address, name }) => ({ address, name })),
      serverName: settings.serverName,
      error: lastError,
      pairing: registry.pairing(),
      devices,
      actionsAllowed: settings.allowActions,
      discovery: settings.discovery
    }
  }

  async function postStatus(): Promise<void> {
    orca.panels.post('tabboard.status', await status())
  }

  async function updateStatusBar(clients: ClientInfo[] = server.connected()): Promise<void> {
    if (!orca.host.has('statusBar.update')) return
    const address = lanAddresses()[0]?.address
    const text = !server.listening ? 'TabBoard off' : clients.length ? `TabBoard · ${clients.length}` : 'TabBoard'
    const tooltip = !server.listening
      ? `TabBoard is not listening: ${lastError ?? 'stopped'}`
      : clients.length
        ? `TabBoard: ${clients.map((c) => c.name).join(', ')} connected`
        : `TabBoard: waiting for tablets on ${address ?? 'this PC'}:${settings.port}`
    try {
      await orca.host.call('statusBar.update', {
        id: 'tabboard',
        text,
        tooltip,
        icon: 'gauge',
        tone: !server.listening ? 'danger' : clients.length ? 'success' : 'neutral'
      })
    } catch {
      /* The status bar is a nicety; the web panel shows the same. */
    }
  }

  async function startServer(): Promise<void> {
    try {
      await server.start(settings.port, settings.bindAddress)
      lastError = null
      orca.log(`TabBoard: listening on ${settings.bindAddress}:${settings.port}`)
      if (settings.discovery) beacon.start()
    } catch (error) {
      const code = (error as { code?: string }).code
      lastError =
        code === 'EADDRINUSE'
          ? `Port ${settings.port} is in use; pick another in TabBoard settings`
          : `Could not listen on ${settings.bindAddress}:${settings.port}: ${error instanceof Error ? error.message : String(error)}`
      orca.log(`TabBoard: ${lastError}`)
    }
    await updateStatusBar()
    await postStatus()
  }

  async function restartServer(): Promise<void> {
    beacon.stop()
    await server.stop()
    await startServer()
  }

  registry.onChange = () => void postStatus()

  // ---- Panel requests ------------------------------------------------------------------------
  orca.panels.handle('tabboard.status', () => status())
  orca.panels.handle('tabboard.pair.open', async () => {
    const window = registry.openPairing()
    if (pairingTimer) clearTimeout(pairingTimer)
    pairingTimer = setTimeout(() => {
      registry.closePairing()
      void postStatus()
    }, window.expiresAt - Date.now() + 50)
    return status()
  })
  orca.panels.handle('tabboard.pair.close', async () => {
    registry.closePairing()
    return status()
  })
  orca.panels.handle('tabboard.device.revoke', async ({ deviceId }) => {
    await registry.revoke(deviceId)
    server.disconnectDevice(deviceId)
    return status()
  })
  orca.panels.handle('tabboard.restart', async () => {
    await restartServer()
    return status()
  })

  // ---- Commands ------------------------------------------------------------------------------
  orca.commands.register('tabboard.pair', async () => {
    if (!server.listening) return `TabBoard is not listening: ${lastError ?? 'stopped'}`
    const window = registry.openPairing()
    const address = lanAddresses()[0]?.address ?? 'this PC'
    return `Pairing code ${window.code} (valid 2 minutes). On the tablet, pick ${settings.serverName} (${address}:${settings.port}) and enter the code.`
  })
  orca.commands.register('tabboard.status', async () => {
    const s = await status()
    if (!s.listening) return `TabBoard is not listening: ${s.error ?? 'stopped'}`
    const online = s.devices.filter((d) => d.online).map((d) => d.name)
    return `TabBoard listening on ${s.addresses.map((a) => `${a.address}:${s.port}`).join(', ')}; ${online.length ? `connected: ${online.join(', ')}` : 'no tablet connected'}`
  })

  // ---- Live Orca events and hooks ------------------------------------------------------------
  orca.events.on('agent.status.changed', (event) => collector.onAgentStatus(event))
  orca.events.on('workspace.created', (event) => collector.onWorkspaceEvent('workspace.created', event))
  orca.events.on('workspace.removed', (event) => collector.onWorkspaceEvent('workspace.removed', event))
  orca.hooks.on('agent.tool.after', (event) => {
    collector.onToolCall(event)
  })

  // ---- Settings ------------------------------------------------------------------------------
  orca.settings.onDidChange(async () => {
    const before = settings
    settings = await readSettings(orca)
    collector.updateServer({ serverName: settings.serverName, actionsAllowed: settings.allowActions })
    if (before.port !== settings.port || before.bindAddress !== settings.bindAddress) {
      await restartServer()
      return
    }
    if (settings.discovery && server.listening) beacon.start()
    else beacon.stop()
    await updateStatusBar()
    await postStatus()
  })

  shutdown = async () => {
    if (pairingTimer) clearTimeout(pairingTimer)
    beacon.stop()
    collector.dispose()
    await server.stop()
  }

  await startServer()
}

export async function deactivate(): Promise<void> {
  await shutdown?.()
  shutdown = null
}
