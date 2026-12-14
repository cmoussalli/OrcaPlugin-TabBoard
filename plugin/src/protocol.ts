// The panel <-> worker contract inside Orca, declared once: src/panel.tsx and src/worker.ts both
// read it. (The tablet protocol is a different thing: src/wire.ts.)
export {}

export type PanelDevice = {
  deviceId: string
  name: string
  pairedAt: number
  lastSeenAt: number | null
  online: boolean
  address: string | null
}

export type PanelStatus = {
  listening: boolean
  port: number
  addresses: { address: string; name: string }[]
  serverName: string
  error: string | null
  pairing: { code: string; expiresAt: number } | null
  devices: PanelDevice[]
  actionsAllowed: boolean
  discovery: boolean
}

declare module 'orca' {
  interface PluginRequests {
    'tabboard.status': { output: PanelStatus }
    /** Shows a fresh 6-digit pairing code for two minutes. */
    'tabboard.pair.open': { output: PanelStatus }
    'tabboard.pair.close': { output: PanelStatus }
    /** Forgets a tablet and drops its connection. */
    'tabboard.device.revoke': { input: { deviceId: string }; output: PanelStatus }
    /** Stops and starts the server again, e.g. after the port was busy. */
    'tabboard.restart': { output: PanelStatus }
  }
  interface PluginPanelEvents {
    'tabboard.status': PanelStatus
  }
}
