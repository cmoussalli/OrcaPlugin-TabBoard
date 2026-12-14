// The Orca CLI, for what the host API does not give a plugin yet: chat agents, bots, automation
// run history, orchestration runs and "run an automation now". A worker is Orca's own Electron
// binary running as Node, so the launcher Orca ships in its resources is the reliable target.
import { execFile } from 'node:child_process'
import { accessSync, constants } from 'node:fs'
import path from 'node:path'

export type CliRunner = (args: string[], options?: { timeoutMs?: number }) => Promise<unknown>

export class CliError extends Error {
  readonly code: string
  constructor(code: string, message: string) {
    super(message)
    this.code = code
  }
}

function executable(file: string): boolean {
  try {
    accessSync(file, constants.X_OK)
    return true
  } catch {
    return false
  }
}

/** Where Orca's CLI is, best guess first. `override` is the person's setting. */
export function cliCandidates(env: {
  platform: string
  execPath: string
  override?: string | null
  envCommand?: string | null
}): string[] {
  const list: string[] = []
  if (env.override) list.push(env.override)
  if (env.envCommand) list.push(env.envCommand)
  const p = env.platform === 'win32' ? path.win32 : path.posix
  const exeDir = p.dirname(env.execPath)
  if (env.platform === 'darwin') {
    list.push(p.join(p.dirname(exeDir), 'Resources', 'bin', 'orca'))
  } else if (env.platform === 'win32') {
    list.push(p.join(exeDir, 'resources', 'bin', 'orca.exe'))
  } else {
    list.push(p.join(exeDir, 'resources', 'bin', 'orca-ide'))
  }
  return list
}

export function resolveCli(override?: string | null): string | null {
  const candidates = cliCandidates({
    platform: process.platform,
    execPath: process.execPath,
    override,
    envCommand: process.env.ORCA_CLI_COMMAND ?? null
  })
  return candidates.find(executable) ?? null
}

/** Runs `orca <args> --json` and answers its `result`, or throws a CliError. */
export function createCliRunner(getOverride: () => string | null): CliRunner {
  return (args, options) =>
    new Promise((resolve, reject) => {
      const cli = resolveCli(getOverride())
      if (!cli) {
        reject(new CliError('cli_missing', 'Orca CLI not found; set its path in TabBoard settings'))
        return
      }
      execFile(
        cli,
        [...args, '--json'],
        { windowsHide: true, timeout: options?.timeoutMs ?? 15_000, maxBuffer: 16 * 1024 * 1024, encoding: 'utf8' },
        (error, stdout) => {
          // The CLI prints its JSON envelope even when it exits non-zero.
          const text = String(stdout ?? '').trim()
          if (!text) {
            reject(new CliError('cli_failed', error?.message ?? 'no output'))
            return
          }
          let envelope: { ok?: boolean; result?: unknown; error?: { code?: string; message?: string } }
          try {
            envelope = JSON.parse(text)
          } catch {
            reject(new CliError('cli_bad_output', text.slice(0, 200)))
            return
          }
          if (envelope.ok === false) {
            reject(new CliError(envelope.error?.code ?? 'cli_failed', envelope.error?.message ?? 'failed'))
            return
          }
          resolve(envelope.result)
        }
      )
    })
}
