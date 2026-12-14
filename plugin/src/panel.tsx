// TabBoard's panel in Orca's right sidebar: is the server up, where to point the tablet, pairing,
// and the paired tablets. No build step: Orca strips the types and compiles the JSX on load.
import {
  atom,
  Badge,
  Button,
  Callout,
  Card,
  EmptyState,
  Heading,
  IconButton,
  KeyValue,
  plugin,
  read,
  RelativeTime,
  Row,
  set,
  Spinner,
  Stack,
  Text,
  type PanelContext
} from 'orca'
import type { PanelDevice, PanelStatus } from './protocol'

const status = atom<PanelStatus | null>(null)
const busy = atom(false)
const failure = atom<string | null>(null)

async function call(run: () => Promise<PanelStatus>): Promise<void> {
  set(busy, true)
  set(failure, null)
  try {
    set(status, await run())
  } catch (error) {
    set(failure, error instanceof Error ? error.message : String(error))
  } finally {
    set(busy, false)
  }
}

export function setup(ctx: PanelContext): void {
  ctx.subscriptions.push(plugin.on('tabboard.status', (payload) => set(status, payload)))
  void call(() => plugin.request('tabboard.status'))
}

function Pairing({ s }: { s: PanelStatus }) {
  const working = read(busy)
  if (s.pairing) {
    return (
      <Card title="Pairing code" description="Enter it in TabBoard on the tablet.">
        <Stack gap="sm">
          <Heading level={1}>{s.pairing.code.slice(0, 3) + ' ' + s.pairing.code.slice(3)}</Heading>
          <Text muted size="sm">
            Expires <RelativeTime at={s.pairing.expiresAt} />
          </Text>
          <Row gap="xs">
            <Button variant="ghost" disabled={working} onPress={() => call(() => plugin.request('tabboard.pair.open'))}>
              New code
            </Button>
            <Button variant="ghost" disabled={working} onPress={() => call(() => plugin.request('tabboard.pair.close'))}>
              Cancel
            </Button>
          </Row>
        </Stack>
      </Card>
    )
  }
  return (
    <Card title="Connect a tablet" description="Open TabBoard on the tablet, on the same Wi-Fi. This PC shows up there.">
      <Stack gap="sm">
        <KeyValue items={s.addresses.slice(0, 4).map((a) => ({ label: a.name, value: `${a.address}:${s.port}`, code: true }))} />
        <Row>
          <Button icon="link" disabled={working || !s.listening} onPress={() => call(() => plugin.request('tabboard.pair.open'))}>
            Pair a tablet
          </Button>
        </Row>
      </Stack>
    </Card>
  )
}

function DeviceRow({ d }: { d: PanelDevice }) {
  return (
    <Row justify="between" align="center">
      <Stack gap="none">
        <Row gap="xs" align="center">
          <Text weight="medium">{d.name}</Text>
          <Badge tone={d.online ? 'success' : 'neutral'}>{d.online ? 'Connected' : 'Offline'}</Badge>
        </Row>
        <Text muted size="xs">
          {d.online && d.address ? `${d.address} · ` : ''}
          {d.lastSeenAt ? (
            <>
              seen <RelativeTime at={d.lastSeenAt} />
            </>
          ) : (
            'never connected'
          )}
        </Text>
      </Stack>
      <IconButton
        icon="delete"
        label={`Remove ${d.name}`}
        tooltip="Forget this tablet; it must pair again"
        variant="ghost"
        onPress={() => call(() => plugin.request('tabboard.device.revoke', { deviceId: d.deviceId }))}
      />
    </Row>
  )
}

export default function Panel() {
  const s = read(status)
  const error = read(failure)
  if (!s) return <Spinner label="Starting TabBoard" />
  return (
    <Stack gap="md">
      <Row justify="between" align="center">
        <Heading>TabBoard</Heading>
        <Badge tone={s.listening ? 'success' : 'danger'}>{s.listening ? 'Listening' : 'Off'}</Badge>
      </Row>
      {s.error ? (
        <Callout tone="danger" title="The server is not running">
          <Stack gap="sm">
            <Text>{s.error}</Text>
            <Row>
              <Button size="sm" onPress={() => call(() => plugin.request('tabboard.restart'))}>
                Try again
              </Button>
            </Row>
          </Stack>
        </Callout>
      ) : null}
      {error ? <Callout tone="warning">{error}</Callout> : null}
      <Pairing s={s} />
      <Card title="Tablets">
        {s.devices.length ? (
          <Stack gap="sm">
            {s.devices.map((d) => (
              <DeviceRow d={d} />
            ))}
          </Stack>
        ) : (
          <EmptyState icon="plug" title="No tablet paired yet" description="Pair one to see agents, workspaces and automations on it." />
        )}
      </Card>
      <Text muted size="xs">
        {s.serverName} · actions from tablets {s.actionsAllowed ? 'allowed' : 'off'} · discovery {s.discovery ? 'on' : 'off'}. Change
        these in Settings → Plugins → TabBoard.
      </Text>
    </Stack>
  )
}
