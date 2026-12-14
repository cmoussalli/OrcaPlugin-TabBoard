using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;
using TabBoard.Core.Protocol;
using TabBoard.Core.Transport;

namespace TabBoard.Core.Client;

public enum ConnectionStatus
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting,
}

/// <summary>Why a connection attempt stopped. <see cref="Code"/> is the plugin's error code, or a
/// local one: needs_pairing, unreachable, protocol.</summary>
public sealed class TabBoardException(string code, string message, string? serverId = null, string? serverName = null)
    : Exception(message)
{
    public string Code { get; } = code;
    public string? ServerId { get; } = serverId;
    public string? ServerName { get; } = serverName;
}

/// <summary>
/// One connection to a TabBoard plugin: authenticates (or pairs), keeps <see cref="State"/> current,
/// runs actions, and reconnects on its own after the link drops until <see cref="DisconnectAsync"/>.
/// </summary>
public sealed class TabBoardClient : IAsyncDisposable
{
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ActionTimeout = TimeSpan.FromSeconds(45);

    private readonly Func<ITransport> _transportFactory;
    private readonly IPairingStore _store;
    private readonly DeviceIdentity _identity;
    private readonly ConcurrentDictionary<string, TaskCompletionSource<ActionResult>> _pending = new();
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private ITransport? _transport;
    private CancellationTokenSource? _life;
    private PairingRecord? _pairing;
    private int _actionSeq;

    public TabBoardClient(Func<ITransport> transportFactory, IPairingStore store, DeviceIdentity identity)
    {
        _transportFactory = transportFactory;
        _store = store;
        _identity = identity;
    }

    public DashboardState State { get; } = new();
    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Disconnected;
    public bool ActionsAllowed { get; private set; }
    public PairingRecord? Pairing => _pairing;
    /// <summary>Why the link dropped, or why reconnecting failed; null while connected.</summary>
    public string? LastError { get; private set; }

    /// <summary>Raised from background threads.</summary>
    public event Action<ConnectionStatus>? StatusChanged;

    /// <summary>
    /// Connects and authenticates. With no pairing for this PC yet, pass the 6-digit code shown in
    /// Orca; without one, this throws <see cref="TabBoardException"/> with code <c>needs_pairing</c>.
    /// </summary>
    public async Task ConnectAsync(ServerEndpoint endpoint, string? pairingCode = null, CancellationToken cancellationToken = default)
    {
        await _connectLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await StopAsync().ConfigureAwait(false);
            SetStatus(ConnectionStatus.Connecting);
            var life = new CancellationTokenSource();
            try
            {
                var (transport, pairing) = await HandshakeAsync(endpoint, pairingCode, cancellationToken).ConfigureAwait(false);
                _transport = transport;
                _pairing = pairing;
                _life = life;
                LastError = null;
                SetStatus(ConnectionStatus.Connected);
                _ = RunAsync(transport, life.Token);
            }
            catch
            {
                life.Dispose();
                SetStatus(ConnectionStatus.Disconnected);
                throw;
            }
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async Task DisconnectAsync()
    {
        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAsync().ConfigureAwait(false);
            State.Clear();
            SetStatus(ConnectionStatus.Disconnected);
        }
        finally
        {
            _connectLock.Release();
        }
    }

    /// <summary>Runs an action on the PC. Never throws for a refusal: check <see cref="ActionResult.Ok"/>.</summary>
    public async Task<ActionResult> RunActionAsync(string name, JsonObject parameters, CancellationToken cancellationToken = default)
    {
        var transport = _transport;
        if (transport is null || Status != ConnectionStatus.Connected)
            return new ActionResult(false, null, "offline", "Not connected to the PC");
        var id = $"a{Interlocked.Increment(ref _actionSeq)}";
        var tcs = new TaskCompletionSource<ActionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await transport.SendAsync(Wire.Action(id, name, parameters), cancellationToken).ConfigureAwait(false);
            return await tcs.Task.WaitAsync(ActionTimeout, cancellationToken).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return new ActionResult(false, null, "timeout", "The PC did not answer in time");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ActionResult(false, null, "offline", ex.Message);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    /// <summary>Asks for a fresh snapshot, e.g. after the app comes back to the foreground.</summary>
    public async Task ResyncAsync()
    {
        if (_transport is { } transport && Status == ConnectionStatus.Connected)
        {
            try { await transport.SendAsync(Wire.Resync(), CancellationToken.None).ConfigureAwait(false); }
            catch { /* The receive loop notices a dead link and reconnects. */ }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _connectLock.Dispose();
    }

    // ---- Handshake -------------------------------------------------------------------------------

    private async Task<(ITransport, PairingRecord)> HandshakeAsync(ServerEndpoint endpoint, string? pairingCode, CancellationToken cancellationToken)
    {
        var transport = _transportFactory();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(HandshakeTimeout);
            var ct = timeout.Token;
            try
            {
                await transport.ConnectAsync(endpoint, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                throw new TabBoardException("unreachable", $"Could not reach {endpoint}: {ex.Message}");
            }

            var challenge = await ReceiveObjectAsync(transport, ct).ConfigureAwait(false);
            ThrowIfError(challenge);
            if (Str(challenge, "t") != "challenge") throw new TabBoardException("protocol", "The PC did not start the handshake");
            if (challenge.TryGetProperty("v", out var v) && v.GetInt32() != Wire.ProtocolVersion)
                throw new TabBoardException("unsupported_version", "The TabBoard plugin and app versions do not match; update both");
            var serverId = Str(challenge, "serverId") ?? throw new TabBoardException("protocol", "No server id");
            var serverName = Str(challenge, "serverName") ?? endpoint.Host;
            var nonce = Str(challenge, "nonce") ?? throw new TabBoardException("protocol", "No nonce");

            var existing = await _store.GetAsync(serverId).ConfigureAwait(false);
            PairingRecord record;
            if (!string.IsNullOrWhiteSpace(pairingCode))
            {
                await transport.SendAsync(Wire.Pair(_identity.DeviceId, _identity.DeviceName, pairingCode.Replace(" ", "")), ct).ConfigureAwait(false);
                var paired = await ReceiveObjectAsync(transport, ct).ConfigureAwait(false);
                ThrowIfError(paired, serverId, serverName);
                if (Str(paired, "t") != "paired") throw new TabBoardException("protocol", "Pairing was not confirmed");
                record = new PairingRecord
                {
                    ServerId = serverId,
                    ServerName = serverName,
                    Host = endpoint.Host,
                    Port = endpoint.Port,
                    Token = Str(paired, "token") ?? throw new TabBoardException("protocol", "No token"),
                };
            }
            else if (existing is not null)
            {
                await transport.SendAsync(Wire.Auth(_identity.DeviceId, existing.Token, nonce), ct).ConfigureAwait(false);
                record = existing with { ServerName = serverName, Host = endpoint.Host, Port = endpoint.Port };
            }
            else
            {
                throw new TabBoardException("needs_pairing", $"Pair this tablet with {serverName} first", serverId, serverName);
            }

            var ready = await ReceiveObjectAsync(transport, ct).ConfigureAwait(false);
            if (Str(ready, "t") == "error" && Str(ready, "code") is "auth_failed" or "revoked")
            {
                // The PC forgot this tablet: drop the stale pairing so the app asks for a code.
                await _store.RemoveAsync(serverId).ConfigureAwait(false);
            }
            ThrowIfError(ready, serverId, serverName);
            if (Str(ready, "t") != "ready") throw new TabBoardException("protocol", "Expected ready");
            ActionsAllowed = ready.TryGetProperty("actionsAllowed", out var allowed) && allowed.GetBoolean();

            record = record with { LastConnectedAt = DateTimeOffset.UtcNow };
            await _store.SaveAsync(record).ConfigureAwait(false);
            return (transport, record);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw new TabBoardException("unreachable", $"{endpoint} did not answer in time");
        }
        catch
        {
            await transport.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<JsonElement> ReceiveObjectAsync(ITransport transport, CancellationToken ct)
    {
        var text = await transport.ReceiveAsync(ct).ConfigureAwait(false)
            ?? throw new TabBoardException("unreachable", "The PC closed the connection");
        using var doc = JsonDocument.Parse(text);
        return doc.RootElement.Clone();
    }

    private static void ThrowIfError(JsonElement message, string? serverId = null, string? serverName = null)
    {
        if (Str(message, "t") == "error")
            throw new TabBoardException(Str(message, "code") ?? "error", Str(message, "message") ?? "Refused", serverId, serverName);
    }

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    // ---- Running ---------------------------------------------------------------------------------

    private async Task RunAsync(ITransport transport, CancellationToken life)
    {
        while (!life.IsCancellationRequested)
        {
            var reason = await ReceiveLoopAsync(transport, life).ConfigureAwait(false);
            await transport.DisposeAsync().ConfigureAwait(false);
            FailPending();
            if (life.IsCancellationRequested) return;
            if (reason is "revoked" or "auth_failed")
            {
                LastError = "This tablet was removed in Orca; pair it again";
                if (_pairing is { } p) await _store.RemoveAsync(p.ServerId).ConfigureAwait(false);
                _transport = null;
                SetStatus(ConnectionStatus.Disconnected);
                return;
            }
            LastError = reason ?? "Connection lost";
            var next = await ReconnectAsync(life).ConfigureAwait(false);
            if (next is null) return;
            transport = next;
        }
    }

    /// <summary>Reads until the link ends; answers why (a plugin error code), or null.</summary>
    private async Task<string?> ReceiveLoopAsync(ITransport transport, CancellationToken life)
    {
        try
        {
            while (!life.IsCancellationRequested)
            {
                var text = await transport.ReceiveAsync(life).ConfigureAwait(false);
                if (text is null) return null;
                var code = Dispatch(text);
                if (code is not null) return code;
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            return ex.Message;
        }
        return null;
    }

    /// <summary>Applies one server message; answers an error code that ends the connection.</summary>
    internal string? Dispatch(string text)
    {
        using var doc = JsonDocument.Parse(text);
        var m = doc.RootElement;
        switch (Str(m, "t"))
        {
            case "snapshot":
                State.ApplySnapshot(m.GetProperty("rev").GetInt64(), m.GetProperty("sections"));
                break;
            case "section":
                State.ApplySection(Str(m, "name") ?? "", m.GetProperty("rev").GetInt64(), m.GetProperty("data"));
                break;
            case "activity":
                var item = m.GetProperty("item").Deserialize<ActivityItem>(Wire.Json);
                if (item is not null) State.AddActivity(item);
                break;
            case "result":
                var id = Str(m, "id");
                if (id is not null && _pending.TryRemove(id, out var tcs))
                {
                    var ok = m.TryGetProperty("ok", out var okEl) && okEl.GetBoolean();
                    JsonElement? data = m.TryGetProperty("data", out var d) ? d.Clone() : null;
                    string? code = null, message = null;
                    if (m.TryGetProperty("error", out var err))
                    {
                        code = Str(err, "code");
                        message = Str(err, "message");
                    }
                    tcs.TrySetResult(new ActionResult(ok, data, code, message));
                }
                break;
            case "ready":
                ActionsAllowed = m.TryGetProperty("actionsAllowed", out var allowed) && allowed.GetBoolean();
                break;
            case "error":
                var errorCode = Str(m, "code");
                if (errorCode is "revoked" or "auth_failed") return errorCode;
                break;
        }
        return null;
    }

    private async Task<ITransport?> ReconnectAsync(CancellationToken life)
    {
        SetStatus(ConnectionStatus.Reconnecting);
        var delay = TimeSpan.FromSeconds(1);
        while (!life.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(delay, life).ConfigureAwait(false);
                var pairing = _pairing ?? throw new InvalidOperationException("No pairing");
                var (transport, record) = await HandshakeAsync(new ServerEndpoint(pairing.Host, pairing.Port, pairing.ServerId, pairing.ServerName), null, life).ConfigureAwait(false);
                _transport = transport;
                _pairing = record;
                LastError = null;
                SetStatus(ConnectionStatus.Connected);
                return transport;
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (TabBoardException ex) when (ex.Code is "auth_failed" or "revoked" or "needs_pairing")
            {
                LastError = "This tablet was removed in Orca; pair it again";
                _transport = null;
                SetStatus(ConnectionStatus.Disconnected);
                return null;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                SetStatus(ConnectionStatus.Reconnecting);
                delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
            }
        }
        return null;
    }

    /// <summary>The PC moved to another address (seen in a discovery beacon): use it next time.</summary>
    public void UpdateAddress(string host, int port)
    {
        if (_pairing is { } p && (p.Host != host || p.Port != port))
        {
            _pairing = p with { Host = host, Port = port };
        }
    }

    private async Task StopAsync()
    {
        var life = _life;
        _life = null;
        if (life is not null)
        {
            await life.CancelAsync().ConfigureAwait(false);
            life.Dispose();
        }
        if (_transport is { } transport)
        {
            _transport = null;
            await transport.DisposeAsync().ConfigureAwait(false);
        }
        FailPending();
    }

    private void FailPending()
    {
        foreach (var (id, tcs) in _pending)
        {
            if (_pending.TryRemove(id, out _)) tcs.TrySetResult(new ActionResult(false, null, "offline", "Connection lost"));
        }
    }

    private void SetStatus(ConnectionStatus status)
    {
        if (Status == status && status != ConnectionStatus.Reconnecting) return;
        Status = status;
        StatusChanged?.Invoke(status);
    }
}
