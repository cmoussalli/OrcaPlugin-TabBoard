// A TabBoard server with made-up Orca data, for working on the tablet app without Orca and for
// protocol interop tests. It runs the plugin's real server, pairing and collector code on plain
// Node 23.6+ (which strips the types):
//
//   node plugin/tools/dev-server.ts [--port 47821] [--code 123456] [--no-discovery]
//
// Agents change state every few seconds, tool calls stream into the activity feed, and actions
// are logged instead of reaching Orca.
import os from 'node:os'
import type { JsonValue } from 'orca/host'
import { Collector } from '../src/collector.ts'
import { DiscoveryBeacon, lanAddresses } from '../src/discovery.ts'
import { DeviceRegistry } from '../src/pairing.ts'
import { TabBoardServer } from '../src/server.ts'
import { DEFAULT_PORT } from '../src/wire.ts'

const args = process.argv.slice(2)
const flag = (name: string) => {
  const i = args.indexOf(name)
  return i >= 0 ? args[i + 1] : undefined
}
const port = Number(flag('--port') ?? DEFAULT_PORT)
const fixedCode = flag('--code')
const discovery = !args.includes('--no-discovery')

const now = Date.now()
const min = 60_000
const workspaces = [
  { id: 'ws-api', kind: 'worktree', name: 'payments-api', project: 'Bankee', projectId: 'p-bankee', path: 'C:/src/Bankee', branch: 'feat/refunds', hostId: 'local' },
  { id: 'ws-ui', kind: 'worktree', name: 'dashboard-redesign', project: 'EnterpriseUI', projectId: 'p-eui', path: 'C:/src/EnterpriseUI', branch: 'redesign', hostId: 'local' },
  { id: 'ws-docs', kind: 'worktree', name: 'docs-refresh', project: 'DocMesh', projectId: 'p-docs', path: 'C:/src/DocMesh', branch: 'docs/v2', hostId: 'local' },
  { id: 'ws-ops', kind: 'folder', name: 'ops-scripts', project: null, projectId: null, path: 'C:/ops', branch: null, hostId: 'local' }
]
const agents: Record<string, { terminalId: string; title: string; agent: string; state: string; stateStartedAt: number; sessionId: string; task: { title: string } | null }[]> = {
  'ws-api': [
    { terminalId: 'term-1', title: 'Add partial refunds endpoint', agent: 'claude', state: 'working', stateStartedAt: now - 4 * min, sessionId: 's-1', task: { title: 'Refunds: partial amounts' } },
    { terminalId: 'term-2', title: 'Fix flaky ledger tests', agent: 'codex', state: 'blocked', stateStartedAt: now - 2 * min, sessionId: 's-2', task: null }
  ],
  'ws-ui': [{ terminalId: 'term-3', title: 'Dark theme for the grid', agent: 'claude', state: 'waiting', stateStartedAt: now - 9 * min, sessionId: 's-3', task: null }],
  'ws-docs': [{ terminalId: 'term-4', title: 'Rewrite getting started', agent: 'opencode', state: 'done', stateStartedAt: now - 30 * min, sessionId: 's-4', task: null }]
}
const automations = [
  { id: '7f1c2a9e-0000-4000-8000-000000000001', name: 'Nightly dependency audit', agent: 'claude', prompt: 'Check every project for outdated or vulnerable packages and open a PR per project.', promptTruncated: false, projectId: 'p-bankee', hostId: 'local', workspaceId: null, workspaceMode: 'new-per-run', schedule: '0 2 * * *', timezone: 'Asia/Dubai', enabled: true, nextRunAt: now + 7 * 60 * min, lastRunAt: now - 17 * 60 * min, createdByThisPlugin: false },
  { id: '7f1c2a9e-0000-4000-8000-000000000002', name: 'Weekly changelog', agent: 'codex', prompt: 'Summarise merged PRs into CHANGELOG.md.', promptTruncated: false, projectId: 'p-docs', hostId: 'local', workspaceId: null, workspaceMode: 'existing', schedule: '0 9 * * 1', timezone: 'Asia/Dubai', enabled: false, nextRunAt: null, lastRunAt: now - 6 * 24 * 60 * min, createdByThisPlugin: false }
]
const TOOLS = [
  ['Bash', { command: 'dotnet test --filter Ledger' }],
  ['Edit', { file_path: 'src/Payments/RefundService.cs' }],
  ['Read', { file_path: 'src/Payments/Ledger.cs' }],
  ['Grep', { pattern: 'PartialRefund' }],
  ['Bash', { command: 'git status' }]
] as const

function workspaceRows() {
  return workspaces.map((w) => {
    const list = agents[w.id] ?? []
    const state = list.some((a) => a.state === 'blocked' || a.state === 'waiting') ? 'permission' : list.some((a) => a.state === 'working') ? 'working' : list.length ? 'done' : 'inactive'
    return { ...w, status: { state, unread: state === 'permission', terminalCount: list.length, lastActivityAt: Math.max(0, ...list.map((a) => a.stateStartedAt)) || null } }
  })
}

const host = {
  has: () => true,
  async call(method: string, params?: Record<string, unknown>): Promise<unknown> {
    switch (method) {
      case 'workspace.list':
        return { workspaces: workspaceRows(), truncated: false }
      case 'agents.list':
        return { agents: agents[String(params?.workspaceId)] ?? [] }
      case 'project.list':
        return { projects: [{ id: 'p-bankee', name: 'Bankee', kind: 'git', hostId: 'local', path: 'C:/src/Bankee' }, { id: 'p-eui', name: 'EnterpriseUI', kind: 'git', hostId: 'local', path: 'C:/src/EnterpriseUI' }, { id: 'p-docs', name: 'DocMesh', kind: 'git', hostId: 'local', path: 'C:/src/DocMesh' }], truncated: false }
      case 'automation.list':
        return { automations, truncated: false }
      case 'agent.listSessions':
        return {
          sessions: [
            { sessionId: 's-old-1', agent: 'claude', title: 'Migrate EF Core to v10', workspaceId: 'ws-api', hostId: 'local', branch: 'main', createdAt: now - 3 * 24 * 60 * min, updatedAt: now - 2 * 24 * 60 * min, messageCount: 84, totalTokens: 1_240_000, running: false },
            { sessionId: 's-1', agent: 'claude', title: 'Add partial refunds endpoint', workspaceId: 'ws-api', hostId: 'local', branch: 'feat/refunds', createdAt: now - 60 * min, updatedAt: now - 1 * min, messageCount: 22, totalTokens: 310_000, running: true }
          ],
          truncated: false
        }
      case 'terminal.read':
        return { lines: ['$ dotnet test --filter Ledger', '  Passed!  - Failed: 1, Passed: 41', '  LedgerTests.Rounding  [FAIL]', '', 'Allow edit to src/Payments/Ledger.cs? (y/n)'], truncated: false }
      default:
        console.log(`[action] ${method} ${JSON.stringify(params)}`)
        return { ok: true }
    }
  }
}

const cli = async (cliArgs: string[]): Promise<unknown> => {
  const key = cliArgs.slice(0, 2).join(' ')
  if (key === 'agent list')
    return { agents: [{ orcaSessionId: 'chat-1', kind: 'chat', agent: 'claude', state: 'done', worktreeId: 'ws-docs', workspace: 'docs-refresh', repo: 'DocMesh', paneKey: 'pane-chat-1', title: 'Proofread the API reference', lastAssistantMessage: 'I fixed 14 typos and two wrong parameter names in the API reference.', updatedAt: now - 12 * min }] }
  if (key === 'bot list') return { bots: [{ id: 'bot-1', name: 'Nemo', agent: 'claude', paused: false, specialty: 'Takes feature requests and gets them built, tested and reported back.', chats: { count: 3 } }] }
  if (key === 'automations runs') return { runs: [{ id: 'run-1', automationId: automations[0].id, status: 'succeeded', startedAt: now - 17 * 60 * min, finishedAt: now - 16.5 * 60 * min }] }
  if (key === 'orchestration run-list') return { runs: [{ id: 'run_demo', objective: 'Refunds feature across API and UI' }] }
  console.log(`[cli] ${cliArgs.join(' ')}`)
  return { ok: true }
}

function memoryStore() {
  const map = new Map<string, JsonValue>()
  return {
    get: async (k: string) => map.get(k) ?? null,
    set: async (k: string, v: JsonValue) => void map.set(k, v),
    delete: async (k: string) => void map.delete(k),
    keys: async () => [...map.keys()],
    onDidChange: () => ({ dispose() {} })
  }
}
const secretMap = new Map<string, string>()
const registry = new DeviceRegistry({
  storage: memoryStore(),
  secrets: { get: async (k) => secretMap.get(k) ?? null, set: async (k, v) => void secretMap.set(k, v), delete: async (k) => void secretMap.delete(k) },
  makeCode: fixedCode ? () => fixedCode : undefined
})
const serverId = 'dev-server-' + os.hostname().toLowerCase()
const serverName = `${os.hostname()} (demo)`
const collector = new Collector({
  host: host as never,
  hostMinor: 10,
  cli: cli as never,
  log: (m) => console.log(m),
  server: { serverId, serverName, platform: process.platform, hostApi: '1.10', pluginVersion: 'dev', actionsAllowed: true, startedAt: Date.now() }
})
const server = new TabBoardServer({
  registry,
  collector,
  actions: { host: host as never, cli: cli as never, actionsAllowed: () => true },
  identity: () => ({ serverId, serverName }),
  log: (m) => console.log(m),
  onClientsChanged: (clients) => console.log(`[clients] ${clients.map((c) => `${c.name}@${c.address}`).join(', ') || 'none'}`)
})

function openPairing() {
  const w = registry.openPairing()
  console.log(`[pairing] code ${w.code} (renews every 2 minutes)`)
}

// Simulated life: states cycle and tool calls stream in.
const CYCLE = ['working', 'blocked', 'working', 'waiting', 'working', 'done']
setInterval(() => {
  const all = Object.entries(agents).flatMap(([ws, list]) => list.map((a) => ({ ws, a })))
  const { ws, a } = all[Math.floor(Math.random() * all.length)]
  a.state = CYCLE[(CYCLE.indexOf(a.state) + 1) % CYCLE.length]
  a.stateStartedAt = Date.now()
  collector.onAgentStatus({ workspaceId: ws, paneKey: `pane-${a.terminalId}`, terminalId: a.terminalId, title: a.title, state: a.state, receivedAt: a.stateStartedAt })
}, 9000)
setInterval(() => {
  const [tool, input] = TOOLS[Math.floor(Math.random() * TOOLS.length)]
  collector.onToolCall({ agent: 'claude', workspaceId: 'ws-api', terminalId: 'term-1', tool, input })
}, 3500)

await server.start(port, '0.0.0.0')
console.log(`[server] TabBoard demo server on port ${port}: ${lanAddresses().map((a) => a.address).join(', ')}`)
if (discovery) new DiscoveryBeacon(() => ({ serverId, name: serverName, port }), (m) => console.log(m)).start()
openPairing()
setInterval(openPairing, 115_000)
