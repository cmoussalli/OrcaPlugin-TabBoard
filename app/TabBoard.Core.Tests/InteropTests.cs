using System.Text.Json.Nodes;
using TabBoard.Core.Client;
using TabBoard.Core.Protocol;
using TabBoard.Core.Transport;

namespace TabBoard.Core.Tests;

/// <summary>
/// Talks to a real TabBoard server over a real WebSocket. Runs only when TABBOARD_INTEROP is set to
/// host:port:code, e.g. against the demo server:
///   node plugin/tools/dev-server.ts --port 47899 --code 424242 --no-discovery
///   set TABBOARD_INTEROP=127.0.0.1:47899:424242 &amp;&amp; dotnet test
/// </summary>
public class InteropTests
{
    private static (string Host, int Port, string Code)? Target()
    {
        var value = Environment.GetEnvironmentVariable("TABBOARD_INTEROP");
        if (string.IsNullOrWhiteSpace(value)) return null;
        var parts = value.Split(':');
        return (parts[0], int.Parse(parts[1]), parts[2]);
    }

    [Fact]
    public async Task Pairs_streams_acts_and_reconnects_against_a_real_server()
    {
        if (Target() is not { } target) return; // Not configured: nothing to talk to.
        var store = new MemoryPairingStore();
        var me = new DeviceIdentity("interop-" + Guid.NewGuid().ToString("N")[..8], "Interop test");
        var endpoint = new ServerEndpoint(target.Host, target.Port);

        await using (var client = new TabBoardClient(() => new WebSocketTransport(), store, me))
        {
            await client.ConnectAsync(endpoint, target.Code);
            Assert.Equal(ConnectionStatus.Connected, client.Status);

            // Polling starts on connect: agents and workspaces arrive within a few seconds.
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while ((client.State.Agents.Count == 0 || client.State.Workspaces.Count == 0) && DateTime.UtcNow < deadline)
                await Task.Delay(200);
            Assert.NotEmpty(client.State.Agents);
            Assert.NotEmpty(client.State.Workspaces);
            Assert.NotNull(client.State.Server);

            var terminalAgent = client.State.Agents.First(a => a.TerminalId is not null);
            var read = await client.RunActionAsync(Wire.Actions.TerminalRead, new JsonObject { ["terminalId"] = terminalAgent.TerminalId, ["maxLines"] = 10 });
            Assert.True(read.Ok, read.ErrorMessage);
            Assert.True(read.Data?.GetProperty("lines").GetArrayLength() > 0);

            var bogus = await client.RunActionAsync(Wire.Actions.AgentReply, new JsonObject { ["agentKey"] = "t:nope", ["text"] = "hi" });
            Assert.False(bogus.Ok);
            Assert.Equal("not_found", bogus.ErrorCode);
        }

        // Second session: the stored token, no code.
        await using var again = new TabBoardClient(() => new WebSocketTransport(), store, me);
        await again.ConnectAsync(endpoint);
        Assert.Equal(ConnectionStatus.Connected, again.Status);
    }
}
