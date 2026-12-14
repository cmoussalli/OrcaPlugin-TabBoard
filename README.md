# TabBoard

A tablet dashboard for the Orca development workflow.

| Part | Folder | |
| --- | --- | --- |
| Orca plugin | [`plugin/`](plugin) | Reads agents, chats, workspaces, automations and runs, bots, sessions and live tool calls; serves them over Wi-Fi |
| Tablet app | [`app/`](app) | .NET MAUI (Android) dashboard that pairs with the plugin |
| Protocol | [`docs/PROTOCOL.md`](docs/PROTOCOL.md) | WebSocket protocol, pairing and security limits |

```
 Orca (PC)                                       Android tablet
 ┌──────────────────────────────┐   Wi-Fi        ┌──────────────────────┐
 │ TabBoard plugin (worker)     │  ws://:47821   │ TabBoard app (MAUI)  │
 │  host API + orca CLI ──▶ collector ──────────▶ │  dashboard           │
 │  actions ◀──────────────────────────────────── │  confirm → action    │
 │  UDP beacon :47820 ─────────────────────────▶  │  discovery           │
 └──────────────────────────────┘                └──────────────────────┘
```

## Quick start

1. **Plugin.** `orca plugin dev load ./plugin`, then approve the access it lists (see
   [plugin/README.md](plugin/README.md)). Open the TabBoard panel and press **Pair a tablet**.
2. **App.** With the tablet connected over USB (developer mode on):
   ```sh
   cd app/TabBoard
   dotnet build -t:Run -f net10.0-android
   ```
3. On the tablet, pick your PC under *On this network* and enter the 6-digit code.

Tablet and PC must be on the same network, and Windows must allow Orca through the firewall on
private networks (TCP 47821, UDP 47820).

## The app

- **Board.** Three columns in landscape: *Needs you* / *Working* / *Recently finished* agents;
  workspaces, automations and recent runs; live activity, bots and sessions. Narrow screens get tabs.
- **Agent page.** The agent's terminal (refreshed every 4 s), quick replies (yes, no, continue, 1, 2)
  and a reply box. Replies only go through while the agent is blocked or waiting.
- **Actions.** Show a workspace or terminal on the PC, launch an agent in a workspace, resume a
  session, run an automation. Each asks for confirmation first.
- Reconnects on its own (1 s → 30 s backoff), follows the PC to a new address from its beacon,
  and keeps the screen on while the board is open.

## Development

| | |
| --- | --- |
| Plugin tests | `orca plugin test ./plugin` |
| Plugin checks | `orca plugin validate ./plugin` and `orca plugin check ./plugin` |
| App core tests | `dotnet test app/TabBoard.Core.Tests` |
| Interop test against a running server | `TABBOARD_INTEROP=127.0.0.1:47821:123456 dotnet test app/TabBoard.Core.Tests` |
| Demo server (no Orca needed) | `node plugin/tools/dev-server.ts --port 47821 --code 123456` |
| Tablet over USB to a demo server on the PC | `adb reverse tcp:47821 tcp:47821`, then connect to `127.0.0.1` |

`app/TabBoard.Core` holds the protocol, the client and the dashboard state with no MAUI
dependency, so it is tested on the desktop. `ITransport` keeps the transport separate for the
planned Bluetooth bridge.

## Status and plans

v1: Wi-Fi, Android, monitor + confirmed actions. Planned: QR pairing, TLS, Bluetooth through a
.NET RFCOMM sidecar on the PC speaking the same protocol.
