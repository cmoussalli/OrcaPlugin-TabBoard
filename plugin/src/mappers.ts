// Pure functions that turn what Orca answers into the wire sections. Kept apart from the
// collector so tests can feed them raw answers without a host.
import type {
  ActivityItem,
  Agent,
  AgentState,
  Automation,
  AutomationRun,
  Bot,
  OrchestrationRun,
  Project,
  Session,
  Workspace
} from './wire.ts'

type Obj = Record<string, unknown>
const obj = (v: unknown): Obj => (v && typeof v === 'object' && !Array.isArray(v) ? (v as Obj) : {})
const arr = (v: unknown): unknown[] => (Array.isArray(v) ? v : [])
const str = (v: unknown): string | null => (typeof v === 'string' && v.length ? v : null)
const num = (v: unknown): number | null => (typeof v === 'number' && Number.isFinite(v) ? v : null)
/** Epoch ms from a number (seconds or ms) or an ISO string. */
export function toMs(v: unknown): number | null {
  if (typeof v === 'number' && Number.isFinite(v)) return v < 1e12 ? Math.round(v * 1000) : v
  if (typeof v === 'string') {
    const t = Date.parse(v)
    return Number.isNaN(t) ? null : t
  }
  return null
}
export function clip(text: string | null, max: number): string | null {
  if (text === null) return null
  const one = text.replace(/\s+/g, ' ').trim()
  return one.length > max ? one.slice(0, max - 1) + '…' : one
}
const AGENT_STATES: readonly AgentState[] = ['working', 'blocked', 'waiting', 'done']
export const asState = (v: unknown): AgentState =>
  AGENT_STATES.includes(v as AgentState) ? (v as AgentState) : 'done'

export function mapProjects(result: unknown): Project[] {
  return arr(obj(result).projects).map((raw) => {
    const p = obj(raw)
    return {
      id: String(p.id ?? ''),
      name: str(p.name) ?? '',
      kind: p.kind === 'folder' ? 'folder' : 'git',
      hostId: str(p.hostId),
      path: str(p.path) ?? '',
      hidden: p.hidden === true
    }
  })
}

export function mapWorkspaces(result: unknown): Workspace[] {
  return arr(obj(result).workspaces).map((raw) => {
    const w = obj(raw)
    const s = obj(w.status)
    const state = str(s.state)
    return {
      id: String(w.id ?? ''),
      kind: w.kind === 'folder' ? 'folder' : 'worktree',
      name: str(w.name) ?? '',
      project: str(w.project),
      projectId: str(w.projectId),
      path: str(w.path) ?? '',
      branch: str(w.branch),
      hostId: str(w.hostId),
      state: (['working', 'permission', 'done', 'active', 'inactive'] as const).find((x) => x === state) ?? null,
      unread: s.unread === true,
      terminalCount: num(s.terminalCount) ?? 0,
      lastActivityAt: num(s.lastActivityAt)
    }
  })
}

/** Terminal agents from `agents.list` for one workspace. */
export function mapHostAgents(result: unknown, workspace: Workspace | null): Agent[] {
  return arr(obj(result).agents).map((raw, index) => {
    const a = obj(raw)
    const terminalId = str(a.terminalId)
    return {
      key: `t:${terminalId ?? `${workspace?.id ?? 'focused'}#${index}`}`,
      kind: 'terminal',
      agent: str(a.agent),
      title: clip(str(a.title), 160),
      state: asState(a.state),
      stateStartedAt: num(a.stateStartedAt),
      workspaceId: workspace?.id ?? null,
      workspaceName: workspace?.name ?? null,
      repo: workspace?.project ?? null,
      terminalId,
      paneKey: null,
      sessionId: str(a.sessionId),
      task: clip(str(obj(a.task).title), 200),
      lastMessage: null,
      updatedAt: num(a.stateStartedAt)
    }
  })
}

/** Chat agents from `orca agent list` (terminal agents come from the host API). */
export function mapCliChats(result: unknown, limit = 60): Agent[] {
  return arr(obj(result).agents)
    .map(obj)
    .filter((a) => a.kind === 'chat')
    .sort((a, b) => (num(b.updatedAt) ?? 0) - (num(a.updatedAt) ?? 0))
    .slice(0, limit)
    .map((a): Agent => ({
      key: `c:${String(a.orcaSessionId ?? a.paneKey ?? '')}`,
      kind: 'chat',
      agent: str(a.agent),
      title: clip(str(a.title), 160),
      state: asState(a.state),
      stateStartedAt: null,
      workspaceId: str(a.worktreeId),
      workspaceName: str(a.workspace),
      repo: str(a.repo),
      terminalId: null,
      sessionId: str(a.orcaSessionId),
      task: null,
      paneKey: str(a.paneKey),
      lastMessage: clip(str(a.lastAssistantMessage), 400),
      updatedAt: num(a.updatedAt)
    }))
}

export function mapAutomations(result: unknown): Automation[] {
  return arr(obj(result).automations).map((raw) => {
    const a = obj(raw)
    return {
      id: String(a.id ?? ''),
      name: str(a.name) ?? '',
      agent: str(a.agent) ?? '',
      prompt: clip(str(a.prompt), 600) ?? '',
      projectId: str(a.projectId),
      workspaceId: str(a.workspaceId),
      schedule: str(a.schedule),
      timezone: str(a.timezone) ?? '',
      enabled: a.enabled !== false,
      nextRunAt: num(a.nextRunAt),
      lastRunAt: num(a.lastRunAt)
    }
  })
}

/** `orca automations runs`: shape kept loose, since its fields are not part of the plugin API. */
export function mapAutomationRuns(result: unknown, names: Map<string, string>): AutomationRun[] {
  return arr(obj(result).runs).map((raw, index) => {
    const r = obj(raw)
    const automationId = str(r.automationId) ?? str(obj(r.automation).id)
    return {
      id: String(r.id ?? r.runId ?? index),
      automationId,
      automationName: str(r.automationName) ?? str(obj(r.automation).name) ?? (automationId ? names.get(automationId) ?? null : null),
      status: str(r.status) ?? str(r.state) ?? 'unknown',
      startedAt: toMs(r.startedAt ?? r.createdAt),
      finishedAt: toMs(r.finishedAt ?? r.endedAt ?? r.completedAt)
    }
  })
}

export function mapSessions(result: unknown): Session[] {
  return arr(obj(result).sessions).map((raw) => {
    const s = obj(raw)
    return {
      sessionId: String(s.sessionId ?? ''),
      agent: str(s.agent) ?? '',
      title: clip(str(s.title), 160) ?? '',
      workspaceId: str(s.workspaceId),
      branch: str(s.branch),
      updatedAt: num(s.updatedAt) ?? 0,
      messageCount: num(s.messageCount) ?? 0,
      totalTokens: num(s.totalTokens) ?? 0,
      running: s.running === true
    }
  })
}

export function mapBots(result: unknown): Bot[] {
  return arr(obj(result).bots).map((raw) => {
    const b = obj(raw)
    return {
      id: String(b.id ?? ''),
      name: str(b.name) ?? '',
      agent: str(b.agent),
      paused: b.paused === true,
      specialty: clip(str(b.specialty), 240),
      chatCount: num(obj(b.chats).count) ?? 0
    }
  })
}

export function mapOrchestration(result: unknown): OrchestrationRun[] {
  return arr(obj(result).runs).map((raw) => {
    const r = obj(raw)
    return { id: String(r.id ?? ''), objective: clip(str(r.objective), 240) ?? '', legacy: r.legacy === true }
  })
}

const TOOL_INPUT_KEYS = ['command', 'file_path', 'path', 'pattern', 'url', 'query', 'description', 'prompt']

/** A one-line hint of what a tool call did: its command, file or pattern. */
export function summarizeToolInput(input: unknown): string | null {
  const o = obj(input)
  for (const key of TOOL_INPUT_KEYS) {
    const value = str(o[key])
    if (value) return clip(value, 140)
  }
  return null
}

export function stateTone(state: AgentState): ActivityItem['tone'] {
  if (state === 'blocked' || state === 'waiting') return 'warning'
  if (state === 'done') return 'success'
  return 'accent'
}

export function stateVerb(state: AgentState): string {
  switch (state) {
    case 'working':
      return 'is working'
    case 'blocked':
      return 'is blocked and needs you'
    case 'waiting':
      return 'is waiting for you'
    case 'done':
      return 'finished'
  }
}
