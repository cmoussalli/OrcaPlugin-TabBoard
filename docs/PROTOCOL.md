# TabBoard wire protocol, version 1

The Orca plugin (`plugin/`) runs a small server on the PC; the tablet app (`app/`) connects to it.
The plugin's `src/wire.ts` and the app's `TabBoard.Core/Protocol` describe the same messages:
change both together.

## Transport

| What | Where |
| --- | --- |
| WebSocket | `ws://<pc>:47821/ws` (port is the plugin's `port` setting) |
| Info | `GET http://<pc>:47821/` returns `{ "svc": "tabboard", "v": 1, "serverId", "name", "ws": "/ws" }` |
| Discovery | UDP broadcast to port **47820** about every 2 s |

Every message is one JSON object in one WebSocket **text** frame, with `t` naming its type.
Frames from the tablet must be masked (RFC 6455); a frame larger than 256 KiB closes the
connection. The server pings every 15 s and drops a connection that has been silent for 45 s.
At most 16 connections are open at once.

Discovery beacon:

```json
{ "svc": "tabboard", "v": 1, "serverId": "…", "name": "CMSME", "port": 47821, "addresses": ["192.168.0.147"] }
```

The app connects to the address the datagram came from, falling back to `addresses`.

## Handshake

```
tablet                              PC
  │ ── connect /ws ───────────────▶ │
  │ ◀── challenge {nonce} ───────── │
  │ ── auth {deviceId, proof} ────▶ │   paired before: proof = hex HMAC-SHA256(key = token, msg = nonce)
  │      or pair {deviceId, code}   │   first time:    6-digit code shown in Orca's TabBoard panel
  │ ◀── paired {token}  (pair only) │
  │ ◀── ready {actionsAllowed} ──── │
  │ ◀── snapshot {sections} ─────── │
  │ ◀── section / activity … ────── │   from then on, as things change
```

The tablet has 15 s to send `auth` or `pair`; anything else before then is refused with `bad_message`.

### Server → tablet

| `t` | Fields | Meaning |
| --- | --- | --- |
| `challenge` | `v`, `serverId`, `serverName`, `nonce` | First message on every connection |
| `paired` | `deviceId`, `token`, `serverId` | Pairing worked; the tablet stores `token` |
| `ready` | `deviceId`, `actionsAllowed` | Authenticated; a `snapshot` follows |
| `snapshot` | `rev`, `sections` | Every section at once |
| `section` | `rev`, `name`, `data` | One section, replaced whole |
| `activity` | `item` | One new activity item (also kept in the `activity` section) |
| `result` | `id`, `ok`, `data?`, `error?: {code, message}` | Answer to an `action` with the same `id` |
| `error` | `code`, `message` | See below; the server closes the connection after most of these |

Error codes: `bad_message`, `unsupported_version`, `auth_failed`, `pairing_closed`,
`pairing_failed`, `revoked`, `too_many_devices`. On `auth_failed` or `revoked` the app forgets
its pairing with that PC. `revoked` is sent to a connected tablet removed in Orca (close code 4001).

### Tablet → server

| `t` | Fields |
| --- | --- |
| `auth` | `v` (= 1), `deviceId`, `proof` |
| `pair` | `v` (= 1), `deviceId`, `deviceName`, `code` |
| `action` | `id` (tablet-chosen), `name`, `params` |
| `resync` | – asks for a fresh `snapshot` (the app sends it when it wakes up) |

## Sections

| Name | Content | Refreshed every |
| --- | --- | --- |
| `server` | name, platform, host API, plugin version, `actionsAllowed` | on change |
| `machine` | CPU %, memory, uptime | 3 s |
| `workspaces` | worktrees and folders: state (`working`, `permission`, `done`, …), branch, terminals | 5 s and on events |
| `agents` | terminal agents and chat agents: `state` (`working`, `blocked`, `waiting`, `done`), title, task, last message | 5 s (chats 8 s) and on `agent.status.changed` |
| `projects` | repos and folders | 60 s |
| `automations` | schedules, next and last run, enabled | 30 s |
| `automationRuns` | the 25 most recent runs | 20 s |
| `sessions` | recent agent sessions with message and token counts | 30 s |
| `bots` | Orca bots | 60 s |
| `orchestration` | orchestration runs | 30 s |
| `activity` | the last 200 events: state changes, tool calls, runs, tablet actions | live |

The plugin reads Orca only while at least one tablet is connected. A source whose capability
or command is unavailable is turned off and its section stays absent; the app hides it.
Field-by-field types are in `plugin/src/wire.ts`.

## Actions

The app asks the person to confirm every action before sending it. If **Allow actions** is off
in the plugin's settings, every action except `terminal.read` is refused with `actions_disabled`.

| `name` | `params` | Does |
| --- | --- | --- |
| `terminal.read` | `terminalId`, `maxLines?` (1–400, default 120) | Returns the terminal's last lines |
| `workspace.open` | `workspaceId` | Shows the workspace in Orca |
| `terminal.focus` | `terminalId` | Focuses the terminal in Orca |
| `agent.reply` | `agentKey`, `text` (≤ 4000 chars) | Types `text` + Enter into a terminal agent, or sends it to a chat. **Only** when the agent is `blocked` or `waiting`, otherwise `not_waiting` |
| `agent.launch` | `workspaceId`, `agent`, `prompt?` (≤ 8000 chars) | Starts an agent in a workspace |
| `agent.resume` | `workspaceId`, `agent`, `sessionId` | Resumes a past session |
| `automation.run` | `automationId` | Runs an automation now (it must exist) |

Action error codes: `actions_disabled`, `invalid_params`, `not_found`, `not_waiting`, plus any
code Orca's host API or CLI returns. The app gives up on a result after 45 s.

## Security model and its limits

- **Pairing.** Pressing *Pair a tablet* in Orca opens a 6-digit code for 120 s. It allows 5
  wrong attempts and works once. Up to 10 tablets can be paired. Each one receives a random
  256-bit token, kept in the plugin's secrets on the PC and in Android SecureStorage on the tablet.
- **Reconnecting.** The token never crosses the network again: the tablet answers a fresh
  random nonce with an HMAC of it, compared in constant time.
- **Removing.** Removing a tablet in Orca's TabBoard panel deletes its token and disconnects it.
- **No encryption yet.** v1 uses plain `ws://`. Anyone on the same network can read the
  dashboard traffic (agent titles, terminal lines, replies) and **can capture the token during
  pairing**. Pair and use TabBoard only on a network you trust. TLS with a pinned certificate
  is planned.
- **What a tablet can do.** It cannot run arbitrary commands. Replies only go to agents Orca
  reports as waiting; launching and resuming use Orca's own agent list; everything can be
  switched off with **Allow actions**.
- **Firewall.** Windows asks whether to allow Orca on the network the first time the server
  listens. Allow it for *private* networks, or open TCP 47821 (and UDP 47820 for discovery).

## Planned

- QR-code pairing (the panel shows a code that holds the address and pairing code).
- Bluetooth: a small .NET RFCOMM sidecar on the PC that bridges to the same WebSocket protocol;
  the app's `ITransport` already separates the protocol from the transport.
- TLS (`wss://`) with certificate pinning at pairing.
