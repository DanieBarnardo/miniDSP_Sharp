using System.Text;
using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class DownloadTests
{
    [Fact]
    public async Task DemoReadsTheBankInsteadOfRememberedEdits()
    {
        await using var monitor = new DeviceMonitor(demoOnly: true).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        Assert.Equal(104, controls.Configuration!.Count);
        DspSetting[] changes =
        [
            new Gain(4, -7), new Mute(0, true), new Route(1, 2, -4, true), new Delay(2, 1.25),
            new Polarity(1, true), new Peq(5, 9, EqShape.LowShelf, 35, -3, 0.85f, true),
            new Crossover(1, false, 100, Slope.Butterworth24, true),
            new Crossover(1, true, 20, Slope.LinkwitzRiley48, true),
            new Compressor(1, -26, 5, 20, 250, true), new Fir(2, [1,0,0.5f,0,0,0,0], true)
        ];
        foreach (var setting in changes)
        {
            Assert.True(controls.SubmitDsp(0, setting));
            Assert.True(await monitor.MoveNextAsync());
        }
        Assert.True(controls.SubmitDsp(0, new Fir(2, [1,0,0,0,0,0], false)));
        Assert.True(await monitor.MoveNextAsync());
        Assert.True(controls.Download(0));
        Assert.False(controls.SetMute(false));
        Assert.True(await monitor.MoveNextAsync());
        var config = controls.Configuration!;
        Assert.Equal(104, config.Count);
        foreach (var setting in changes[..^1])
            Assert.Equal(setting, config.Find(setting.GetType(), setting.Index, setting.Slot));
        var fir = Assert.IsType<Fir>(config.Find(typeof(Fir), 2));
        Assert.False(fir.Enabled);
        Assert.Equal(new float[] { 1,0,0.5f,0,0,0,0 }, fir.Taps);
        Assert.True(controls.SelectPreset(1));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Equal(new Gain(4, 0), controls.Configuration!.Find(typeof(Gain), 4));
        Assert.True(controls.SelectPreset(0));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Equal(changes[0], controls.Configuration!.Find(typeof(Gain), 4));
    }

    [Theory]
    [InlineData("ok")]
    [InlineData("zero")]
    [InlineData("changed")]
    [InlineData("timeout")]
    public async Task RegisterProbeIsReadOnlyAndChecksPreset(string mode)
    {
        using var usb = new UsbReplies(mode);
        var client = new MiniDspClient(usb);
        await client.SendAsync(DspCommand.Float(26, -8));
        usb.Recording = true;
        await using var monitor = new DeviceMonitor(() => [() => usb]).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        Assert.True(controls.Download(0));
        Assert.True(await monitor.MoveNextAsync());
        Assert.False(monitor.Current.IsDemo);
        Assert.False(controls.IsBusy);
        Assert.All(usb.Opcodes, opcode => Assert.True(opcode is 0x31 or 5 or 0x14));
        if (mode == "ok")
        {
            Assert.Equal(new Gain(0, -8), controls.Configuration!.Find(typeof(Gain), 0));
            Assert.Equal(68, controls.Configuration.RawCount);
            Assert.Null(controls.Configuration.Find(typeof(Peq), 0));
        }
        else
        {
            Assert.NotNull(controls.Error);
            Assert.Null(controls.Configuration);
        }
    }

    private sealed class UsbReplies(string mode) : IDeviceTransport
    {
        private readonly DemoTransport bank = new();
        public bool Recording { get; set; }
        public List<byte> Opcodes { get; } = [];
        private bool started;

        public ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            var data = Packet.Unframe(packet.Span, true);
            if (Recording) Opcodes.Add(data[0]);
            if (data is [0x14, 0, 0, 14])
            {
                started = true;
                if (mode == "timeout") throw new TimeoutException();
                if (mode == "zero")
                {
                    var reply = new byte[59];
                    reply[0] = 0x14;
                    return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame(reply));
                }
            }
            if (started && mode == "changed" && data is [5, 255, 216, 9])
                return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame([5,255,216,1,1,79,0,0,0,0,0,0]));
            return bank.ExchangeAsync(packet, token);
        }
        public void Dispose() => bank.Dispose();
    }

    [Fact]
    public void XmlDecodesLegacyLayoutAndFirBits()
    {
        const string xml = """
            <setting><dspversion>100</dspversion>
              <item addr="26"><dec>-4.5</dec></item>
              <item addr="14"><dec>2</dec></item><item addr="84"><dec>6</dec></item>
              <fir addr="85"><para><subpara row="1">0,0,0</subpara><subpara row="0">3f800000,0,0,</subpara></para></fir>
              <filter name="PEQ_1_10" addr="8325"><freq>35</freq><q>1.1</q><boost>3</boost><type>SL</type><bypass>0</bypass></filter>
              <filter addr="8580"><freq>80</freq><type>LRLPF_4</type><bypass>1</bypass></filter>
            </setting>
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var config = DspConfiguration.FromXml(stream);
        Assert.Equal(new Gain(0, -4.5f), config.Find(typeof(Gain), 0));
        Assert.Equal(new Peq(0, 0, EqShape.LowShelf, 35, 3, 1.1f, true), config.Find(typeof(Peq), 0));
        Assert.Equal(new Crossover(0, false, 80, Slope.LinkwitzRiley24, false), config.Find(typeof(Crossover), 0, 1));
        Assert.Equal(1, Assert.IsType<Fir>(config.Find(typeof(Fir), 0)).Taps[0]);
    }
}
