import { assert, test } from 'orca/testing'
import { mapBots, mapCliChats, mapWorkspaces, summarizeToolInput, toMs } from './mappers.ts'

test('maps CLI chats, newest first, and skips terminal rows', () => {
  const chats = mapCliChats({
    agents: [
      { orcaSessionId: 'a', kind: 'chat', agent: 'claude', state: 'done', workspace: 'w', repo: 'R', updatedAt: 1, paneKey: 'p-a' },
      { orcaSessionId: 'b', kind: 'chat', agent: 'codex', state: 'waiting', workspace: 'w', repo: 'R', updatedAt: 5, title: 'Fix   it' },
      { orcaSessionId: 'c', kind: 'terminal', state: 'working' }
    ]
  })
  assert.deepEqual(
    chats.map((c) => [c.key, c.state, c.title]),
    [
      ['c:b', 'waiting', 'Fix it'],
      ['c:a', 'done', null]
    ]
  )
  assert.equal(chats[1].paneKey, 'p-a')
})

test('maps workspaces with status', () => {
  const [w] = mapWorkspaces({
    workspaces: [
      {
        id: 'w1',
        kind: 'worktree',
        name: 'feat',
        path: '/x',
        branch: 'feat',
        hostId: 'local',
        status: { state: 'permission', unread: true, terminalCount: 2, lastActivityAt: 9 }
      }
    ]
  })
  assert.equal(w.state, 'permission')
  assert.equal(w.terminalCount, 2)
  assert.equal(w.unread, true)
})

test('summarizes tool input by its most telling field', () => {
  assert.equal(summarizeToolInput({ command: 'dotnet build', description: 'Build' }), 'dotnet build')
  assert.equal(summarizeToolInput({ file_path: 'src/a.ts' }), 'src/a.ts')
  assert.equal(summarizeToolInput('nope'), null)
})

test('reads times in ms, seconds or ISO', () => {
  assert.equal(toMs(1_700_000_000), 1_700_000_000_000)
  assert.equal(toMs(1_700_000_000_000), 1_700_000_000_000)
  assert.equal(toMs('2026-01-01T00:00:00Z'), Date.UTC(2026, 0, 1))
  assert.equal(toMs('soon'), null)
})

test('maps bots', () => {
  const [bot] = mapBots({ bots: [{ id: 'b', name: 'Nemo', agent: 'claude', paused: false, chats: { count: 3 } }] })
  assert.deepEqual([bot.name, bot.chatCount, bot.paused], ['Nemo', 3, false])
})
