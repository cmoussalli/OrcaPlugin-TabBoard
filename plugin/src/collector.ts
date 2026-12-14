// Gathers everything TabBoard shows: host API reads, live agent/workspace events, agent tool
// hooks, and CLI reads for what the host API lacks. Each section is replaced whole when its JSON
// changes. Polling only runs while at least one tablet is connected.
import os from 'node:os'
import type { HostApi } from 'orca/host'
import type { CliRunner } from './cli.ts'
import {
  mapAutomationRuns,
  mapAutomations,
  mapBots,
  mapCliChats,
  mapHostAgents,
  mapOrchestration,
  mapProjects,
  mapSessions,
  mapWorkspaces,
  stateTone,
  stateVerb,
  summarizeToolInput,
  asState
} from './mappers.ts'
import type { ActivityItem, Agent, MachineInfo, SectionName, Sections, ServerInfo, Workspace } from './wire.ts'

export const ACTIVITY_LIMIT = 200

type SourceName = 'machine' | 'workspaces' | 'agents' | 'chats' | 'projects' | 'automations' | 'automationRuns' | 'sessions' | 'bots' | 'orchestration'

/** Seconds between reads of each source while a tablet is connected. */
export const INTERVALS: Record<SourceName, number> = {
  machine: 3,
  workspaces: 5,
  agents: 5,
  chats: 8,
  projects: 60,
  automations: 30,
  automationRuns: 20,
  sessions: 30,
  bots: 60,
  orchestration: 30
}

export type CollectorDeps = {
  host: HostApi<'worker'>
  hostMinor: number
  cli: CliRunner
  log: (message: string) => void
  server: ServerInfo
  now?: () => number
}

export type CollectorListener = {
  onSection<K extends SectionName>(name: K, data: Sections[K], rev: number): void
  onActivity(item: ActivityItem): void
}

let activitySeq = 0

export class Collector {
  private readonly deps: CollectorDeps
  private readonly now: () => number
  private readonly data: Partial<Sections> = {}
  private readonly json = new Map<SectionName, string>()
  private rev = 0
  private readonly lastRun = new Map<SourceName, number>()
  private readonly running = new Set<SourceName>()
  private readonly disabled = new Set<SourceName>()
  private readonly loggedErrors = new Map<SourceName, string>()
  private timer: ReturnType<typeof setInterval> | null = null
  private hostAgents: Agent[] = []
  private chats: Agent[] = []
  private cpuPrev: { idle: number; total: number } | null = null
  private agentsRefresh: ReturnType<typeof setTimeout> | null = null
  listener: CollectorListener | null = null

  constructor(deps: CollectorDeps) {
    this.deps = deps
    this.now = deps.now ?? Date.now
    this.put('server', deps.server)
    this.put('activity', [])
  }

  snapshot(): { rev: number; sections: Partial<Sections> } {
    return { rev: this.rev, sections: { ...this.data } }
  }

  get<K extends SectionName>(name: K): Sections[K] | undefined {
    return this.data[name] as Sections[K] | undefined
  }

  updateServer(patch: Partial<ServerInfo>): void {
    this.put('server', { ...(this.data.server as ServerInfo), ...patch })
  }

  /** Starts polling (when a tablet connects) or stops it (when the last one leaves). */
  setActive(active: boolean): void {
    if (active && !this.timer) {
      this.lastRun.clear()
      this.timer = setInterval(() => void this.tick(), 1000)
      void this.tick()
    } else if (!active && this.timer) {
      clearInterval(this.timer)
      this.timer = null
    }
  }

  get active(): boolean {
    return this.timer !== null
  }

  dispose(): void {
    this.setActive(false)
    if (this.agentsRefresh) clearTimeout(this.agentsRefresh)
  }

  /** Runs every source that is due; `force` runs them all now (for tests and resyncs). */
  async tick(force = false): Promise<void> {
    const now = this.now()
    const due = (Object.keys(INTERVALS) as SourceName[]).filter((name) => {
      if (this.disabled.has(name) || this.running.has(name)) return false
      const last = this.lastRun.get(name)
      return force || last === undefined || now - last >= INTERVALS[name] * 1000
    })
    // First the lists other sources read: agents need workspaces, runs need automation names.
    const first: SourceName[] = due.filter((n) => n === 'workspaces' || n === 'automations')
    await Promise.all(first.map((n) => this.run(n)))
    await Promise.all(due.filter((n) => !first.includes(n)).map((n) => this.run(n)))
  }

  private async run(name: SourceName): Promise<void> {
    this.running.add(name)
    this.lastRun.set(name, this.now())
    try {
      await this.read(name)
      this.loggedErrors.delete(name)
    } catch (error) {
      const code = (error as { code?: string }).code ?? 'error'
      const message = error instanceof Error ? error.message : String(error)
      if (code === 'capability_denied' || code === 'unknown_method' || code === 'not_permitted') {
        this.disabled.add(name)
        this.deps.log(`TabBoard: ${name} is unavailable (${code}): ${message}`)
      } else if (this.loggedErrors.get(name) !== code) {
        this.loggedErrors.set(name, code)
        this.deps.log(`TabBoard: reading ${name} failed (${code}): ${message}`)
      }
    } finally {
      this.running.delete(name)
    }
  }

  private async read(name: SourceName): Promise<void> {
    const { host, cli } = this.deps
    switch (name) {
      case 'machine':
        this.put('machine', this.sampleMachine())
        return
      case 'workspaces':
        this.put('workspaces', mapWorkspaces(await host.call('workspace.list', { includeStatus: true })))
        return
      case 'agents':
        this.hostAgents = await this.readHostAgents()
        this.publishAgents()
        return
      case 'chats':
        this.chats = mapCliChats(await cli(['agent', 'list']))
        this.publishAgents()
        return
      case 'projects':
        this.put('projects', mapProjects(await host.call('project.list')))
        return
      case 'automations': {
        const automations = mapAutomations(await host.call('automation.list'))
        this.put('automations', automations)
        // Name runs that were read before their automation was known.
        const runs = this.data.automationRuns
        if (runs?.some((r) => !r.automationName && r.automationId)) {
          const names = new Map(automations.map((a) => [a.id, a.name]))
          this.put('automationRuns', runs.map((r) =>
            !r.automationName && r.automationId && names.has(r.automationId) ? { ...r, automationName: names.get(r.automationId) ?? null } : r))
        }
        return
      }
      case 'automationRuns': {
        const names = new Map((this.data.automations ?? []).map((a) => [a.id, a.name]))
        const runs = mapAutomationRuns(await cli(['automations', 'runs', '--limit', '25']), names)
        this.noteNewRuns(runs)
        this.put('automationRuns', runs)
        return
      }
      case 'sessions':
        this.put('sessions', mapSessions(await host.call('agent.listSessions', { limit: 40 })))
        return
      case 'bots':
        this.put('bots', mapBots(await cli(['bot', 'list'])))
        return
      case 'orchestration':
        this.put('orchestration', mapOrchestration(await cli(['orchestration', 'run-list'])))
        return
    }
  }

  /** Terminal agents in every workspace that has terminals (host API 1.10 names the workspace). */
  private async readHostAgents(): Promise<Agent[]> {
    const { host, hostMinor } = this.deps
    if (hostMinor < 10) return mapHostAgents(await host.call('agents.list'), null)
    const busy = (this.data.workspaces ?? []).filter((w) => w.terminalCount > 0)
    const lists = await Promise.all(
      busy.map(async (w) => {
        try {
          return mapHostAgents(await host.call('agents.list', { workspaceId: w.id }), w)
        } catch {
          return [] // The workspace went away between the two reads.
        }
      })
    )
    return lists.flat()
  }

  private publishAgents(): void {
    this.put('agents', [...this.hostAgents, ...this.chats])
  }

  private sampleMachine(): MachineInfo {
    const cpus = os.cpus()
    let idle = 0
    let total = 0
    for (const cpu of cpus) {
      const t = cpu.times
      idle += t.idle
      total += t.user + t.nice + t.sys + t.idle + t.irq
    }
    let cpuPercent = 0
    if (this.cpuPrev && total > this.cpuPrev.total) {
      cpuPercent = Math.round((1 - (idle - this.cpuPrev.idle) / (total - this.cpuPrev.total)) * 100)
    }
    this.cpuPrev = { idle, total }
    const memTotal = os.totalmem()
    return {
      // Whole percent, so idle jitter below 1% does not resend the section every 3 s.
      cpuPercent: Math.max(0, Math.min(100, cpuPercent)),
      memUsedBytes: Math.round((memTotal - os.freemem()) / (64 * 1024 * 1024)) * 64 * 1024 * 1024,
      memTotalBytes: memTotal,
      uptimeSeconds: Math.round(os.uptime() / 60) * 60,
      cores: cpus.length,
      sampledAt: 0
    }
  }

  private seenRunIds: Set<string> | null = null
  private noteNewRuns(runs: Sections['automationRuns']): void {
    const ids = new Set(runs.map((r) => r.id))
    if (this.seenRunIds) {
      for (const run of runs) {
        if (this.seenRunIds.has(run.id)) continue
        this.addActivity({
          kind: 'automation.run',
          title: `Automation ${run.automationName ?? run.automationId ?? ''} ${run.status}`.replace(/\s+/g, ' '),
          detail: null,
          workspaceId: null,
          agentKey: null,
          tone: /fail|error/i.test(run.status) ? 'danger' : 'accent'
        })
      }
    }
    this.seenRunIds = ids
  }

  // ---- Live events ---------------------------------------------------------------------------

  onAgentStatus(event: {
    workspaceId: string | null
    workspaceListId?: string
    paneKey: string
    terminalId?: string
    title?: string
    state: string
    receivedAt: number
    sessionId?: string
  }): void {
    const state = asState(event.state)
    const workspaceId = event.workspaceListId ?? event.workspaceId
    const workspace = (this.data.workspaces ?? []).find((w) => w.id === workspaceId) ?? null
    const match = (a: Agent) =>
      (event.terminalId !== undefined && a.terminalId === event.terminalId) || (a.paneKey !== null && a.paneKey === event.paneKey)
    let agent = this.hostAgents.find(match) ?? this.chats.find(match)
    const previous = agent?.state
    if (agent) {
      agent.state = state
      agent.stateStartedAt = event.receivedAt
      agent.updatedAt = event.receivedAt
      if (event.title) agent.title = event.title
    } else {
      agent = {
        key: event.terminalId ? `t:${event.terminalId}` : `p:${event.paneKey}`,
        kind: event.terminalId ? 'terminal' : 'chat',
        agent: null,
        title: event.title ?? null,
        state,
        stateStartedAt: event.receivedAt,
        workspaceId: workspace?.id ?? workspaceId ?? null,
        workspaceName: workspace?.name ?? null,
        repo: workspace?.project ?? null,
        terminalId: event.terminalId ?? null,
        paneKey: event.paneKey,
        sessionId: event.sessionId ?? null,
        task: null,
        lastMessage: null,
        updatedAt: event.receivedAt
      }
      this.hostAgents.push(agent)
    }
    this.publishAgents()
    if (previous !== state) {
      this.addActivity({
        kind: 'agent.state',
        title: `${agent.title ?? agent.agent ?? 'Agent'} ${stateVerb(state)}`,
        detail: agent.workspaceName ?? workspace?.name ?? null,
        workspaceId: agent.workspaceId,
        agentKey: agent.key,
        tone: stateTone(state)
      })
    }
    this.scheduleAgentsRefresh()
  }

  onWorkspaceEvent(kind: 'workspace.created' | 'workspace.removed', event: { path: string; branch?: string; workspaceListId?: string; workspaceId: string }): void {
    const name = event.branch ?? event.path.split(/[\\/]/).pop() ?? event.path
    this.addActivity({
      kind,
      title: kind === 'workspace.created' ? `Workspace ${name} created` : `Workspace ${name} removed`,
      detail: event.path,
      workspaceId: event.workspaceListId ?? event.workspaceId,
      agentKey: null,
      tone: kind === 'workspace.created' ? 'accent' : 'neutral'
    })
    if (this.active) void this.run('workspaces')
  }

  onToolCall(event: { agent: string; workspaceId: string | null; terminalId?: string; tool: string; input: unknown }): void {
    const workspace: Workspace | undefined = (this.data.workspaces ?? []).find((w) => w.id === event.workspaceId)
    const agent = event.terminalId ? this.hostAgents.find((a) => a.terminalId === event.terminalId) : undefined
    this.addActivity({
      kind: 'agent.tool',
      title: `${event.agent} · ${event.tool}`,
      detail: summarizeToolInput(event.input) ?? workspace?.name ?? null,
      workspaceId: event.workspaceId,
      agentKey: agent?.key ?? (event.terminalId ? `t:${event.terminalId}` : null),
      tone: 'neutral'
    })
  }

  addActivity(item: Omit<ActivityItem, 'id' | 'at'>): ActivityItem {
    const full: ActivityItem = { id: `${this.now().toString(36)}-${(activitySeq++).toString(36)}`, at: this.now(), ...item }
    const list = [full, ...(this.data.activity ?? [])].slice(0, ACTIVITY_LIMIT)
    this.data.activity = list
    this.json.set('activity', '') // The activity message carries it; no section resend.
    this.rev++
    this.listener?.onActivity(full)
    return full
  }

  private scheduleAgentsRefresh(): void {
    if (!this.active || this.agentsRefresh) return
    this.agentsRefresh = setTimeout(() => {
      this.agentsRefresh = null
      void this.run('agents')
      void this.run('chats')
    }, 600)
  }

  /** Stores a section and tells the listener when its JSON changed. */
  private put<K extends SectionName>(name: K, value: Sections[K]): void {
    const text = JSON.stringify(value)
    if (this.json.get(name) === text) return
    this.json.set(name, text)
    this.data[name] = value
    this.rev++
    this.listener?.onSection(name, value, this.rev)
  }
}
