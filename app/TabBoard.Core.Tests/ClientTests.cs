using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using TabBoard.Core.Client;
using TabBoard.Core.Discovery;
using TabBoard.Core.Protocol;
using TabBoard.Core.Transport;

namespace TabBoard.Core.Tests;

/// <summary>A scripted transport: the test plays the plugin.</summary>
internal sealed class FakeTransport : ITransport
{
    private readonly Channel<string?> _toClient = Channel.CreateUnbounded<string?>();
    public Channel<string> Sent { get; } = Channel.CreateUnbounded<string>();
    public ServerEndpoint? Endpoint { get; private set; }
    public bool Disposed { get; private set; }

    public void Push(object message) => _toClient.Writer.TryWrite(JsonSerializer.Serialize(message));
    public void Close() => _toClient.Writer.TryWrite(null);

    public async Task<JsonElement> NextSentAsync()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        return JsonDocument.Parse(await Sent.Reader.ReadAsync(cts.Token)).RootElement.Clone();
    }

    public Task ConnectAsync(ServerEndpoint endpoint, CancellationToken cancellationToken)
    {
        Endpoint = endpoint;
        return Task.CompletedTask;
    }

    public Task SendAsync(string message, CancellationToken cancellationToken)
    {
        Sent.Writer.TryWrite(message);
        return Task.CompletedTask;
    }

    public async Task<string?> ReceiveAsync(CancellationToken cancellationToken) =>
        await _toClient.Reader.ReadAsync(cancellationToken);

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}

public class ClientTests
{
    private static readonly DeviceIdentity Me = new("dev-1", "Test Tab");

    [Fact]
    public void Proof_matches_the_plugin_hmac()
    {
        // Computed by plugin/src/pairing.ts sign('k3y-T0ken_abc', 'n0nce-XYZ') under Node.
        Assert.Equal("f27744401e16a99adc8ab3d4b3586194b253caae673b928ce7ab8c45b4c545c2", Wire.Proof("k3y-T0ken_abc", "n0nce-XYZ"));
    }

    [Fact]
    public async Task Unpaired_server_without_code_asks_for_pairing()
    {
        var transport = new FakeTransport();
        var client = new TabBoardClient(() => transport, new MemoryPairingStore(), Me);
        transport.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n1" });

        var ex = await Assert.ThrowsAsync<TabBoardException>(() => client.ConnectAsync(new ServerEndpoint("10.0.0.2", 47821)));
        Assert.Equal("needs_pairing", ex.Code);
        Assert.Equal("srv", ex.ServerId);
        Assert.Equal("DESK", ex.ServerName);
        Assert.True(transport.Disposed);
        Assert.Equal(ConnectionStatus.Disconnected, client.Status);
    }

    [Fact]
    public async Task Pairs_then_authenticates_with_a_signed_nonce()
    {
        var store = new MemoryPairingStore();
        var first = new FakeTransport();
        var client = new TabBoardClient(() => first, store, Me);
        first.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n1" });
        first.Push(new { t = "paired", deviceId = "dev-1", token = "secret-token", serverId = "srv" });
        first.Push(new { t = "ready", deviceId = "dev-1", actionsAllowed = true });

        await client.ConnectAsync(new ServerEndpoint("10.0.0.2", 47821), "123 456");

        var pair = await first.NextSentAsync();
        Assert.Equal("pair", pair.GetProperty("t").GetString());
        Assert.Equal("123456", pair.GetProperty("code").GetString());
        Assert.Equal(ConnectionStatus.Connected, client.Status);
        Assert.True(client.ActionsAllowed);
        var saved = await store.GetAsync("srv");
        Assert.Equal("secret-token", saved?.Token);
        await client.DisconnectAsync();

        // Next time: no code, the stored token signs the new nonce.
        var second = new FakeTransport();
        var again = new TabBoardClient(() => second, store, Me);
        second.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n2" });
        second.Push(new { t = "ready", deviceId = "dev-1", actionsAllowed = false });
        await again.ConnectAsync(new ServerEndpoint("10.0.0.2", 47821));
        var auth = await second.NextSentAsync();
        Assert.Equal("auth", auth.GetProperty("t").GetString());
        Assert.Equal(Wire.Proof("secret-token", "n2"), auth.GetProperty("proof").GetString());
        Assert.False(again.ActionsAllowed);
        await again.DisconnectAsync();
    }

    [Fact]
    public async Task Rejected_token_forgets_the_pairing()
    {
        var store = new MemoryPairingStore();
        await store.SaveAsync(new PairingRecord { ServerId = "srv", ServerName = "DESK", Host = "h", Port = 1, Token = "old" });
        var transport = new FakeTransport();
        var client = new TabBoardClient(() => transport, store, Me);
        transport.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n" });
        transport.Push(new { t = "error", code = "auth_failed", message = "not paired" });

        var ex = await Assert.ThrowsAsync<TabBoardException>(() => client.ConnectAsync(new ServerEndpoint("h", 1)));
        Assert.Equal("auth_failed", ex.Code);
        Assert.Null(await store.GetAsync("srv"));
    }

    [Fact]
    public async Task Applies_sections_and_correlates_action_results()
    {
        var transport = new FakeTransport();
        var client = new TabBoardClient(() => transport, new MemoryPairingStore(), Me);
        transport.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n" });
        transport.Push(new { t = "paired", deviceId = "dev-1", token = "tok", serverId = "srv" });
        transport.Push(new { t = "ready", deviceId = "dev-1", actionsAllowed = true });
        await client.ConnectAsync(new ServerEndpoint("h", 1), "111111");
        await transport.NextSentAsync(); // pair

        var changed = Channel.CreateUnbounded<string>();
        client.State.Changed += name => changed.Writer.TryWrite(name);
        transport.Push(new
        {
            t = "snapshot",
            rev = 3,
            sections = new
            {
                server = new { serverId = "srv", serverName = "DESK", actionsAllowed = true },
                agents = new[] { new { key = "t:1", kind = "terminal", state = "blocked", title = "Deploy", terminalId = "1" } },
                someFutureSection = new { x = 1 },
            },
        });
        Assert.Equal("*", await changed.Reader.ReadAsync());
        Assert.Equal("DESK", client.State.Server?.ServerName);
        Assert.True(client.State.Agents.Single().NeedsPerson);

        transport.Push(new { t = "activity", item = new { id = "a", at = 1, kind = "agent.tool", title = "claude · Bash", tone = "neutral" } });
        Assert.Equal("activity", await changed.Reader.ReadAsync());
        Assert.Equal("claude · Bash", client.State.Activity[0].Title);

        var pending = client.RunActionAsync(Wire.Actions.AgentReply, new JsonObject { ["agentKey"] = "t:1", ["text"] = "yes" });
        var action = await transport.NextSentAsync();
        Assert.Equal("agent.reply", action.GetProperty("name").GetString());
        transport.Push(new { t = "result", id = action.GetProperty("id").GetString(), ok = false, error = new { code = "not_waiting", message = "no" } });
        var result = await pending;
        Assert.False(result.Ok);
        Assert.Equal("not_waiting", result.ErrorCode);
        await client.DisconnectAsync();
    }

    [Fact]
    public async Task Revoked_while_connected_disconnects_and_forgets()
    {
        var store = new MemoryPairingStore();
        var transport = new FakeTransport();
        var client = new TabBoardClient(() => transport, store, Me);
        var statuses = Channel.CreateUnbounded<ConnectionStatus>();
        client.StatusChanged += s => statuses.Writer.TryWrite(s);
        transport.Push(new { t = "challenge", v = 1, serverId = "srv", serverName = "DESK", nonce = "n" });
        transport.Push(new { t = "paired", deviceId = "dev-1", token = "tok", serverId = "srv" });
        transport.Push(new { t = "ready", deviceId = "dev-1", actionsAllowed = true });
        await client.ConnectAsync(new ServerEndpoint("h", 1), "111111");

        transport.Push(new { t = "error", code = "revoked", message = "removed" });
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        ConnectionStatus status;
        do status = await statuses.Reader.ReadAsync(cts.Token);
        while (status != ConnectionStatus.Disconnected);
        Assert.Null(await store.GetAsync("srv"));
        Assert.NotNull(client.LastError);
    }

    [Fact]
    public void Parses_discovery_beacons_and_ignores_noise()
    {
        var beacon = """{"svc":"tabboard","v":1,"serverId":"srv","name":"DESK","port":47821,"addresses":["192.168.1.5"]}"""u8.ToArray();
        var server = BeaconListener.Parse(beacon, "192.168.1.5", DateTimeOffset.UnixEpoch);
        Assert.Equal(new[] { "srv", "DESK", "192.168.1.5" }, new[] { server!.ServerId, server.Name, server.Host });
        Assert.Equal(47821, server.Port);
        Assert.Null(BeaconListener.Parse("""{"svc":"other"}"""u8.ToArray(), "x", DateTimeOffset.UnixEpoch));
        Assert.Null(BeaconListener.Parse("not json"u8.ToArray(), "x", DateTimeOffset.UnixEpoch));
    }
}
