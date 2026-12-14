// What a paired tablet may ask Orca to do. Each action checks its own parameters; the tablet
// asks the person to confirm before it sends one. Replies only reach an agent that Orca reports
// as blocked or waiting, so a tablet cannot type into an arbitrary terminal.
import type { HostApi } from 'orca/host'
import type { CliRunner } from './cli.ts'
import type { Collector } from './collector.ts'
import { READ_ACTIONS, type ActionName } from './wire.ts'

export const MAX_REPLY_CHARS = 4000
export const MAX_PROMPT_CHARS = 8000

export class ActionError extends Error {
  readonly code: string
  constructor(code: string, message: string) {
    super(message)
    this.code = code
  }
}

const AGENT_ID = /^[a-z0-9][a-z0-9-]{0,31}$/
const UUIDISH = /^[A-Za-z0-9_:.\-/\\]{1,300}$/

function need(params: Record<string, unknown>, key: string, pattern = UUIDISH): string {
  const value = params[key]
  if (typeof value !== 'string' || !pattern.test(value)) throw new ActionError('invalid_params', `${key} is missing or malformed`)
  return value
}

function text(params: Record<string, unknown>, key: string, max: number, required: boolean): string | undefined {
  const value = params[key]
  if (value === undefined || value === null || value === '') {
    if (required) throw new ActionError('invalid_params', `${key} is required`)
    return undefined
  }
  if (typeof value !== 'string') throw new ActionError('invalid_params', `${key} must be text`)
  if (value.length > max) throw new ActionError('invalid_params', `${key} is longer than ${max} characters`)
  return value
}

export type ActionDeps = {
  host: HostApi<'worker'>
  cli: CliRunner
  collector: Collector
  actionsAllowed: () => boolean
}

export async function runAction(deps: ActionDeps, name: ActionName, params: Record<string, unknown>): Promise<unknown> {
  if (!READ_ACTIONS.includes(name) && !deps.actionsAllowed()) {
    throw new ActionError('actions_disabled', 'Actions are turned off in TabBoard settings on the PC')
  }
  const { host, cli, collector } = deps
  switch (name) {
    case 'workspace.open':
      return host.call('workspace.open', { workspaceId: need(params, 'workspaceId') })

    case 'terminal.focus':
      return host.call('terminal.focus', { terminalId: need(params, 'terminalId') })

    case 'terminal.read': {
      const maxLines = typeof params.maxLines === 'number' ? Math.max(1, Math.min(400, Math.floor(params.maxLines))) : 120
      return host.call('terminal.read', { terminalId: need(params, 'terminalId'), maxLines })
    }

    case 'agent.reply': {
      const key = need(params, 'agentKey')
      const reply = text(params, 'text', MAX_REPLY_CHARS, true) as string
      const agent = (collector.get('agents') ?? []).find((a) => a.key === key)
      if (!agent) throw new ActionError('not_found', 'That agent is no longer open')
      if (agent.state !== 'blocked' && agent.state !== 'waiting') {
        throw new ActionError('not_waiting', 'That agent is not waiting for a reply any more')
      }
      if (agent.kind === 'terminal') {
        if (!agent.terminalId) throw new ActionError('not_found', 'That agent has no terminal')
        return host.call('terminal.sendText', { terminalId: agent.terminalId, text: reply, enter: true })
      }
      if (!agent.sessionId) throw new ActionError('not_found', 'That chat has no session id')
      return cli(['agent', 'send', agent.sessionId, reply])
    }

    case 'agent.launch': {
      const workspaceId = need(params, 'workspaceId')
      const agent = need(params, 'agent', AGENT_ID)
      const prompt = text(params, 'prompt', MAX_PROMPT_CHARS, false)
      return host.call('agent.launch', prompt ? { workspaceId, agent, prompt } : { workspaceId, agent })
    }

    case 'agent.resume': {
      const workspaceId = need(params, 'workspaceId')
      const agent = need(params, 'agent', AGENT_ID)
      const sessionId = need(params, 'sessionId')
      // The host checks the agent id against the kinds it can resume.
      return host.call('agent.resume', { workspaceId, agent: agent as 'claude', sessionId })
    }

    case 'automation.run': {
      const automationId = need(params, 'automationId', /^[0-9a-fA-F-]{8,64}$/)
      if (!(collector.get('automations') ?? []).some((a) => a.id === automationId)) {
        throw new ActionError('not_found', 'No such automation')
      }
      return cli(['automations', 'run', automationId], { timeoutMs: 30_000 })
    }
  }
}
