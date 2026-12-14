// The TabBoard wire protocol between this plugin and the tablet app, version 1.
// Every message is one JSON object in one WebSocket text frame, with `t` naming its type.
// docs/PROTOCOL.md describes the same thing for the app side; keep both in step.

export const PROTOCOL_VERSION = 1
export const DEFAULT_PORT = 47821
export const DISCOVERY_PORT = 47820

// ---- Server -> tablet ------------------------------------------------------------------------

/** First message on every connection. `nonce` is what the tablet signs to prove its token. */
export type ChallengeMsg = {
  t: 'challenge'
  v: number
  serverId: string
  serverName: string
  nonce: string
}
/** Answer to a successful `pair`: the device token the tablet keeps from now on. */
export type PairedMsg = { t: 'paired'; deviceId: string; token: string; serverId: string }
/** Authentication succeeded; a `snapshot` follows. */
export type ReadyMsg = { t: 'ready'; deviceId: string; actionsAllowed: boolean }
/** Every section, sent once after `ready`. */
export type SnapshotMsg = { t: 'snapshot'; rev: number; sections: Partial<Sections> }
/** One section replaced, whole. */
export type SectionMsg<K extends SectionName = SectionName> = {
  t: 'section'
  rev: number
  name: K
  data: Sections[K]
}
/** One new activity item; also kept in the `activity` section. */
export type ActivityMsg = { t: 'activity'; item: ActivityItem }
export type ResultMsg = {
  t: 'result'
  id: string
  ok: boolean
  data?: unknown
  error?: { code: string; message: string }
}
export type ErrorMsg = { t: 'error'; code: ErrorCode; message: string }
export type ErrorCode =
  | 'bad_message'
  | 'unsupported_version'
  | 'auth_failed'
  | 'pairing_closed'
  | 'pairing_failed'
  | 'revoked'
  | 'too_many_devices'

export type ServerMsg = ChallengeMsg | PairedMsg | ReadyMsg | SnapshotMsg | SectionMsg | ActivityMsg | ResultMsg | ErrorMsg

// ---- Tablet -> server ------------------------------------------------------------------------

/** Proves a paired device: `proof` = hex HMAC-SHA256(key = token, message = nonce). */
export type AuthMsg = { t: 'auth'; v: number; deviceId: string; proof: string }
/** Pairs a new device with the 6-digit code shown in Orca's TabBoard panel. */
export type PairMsg = { t: 'pair'; v: number; deviceId: string; deviceName: string; code: string }
export type ActionMsg = { t: 'action'; id: string; name: ActionName; params: Record<string, unknown> }
/** Asks for the snapshot again (after the app wakes up, for instance). */
export type ResyncMsg = { t: 'resync' }

export type ClientMsg = AuthMsg | PairMsg | ActionMsg | ResyncMsg

export const ACTION_NAMES = [
  'workspace.open',
  'terminal.focus',
  'terminal.read',
  'agent.reply',
  'agent.launch',
  'agent.resume',
  'automation.run'
] as const
export type ActionName = (typeof ACTION_NAMES)[number]
/** Read-only actions, allowed even when the person turned actions off. */
export const READ_ACTIONS: readonly ActionName[] = ['terminal.read']

// ---- Sections --------------------------------------------------------------------------------

export type AgentState = 'working' | 'blocked' | 'waiting' | 'done'

export type ServerInfo = {
  serverId: string
  serverName: string
  platform: string
  hostApi: string
  pluginVersion: string
  actionsAllowed: boolean
  startedAt: number
}

export type MachineInfo = {
  cpuPercent: number
  memUsedBytes: number
  memTotalBytes: number
  uptimeSeconds: number
  cores: number
  sampledAt: number
}

export type Project = { id: string; name: string; kind: 'git' | 'folder'; hostId: string | null; path: string; hidden: boolean }

export type Workspace = {
  id: string
  kind: 'worktree' | 'folder'
  name: string
  project: string | null
  projectId: string | null
  path: string
  branch: string | null
  hostId: string | null
  state: 'working' | 'permission' | 'done' | 'active' | 'inactive' | null
  unread: boolean
  terminalCount: number
  lastActivityAt: number | null
}

/** One agent, from a terminal pane or a chat tab. `key` is stable while it stays open. */
export type Agent = {
  key: string
  kind: 'terminal' | 'chat'
  agent: string | null
  title: string | null
  state: AgentState
  stateStartedAt: number | null
  workspaceId: string | null
  workspaceName: string | null
  repo: string | null
  terminalId: string | null
  /** Orca's pane key, used to match live status events to chats. */
  paneKey: string | null
  /** Orca session id (chats) or the agent's own session id (terminals), when known. */
  sessionId: string | null
  task: string | null
  lastMessage: string | null
  updatedAt: number | null
}

export type Automation = {
  id: string
  name: string
  agent: string
  prompt: string
  projectId: string | null
  workspaceId: string | null
  schedule: string | null
  timezone: string
  enabled: boolean
  nextRunAt: number | null
  lastRunAt: number | null
}

export type AutomationRun = {
  id: string
  automationId: string | null
  automationName: string | null
  status: string
  startedAt: number | null
  finishedAt: number | null
}

export type Session = {
  sessionId: string
  agent: string
  title: string
  workspaceId: string | null
  branch: string | null
  updatedAt: number
  messageCount: number
  totalTokens: number
  running: boolean
}

export type Bot = { id: string; name: string; agent: string | null; paused: boolean; specialty: string | null; chatCount: number }

export type OrchestrationRun = { id: string; objective: string; legacy: boolean }

export type ActivityItem = {
  id: string
  at: number
  kind: 'agent.state' | 'agent.tool' | 'workspace.created' | 'workspace.removed' | 'automation.run' | 'action'
  title: string
  detail: string | null
  workspaceId: string | null
  agentKey: string | null
  tone: 'neutral' | 'accent' | 'success' | 'warning' | 'danger'
}

export type Sections = {
  server: ServerInfo
  machine: MachineInfo
  projects: Project[]
  workspaces: Workspace[]
  agents: Agent[]
  automations: Automation[]
  automationRuns: AutomationRun[]
  sessions: Session[]
  bots: Bot[]
  orchestration: OrchestrationRun[]
  activity: ActivityItem[]
}
export type SectionName = keyof Sections
export const SECTION_NAMES: readonly SectionName[] = [
  'server',
  'machine',
  'projects',
  'workspaces',
  'agents',
  'automations',
  'automationRuns',
  'sessions',
  'bots',
  'orchestration',
  'activity'
]

// ---- Discovery -------------------------------------------------------------------------------

/** UDP broadcast to DISCOVERY_PORT about every 2 s while the server listens. */
export type Beacon = { svc: 'tabboard'; v: number; serverId: string; name: string; port: number; addresses: string[] }

export function parseClientMessage(text: string): ClientMsg | null {
  let value: unknown
  try {
    value = JSON.parse(text)
  } catch {
    return null
  }
  if (!value || typeof value !== 'object' || Array.isArray(value)) return null
  const m = value as Record<string, unknown>
  switch (m.t) {
    case 'auth':
      return typeof m.deviceId === 'string' && typeof m.proof === 'string' && typeof m.v === 'number'
        ? { t: 'auth', v: m.v, deviceId: m.deviceId, proof: m.proof }
        : null
    case 'pair':
      return typeof m.deviceId === 'string' &&
        typeof m.deviceName === 'string' &&
        typeof m.code === 'string' &&
        typeof m.v === 'number'
        ? { t: 'pair', v: m.v, deviceId: m.deviceId, deviceName: m.deviceName, code: m.code }
        : null
    case 'action':
      return typeof m.id === 'string' &&
        typeof m.name === 'string' &&
        (ACTION_NAMES as readonly string[]).includes(m.name) &&
        m.params !== null &&
        typeof m.params === 'object' &&
        !Array.isArray(m.params)
        ? { t: 'action', id: m.id, name: m.name as ActionName, params: m.params as Record<string, unknown> }
        : null
    case 'resync':
      return { t: 'resync' }
    default:
      return null
  }
}
