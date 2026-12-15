namespace MiniDSPSharp.Transport;

/// <summary>
/// Exchanges one framed command for its framed reply, excluding transport-specific
/// headers. Implementations must route unsolicited notifications separately.
/// </summary>
public interface IPacketTransport
{
    ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(
        ReadOnlyMemory<byte> packet, CancellationToken cancellationToken);
}
