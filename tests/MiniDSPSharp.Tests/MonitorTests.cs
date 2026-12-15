using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;

namespace MiniDSPSharp.Tests;

public class MonitorTests
{
    [Theory]
    [InlineData(0x2752, 0x0011, true)]
    [InlineData(0x2752, 0x1234, true)]
    [InlineData(0x04D8, 0x003F, true)]
    [InlineData(0x04D8, 0x0001, false)]
    [InlineData(0x1234, 0x003F, false)]
    public void FilterUsbIds(int vid, int pid, bool match) =>
        Assert.Equal(match, UsbDiscovery.IsCandidate(vid, pid));

    [Fact]
    public async Task HidPadsOutputAndSkipsNotifications()
    {
        using var stream = new Reports([5, 0xFF, 0xDA, 77], [0x31, 1, 10, 10]);
        using var hid = new HidTransport(stream);
        var id = await new MiniDspClient(hid).SendAsync(new Command.ReadHardwareId());
        Assert.Equal(new Response.HardwareId(1, 10, 10), id);
        var output = Assert.Single(stream.Writes);
        Assert.Equal(65, output.Length);
        Assert.Equal("00023133", Convert.ToHexString(output[..4]));
        Assert.All(output[4..], value => Assert.Equal(255, value));
    }

    [Fact]
    public async Task HidRejectsOversizedFramesAndHonoursCancellation()
    {
        using var stream = new Reports();
        using var hid = new HidTransport(stream);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            hid.ExchangeAsync(new byte[65], default).AsTask());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            hid.ExchangeAsync(Packet.Frame([0x31]), new CancellationToken(true)).AsTask());
        Assert.Empty(stream.Writes);
    }

    [Fact]
    public async Task NoDeviceSimulatesTwoInputsAndFourOutputs()
    {
        await using var samples = new DeviceMonitor(() => []).WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        var first = samples.Current;
        Assert.True(first.IsDemo);
        Assert.True(first.Device.Is2x4Hd);
        Assert.Equal(new MasterStatus(0, 1, -39.5f, false, null), first.Status);
        Assert.Equal(6, first.Levels.Length);
        Assert.True(await samples.MoveNextAsync());
        Assert.NotEqual(first.Levels, samples.Current.Levels);
    }

    [Fact]
    public async Task FailedOpenFallsThroughToNextDeviceThenDisconnectReturnsToDemo()
    {
        var meters = new byte[43];
        meters[0] = 0x14;
        meters[2] = 68;
        for (int i = 0; i < 10; i++)
            System.Buffers.Binary.BinaryPrimitives.WriteSingleLittleEndian(meters.AsSpan(3 + 4 * i), -i);
        using var stream = new Reports([0x31, 2, 4, 10], [5, 255, 161, 100],
            [5, 255, 216, 2, 0, 40, 1, 0, 0, 0, 0, 0], meters);
        var monitor = new DeviceMonitor(() => [() => throw new UnauthorizedAccessException(),
            () => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.False(samples.Current.IsDemo);
        Assert.Equal(new MasterStatus(2, 0, -20, true, null), samples.Current.Status);
        Assert.Equal(new float[] { 0, -1, -6, -7, -8, -9 }, samples.Current.Levels);
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.IsDemo);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task RescanConnectsAndUpdatesMasterWithoutReadingUnknownMeters()
    {
        var scans = 0;
        using var stream = new Reports([0x31, 2, 4, 10], [5, 255, 161, 101],
            [5, 255, 216, 2, 0, 40, 1, 0, 0, 0, 0, 0],
            [5, 255, 216, 1, 2, 80, 0, 0, 0, 0, 0, 1]);
        var monitor = new DeviceMonitor(() => ++scans == 1 ? [] : [() => new HidTransport(stream)]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var samples = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.IsDemo);
        var demoControls = samples.Current.Controls;
        while (samples.Current.IsDemo) Assert.True(await samples.MoveNextAsync());
        Assert.False(demoControls.SetVolume(-20));
        Assert.Equal("DDRC-24", samples.Current.Device.Model);
        Assert.Empty(samples.Current.Levels);
        Assert.True(samples.Current.Status.DiracEnabled);
        while (samples.Current.Status.Muted) Assert.True(await samples.MoveNextAsync());
        Assert.Equal(new MasterStatus(1, 2, -40, false, false), samples.Current.Status);
        Assert.Equal(4, stream.Writes.Count);
    }

    [Fact]
    public async Task DiscoveryErrorFallsBackAndMonitorCancels()
    {
        using var stop = new CancellationTokenSource();
        var monitor = new DeviceMonitor(() => throw new IOException("USB unavailable"));
        await using var samples = monitor.WatchAsync(stop.Token).GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.IsDemo);
        Assert.Contains("discovery unavailable", samples.Current.Message);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => samples.MoveNextAsync().AsTask());
    }

    [Fact]
    public async Task UsbWritesWaitForConfirmedStatusAndNeverRepeatPreset()
    {
        byte[] initial = [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0];
        byte[] source = [5, 255, 216, 0, 2, 80, 1, 0, 0, 0, 0, 0];
        using var stream = new Reports([0x31, 1, 1, 10], [5, 255, 161, 101], initial,
            [], [5, 255, 216, 0, 0, 80, 0, 0, 0, 0, 0, 0],
            [], [5, 255, 216, 0, 0, 80, 1, 0, 0, 0, 0, 0],
            [], source, [0xAB], source, [5, 255, 216, 3, 2, 80, 1, 0, 0, 0, 0, 0]);
        var monitor = new DeviceMonitor(() => [() => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        var controls = samples.Current.Controls;
        Assert.True(controls.SetVolume(-40));
        Assert.False(controls.SetMute(true));
        Assert.True(await samples.MoveNextAsync());
        Assert.Equal(-40, samples.Current.Status.VolumeDb);
        Assert.True(controls.SetMute(true));
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.Status.Muted);
        Assert.True(controls.SelectSource(2));
        Assert.True(await samples.MoveNextAsync());
        Assert.Equal(2, samples.Current.Status.SourceId);
        Assert.True(controls.SelectPreset(3));
        Assert.True(await samples.MoveNextAsync());
        Assert.Equal(new MasterStatus(3, 2, -40, true, true), samples.Current.Status);
        string[] commands = stream.Writes.Skip(3)
            .Select(w => Convert.ToHexString(Packet.Unframe(w.AsSpan(1), true))).ToArray();
        Assert.Equal(new[] { "4250", "05FFD809", "1701", "05FFD809", "3402", "05FFD809",
            "250301", "05FFD809", "05FFD809" }, commands);
    }

    [Fact]
    public async Task FailedWriteDoesNotTransferToDemo()
    {
        using var stream = new Reports([0x31, 1, 1, 10], [5, 255, 161, 101],
            [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0]);
        var monitor = new DeviceMonitor(() => [() => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        var usb = samples.Current.Controls;
        Assert.True(usb.SetMute(true));
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.IsDemo);
        Assert.False(samples.Current.Status.Muted);
        Assert.False(usb.SelectPreset(1));
        Assert.NotSame(usb, samples.Current.Controls);
    }

    [Fact]
    public async Task RejectedChangeKeepsReportedValue()
    {
        byte[] unchanged = [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0];
        using var stream = new Reports([0x31, 1, 1, 10], [5, 255, 161, 101], unchanged,
            [], unchanged, unchanged, unchanged, unchanged, unchanged);
        var monitor = new DeviceMonitor(() => [() => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.Controls.SetMute(true));
        Assert.True(await samples.MoveNextAsync());
        Assert.False(samples.Current.Status.Muted);
        Assert.False(samples.Current.Controls.IsBusy);
        Assert.Contains("not confirmed", samples.Current.Message);
    }

    [Fact]
    public async Task RejectInvalidControlsBeforeSending()
    {
        await using var samples = new DeviceMonitor(() => []).WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        var controls = samples.Current.Controls;
        Assert.Throws<ArgumentOutOfRangeException>(() => controls.SetVolume(-20.25f));
        Assert.Throws<ArgumentOutOfRangeException>(() => controls.SelectPreset(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => controls.SelectSource(3));
        Assert.False(controls.IsBusy);
    }

    [Fact]
    public async Task DemoOnlyNeverScansUsb()
    {
        var monitor = new DeviceMonitor(() => throw new Exception("Unexpected USB access"), demoOnly: true);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.True(samples.Current.IsDemo);
        Assert.True(samples.Current.Controls.SelectSource(0));
        Assert.True(await samples.MoveNextAsync());
        Assert.Equal(0, samples.Current.Status.SourceId);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UsbFirCapacityAndMuteHandling(bool enoughSpace)
    {
        byte[] normal = [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0];
        byte[] muted = [5, 255, 216, 0, 0, 60, 1, 0, 0, 0, 0, 0];
        var meters = new byte[43];
        meters[0] = 0x14;
        meters[2] = 68;
        List<byte[]> replies = [[0x31, 1, 1, 10], [5, 255, 161, 100], normal, meters, normal,
            [], [0x39, 0, (byte)(enoughSpace ? 16 : 6)]];
        if (enoughSpace) replies.AddRange([[], [], [], [], muted, [], normal]);
        else replies.AddRange([[], [], muted]);
        replies.Add(meters);
        using var stream = new Reports(replies.ToArray());
        var monitor = new DeviceMonitor(() => [() => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        var controls = samples.Current.Controls;
        Assert.True(controls.SubmitDsp(0, new DspSetting.Fir(0, [1,0,0,0,0,0,0,0,0,0,0,0,0,0,0,0], true)));
        Assert.True(await samples.MoveNextAsync());
        Assert.False(samples.Current.IsDemo);
        Assert.Equal(!enoughSpace, samples.Current.Status.Muted);
        Assert.Equal(enoughSpace, controls.Error == null);
        Assert.Equal(enoughSpace ? 2 : 0, stream.Writes.Count(w => w[2] == 0x3A));
        Assert.Single(stream.Writes, w => w[2] == 0x3B);
        Assert.Equal(enoughSpace ? 1 : 0, stream.Writes.Count(w => w[2] == 0x17));
        Assert.Equal(enoughSpace ? 2 : 3, stream.Writes.Single(w => w[2] == 0x13 && w[5] == 14)[6]);
    }

    [Fact]
    public async Task UsbDspWritesRequireMatchingProfile()
    {
        using var stream = new Reports([0x31, 1, 1, 10], [5, 255, 161, 101],
            [5, 255, 216, 0, 0, 60, 0, 0, 0, 0, 0, 0]);
        var monitor = new DeviceMonitor(() => [() => new HidTransport(stream)]);
        await using var samples = monitor.WatchAsync().GetAsyncEnumerator();
        Assert.True(await samples.MoveNextAsync());
        Assert.False(samples.Current.Controls.SubmitDsp(0, new DspSetting.Gain(0, 0)));
        Assert.Equal(3, stream.Writes.Count);
    }

    private sealed class Reports(params byte[][] replies) : MemoryStream
    {
        private int index;
        public List<byte[]> Writes { get; } = [];
        public override int ReadTimeout { get; set; }
        public override int WriteTimeout { get; set; }
        public override void Write(byte[] buffer, int offset, int count) =>
            Writes.Add(buffer.AsSpan(offset, count).ToArray());

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (index == replies.Length) return 0;
            buffer.AsSpan(offset, count).Fill(255);
            buffer[offset] = 0;
            Packet.Frame(replies[index++]).CopyTo(buffer, offset + 1);
            return count;
        }
    }
}
