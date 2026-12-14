# TabBoard: Orca plugin

Turns an Android tablet into a live dashboard for your Orca workflow. The plugin runs a small
server inside Orca; the [TabBoard app](../app) connects to it over Wi-Fi.

What the tablet sees: agents that need you (blocked or waiting), working agents and chats,
workspaces and their state, automations and recent runs, bots, session history, orchestration
runs, CPU and memory, and a live feed of tool calls and state changes.

What the tablet can do, each after a confirmation on the tablet: reply to a blocked or waiting
agent, show a workspace or terminal on the PC, launch or resume an agent, run an automation.

## Install for development

```sh
orca plugin validate ./plugin
orca plugin test ./plugin
orca plugin dev load ./plugin
```

`dev load` lists the access TabBoard asks for. Read it and approve it yourself:

| Capability | Why |
| --- | --- |
| `workspace:read`, `agent:read`, `automation:read`, `history:read`, `terminal:read` | Fill the dashboard |
| `workspace:write`, `terminal:send`, `agent:launch` | Tablet actions (open, focus, reply, launch, resume) |
| `storage:own`, `secrets:own`, `settings:own` | Paired tablets, their tokens, the settings below |

The plugin also opens a TCP port on your network (47821) and, unless you turn discovery off,
broadcasts a UDP beacon (47820). It runs the Orca CLI that ships with Orca for chats, bots,
automation runs and orchestration.

## Pairing a tablet

1. Open the **TabBoard** panel in Orca (or run *TabBoard: Pair a tablet*).
2. Press **Pair a tablet**. A 6-digit code appears for two minutes.
3. In the app, pick this PC under *On this network* (or type one of the addresses shown in the
   panel) and enter the code.

When Windows asks, allow Orca on **private** networks. Paired tablets are listed in the panel;
removing one there disconnects it and forgets its token.

## Settings

| Setting | Default | |
| --- | --- | --- |
| Port | 47821 | TCP port tablets connect to |
| Listen address | 0.0.0.0 | Every adapter; enter one address to limit it to that network |
| Let tablets find this PC | on | UDP beacon on port 47820 with this PC's name and addresses |
| Allow actions from tablets | on | Off: tablets only watch (terminal reading still works) |
| Name shown on tablets | (computer name) | |
| Orca CLI path | (bundled CLI) | |

## Security

Traffic is plain `ws://` in v1: use TabBoard on networks you trust. Details and limits are in
[docs/PROTOCOL.md](../docs/PROTOCOL.md#security-model-and-its-limits).

## Layout

| File | |
| --- | --- |
| `src/worker.ts` | Activation: settings, server, discovery, panel requests, commands, events |
| `src/server.ts` | HTTP + WebSocket server, handshake, actions, broadcasting |
| `src/ws.ts` | Minimal RFC 6455 WebSocket (no dependencies) |
| `src/pairing.ts` | Pairing codes, device tokens, HMAC challenge |
| `src/collector.ts` | Polls the host API and CLI while a tablet is connected, turns events into activity |
| `src/mappers.ts` | Host API / CLI results → wire sections |
| `src/actions.ts` | Tablet actions and their checks |
| `src/discovery.ts` | UDP beacon |
| `src/wire.ts` | Protocol types (mirrored in the app's `TabBoard.Core`) |
| `src/panel.tsx` | The TabBoard panel in Orca |
| `tools/dev-server.ts` | Stand-alone demo server with fake data, for working on the app without Orca |

## Demo server

```sh
node plugin/tools/dev-server.ts --port 47821 --code 123456
```

Serves made-up workspaces, agents (whose states cycle), automations, sessions and a stream of
tool calls. Pairing code 123456 stays open. Needs Node 23.6+, which runs the TypeScript
directly. Paired tablets are kept in memory only: after restarting the demo server, pair again.
