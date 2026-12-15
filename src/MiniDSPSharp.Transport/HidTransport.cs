// Adapted from minidsp-rs minidsp/src/transport/hid (Apache-2.0).
using System.Diagnostics;
using HidSharp;
using MiniDSPSharp.Protocol;

namespace MiniDSPSharp.Transport;

public interface IDeviceTransport : IPacketTransport, IDisposable;

public static class UsbDiscovery
{
    public static bool IsCandidate(int vendor, int product) =>
        vendor == 0x2752 || (vendor == 0x04D8 && product == 0x003F);

    public static IEnumerable<Func<IDeviceTransport>> Scan()
    {
        foreach (var device in DeviceList.Local.GetHidDevices())
        {
            if (!IsCandidate(device.VendorID, device.ProductID)) continue;
            yield return () =>
            {
                // HidSharp includes the report ID in both lengths, even for unnumbered reports.
                if (device.GetMaxInputReportLength() != 65 || device.GetMaxOutputReportLength() != 65)
                    throw new InvalidDataException("Incompatible HID interface.");
                return new HidTransport(device.Open());
            };
        }
    }
}

public sealed class HidTransport(Stream stream) : IDeviceTransport
{
    private readonly SemaphoreSlim gate = new(1);
    private const int TimeoutMs = 900;

    public async ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
    {
        if (packet.Length > 64) throw new ArgumentOutOfRangeException(nameof(packet));
        var request = Packet.Unframe(packet.Span, true).ToArray();
        if (request.Length == 0) throw new InvalidDataException("Missing command.");

        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // HidSharp's synchronous reads honour ReadTimeout. Keep them off the UI thread.
            return await Task.Run(() => Exchange(packet, request, token), token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private ReadOnlyMemory<byte> Exchange(ReadOnlyMemory<byte> packet, byte[] request, CancellationToken token)
    {
        var output = new byte[65];
        output.AsSpan(1).Fill(0xFF);
        packet.Span.CopyTo(output.AsSpan(1));
        stream.WriteTimeout = TimeoutMs;
        stream.Write(output, 0, output.Length);

        var input = new byte[65];
        // Loading a preset can take several seconds before the 0xAB notification.
        int deadline = request[0] == 0x25 ? 5000 : TimeoutMs;
        var timer = Stopwatch.StartNew();
        while (timer.ElapsedMilliseconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            stream.ReadTimeout = Math.Max(1, deadline - (int)timer.ElapsedMilliseconds);
            int count = stream.Read(input, 0, input.Length);
            if (count == 0) throw new EndOfStreamException("USB disconnected.");
            if (input[0] != 0) continue;
            var frame = input.AsMemory(1, count - 1);
            var response = Response.Decode(Packet.Unframe(frame.Span));
            // Ignore unsolicited EEPROM changes, including partial master status reports.
            bool matches = request[0] switch
            {
                0x31 => response is Response.HardwareId,
                0x05 or 0x14 when request.Length == 4 =>
                    ReadCommand(request).Matches(response),
                0x25 => response is Response.ConfigChanged,
                0x39 => response is Response.FirLoadSize,
                _ => response is Response.Ack
            };
            if (matches) return frame;
        }
        throw new TimeoutException("Timed out waiting for a matching miniDSP reply.");
    }

    private static Command ReadCommand(byte[] bytes)
    {
        ushort address = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(1));
        return bytes[0] == 5 ? new Command.ReadMemory(address, bytes[3]) : new Command.ReadFloats(address, bytes[3]);
    }

    public void Dispose()
    {
        stream.Dispose();
        gate.Dispose();
    }
}
