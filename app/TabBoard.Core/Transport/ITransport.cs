namespace TabBoard.Core.Transport;

/// <summary>Where a TabBoard plugin listens. Wi-Fi uses host and port; a Bluetooth transport
/// (phase 2) will put the device address in <see cref="Host"/> and ignore <see cref="Port"/>.</summary>
public sealed record ServerEndpoint(string Host, int Port, string? ServerId = null, string? Name = null)
{
    public override string ToString() => $"{Host}:{Port}";
}

/// <summary>
/// A message pipe to the plugin: whole JSON text messages in both directions. The protocol on top
/// is the same for every transport, so Bluetooth only needs another implementation of this.
/// </summary>
public interface ITransport : IAsyncDisposable
{
    Task ConnectAsync(ServerEndpoint endpoint, CancellationToken cancellationToken);

    Task SendAsync(string message, CancellationToken cancellationToken);

    /// <summary>The next whole message, or null once the other side closed the connection.</summary>
    Task<string?> ReceiveAsync(CancellationToken cancellationToken);
}
