using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.VisualTree;
using MiniDSPSharp.Desktop;
using System.Text;
using MiniDSPSharp.Core;
using MiniDSPSharp.Protocol;
using MiniDSPSharp.Transport;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

[Collection("Avalonia UI")]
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

    [Theory]
    [InlineData("zero")]
    [InlineData("ok")]
    public async Task LiveMixerReadsOnceAndSeparatesUsbFromSavedSettings(string mode)
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(DashboardTests));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await session.Dispatch(async () =>
        {
            using var usb = new UsbReplies(mode) { Recording = true };
            await using var monitor = new DeviceMonitor(() => [() => usb]).WatchAsync(timeout.Token).GetAsyncEnumerator();
            var model = new StatusViewModel();
            var window = new Window { Content = new StatusView(), DataContext = model, Width = 1062, Height = 590 };
            window.Show();
            async Task Sample()
            {
                Assert.True(await monitor.MoveNextAsync());
                model.Update(monitor.Current);
                window.UpdateLayout();
            }
            var path = Path.Combine(AppContext.BaseDirectory, "Previews", "2x4HD-1234-Config1.txt");
            var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xml");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(file, """
                <setting><dspversion>100</dspversion>
                  <item addr="26"><dec>-2</dec></item>
                  <filter name="PEQ_1_10" addr="8325"><freq>40</freq><q>1</q><boost>3</boost><type>PK</type><bypass>0</bypass></filter>
                </setting>
                """);
            using (var writer = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write))) writer.Write(file);
            try
            {
                await Sample();
                Assert.False(monitor.Current.IsDemo);
                Assert.True(monitor.Current.Controls.Reading);
                await Sample();
                await Sample();
                Assert.Equal(1, usb.Probes);
                Assert.Equal(6, monitor.Current.Levels.Length);
                var elements = window.GetVisualDescendants().ToArray();
                var source = elements.OfType<TextBlock>().Single(b => b.Name == "SettingsSource");
                var status = elements.OfType<TextBlock>().Single(b => b.Text == "USB live");
                Assert.InRange(status.TranslatePoint(default, window)!.Value.Y, 0, 100);
                Assert.InRange(source.TranslatePoint(default, window)!.Value.Y, 0, 255);
                var preview = elements.OfType<Button>().Single(b => b.Name == "SavedPreview");
                Assert.Equal(mode == "zero", preview.IsEffectivelyVisible);
                if (mode == "zero")
                {
                    Assert.Null(monitor.Current.Controls.Configuration);
                    Assert.Contains("unavailable", source.Text);
                    preview.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    for (int i = 0; i < 100 && !source.Text!.StartsWith("XML preview only"); i++) await Task.Delay(10);
                    Assert.StartsWith("XML preview only", source.Text);
                    Assert.Contains(Path.GetFileName(file), source.Text);
                    Assert.Null(monitor.Current.Controls.Configuration);
                    Assert.False(monitor.Current.Controls.IsBusy);
                    var close = elements.OfType<Button>().Single(b => b.Content?.ToString() == "Close XML preview");
                    close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains("unavailable", source.Text);
                    Assert.True(preview.IsVisible);
                }
                else
                {
                    Assert.NotNull(monitor.Current.Controls.Configuration);
                    Assert.Contains("USB", source.Text);
                }
                Assert.All(usb.Opcodes, op => Assert.True(op is 0x31 or 5 or 0x14));
                return true;
            }
            finally
            {
                window.Close();
                File.Delete(path);
                File.Delete(file);
            }
        }, timeout.Token);
    }
    [Theory]
    [InlineData("matched", true)]
    [InlineData("wrong-device", false)]
    [InlineData("stale", false)]
    [InlineData("zero-stamp", false)]
    [InlineData("changed-stamp", false)]
    [InlineData("different-slot", false)]
    [InlineData("bad-xml", false)]
    [InlineData("unsupported", false)]
    [InlineData("changed", false)]
    public async Task PluginFallbackRequiresSerialSlotAndStableTimestamp(string mode, bool expectMatch)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new PluginPresetStore([root]);
            var settings = Path.Combine(root, "miniDSP", "MiniDSP-2x4-HD", "setting");
            var serialDir = Directory.CreateDirectory(Path.Combine(settings, mode == "wrong-device" ? "9999" : "4660"));
            File.WriteAllText(Path.Combine(settings, "setting1.xml"), PluginXml(123456, 6));
            File.WriteAllText(Path.Combine(serialDir.FullName, mode == "different-slot" ? "setting2.xml" : "setting1.xml"),
                mode == "bad-xml" ? "<setting>" : PluginXml(mode == "stale" ? 9 : mode == "zero-stamp" ? 0 : 123456, -3));
            using var usb = new UsbReplies(mode) { Recording = true };
            await using var monitor = new DeviceMonitor(() => [() => usb]).WatchAsync().GetAsyncEnumerator();
            Assert.True(await monitor.MoveNextAsync());
            var controls = monitor.Current.Controls;
            Assert.True(controls.Download(0, store));
            Assert.True(await monitor.MoveNextAsync());
            Assert.False(monitor.Current.IsDemo);
            Assert.Null(controls.Configuration);
            Assert.Equal(expectMatch, controls.PluginConfiguration != null);
            if (expectMatch)
            {
                Assert.Null(controls.Error);
                Assert.Equal(new Gain(0, -3), controls.PluginConfiguration!.Find(typeof(Gain), 0));
                File.WriteAllText(Path.Combine(serialDir.FullName, "setting1.xml"), PluginXml(42, 1));
                Assert.True(controls.Download(0, store));
                Assert.True(await monitor.MoveNextAsync());
                Assert.Null(controls.PluginConfiguration);
            }
            Assert.All(usb.Opcodes, op => Assert.True(op is 0x31 or 5 or 0x14));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task PluginFilesFollowTheActiveSlotAcrossAllFourConfigs()
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var store = new PluginPresetStore([root]);
            var folder = Directory.CreateDirectory(Path.Combine(root, "miniDSP", "MiniDSP-2x4-HD", "setting", "4660"));
            for (byte i = 1; i <= 4; i++)
                File.WriteAllText(Path.Combine(folder.FullName, $"setting{i}.xml"), PluginXml(123456, -i));
            using var usb = new UsbReplies("matched");
            await using var monitor = new DeviceMonitor(() => [() => usb]).WatchAsync().GetAsyncEnumerator();
            Assert.True(await monitor.MoveNextAsync());
            var controls = monitor.Current.Controls;
            for (byte i = 0; i < 4; i++)
            {
                if (i > 0)
                {
                    Assert.True(controls.SelectPreset(i));
                    Assert.True(await monitor.MoveNextAsync());
                    Assert.Null(controls.PluginConfiguration);
                }
                Assert.True(controls.Download(i, store));
                Assert.True(await monitor.MoveNextAsync());
                Assert.Equal(new Gain(0, -1 - i), controls.PluginConfiguration!.Find(typeof(Gain), 0));
            }
        }
        finally { Directory.Delete(root, true); }
    }

    private static string PluginXml(int stamp, int db) => $"""
        <setting version="1.21"><timestamp>{stamp}</timestamp><dspversion>100</dspversion>
        <item addr="26"><dec>{db}</dec></item>
        <filter name="PEQ_1_10" addr="8325"><type>PK</type><bypass>0</bypass><freq>100</freq><q>1</q><boost>1</boost></filter>
        </setting>
        """;

    [Theory]
    [InlineData(123456, "mute")]
    [InlineData(123457, "timestamp")]
    public async Task GuardFullWriteBeforeAnyDeviceChanges(int expected, string reason)
    {
        using var usb = new UsbReplies("matched") { Recording = true };
        await using var monitor = new DeviceMonitor(() => [() => usb]).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        Assert.True(controls.Synchronize(0, DspConfiguration.NewPreset(), (uint)expected));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Contains(reason, controls.Error);
        Assert.All(usb.Opcodes, op => Assert.True(op is 0x31 or 5 or 0x14));
    }

    private sealed class UsbReplies(string mode) : IDeviceTransport
    {
        private readonly DemoTransport bank = new();
        public bool Recording { get; set; }
        public List<byte> Opcodes { get; } = [];
        private bool started;
        public int Probes { get; private set; }
        private int timestamps;

        public ValueTask<ReadOnlyMemory<byte>> ExchangeAsync(ReadOnlyMemory<byte> packet, CancellationToken token)
        {
            var data = Packet.Unframe(packet.Span, true);
            if (Recording) Opcodes.Add(data[0]);
            if (data is [5, 255, 254, 2])
                return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame([5,255,254,0x12,0x34]));
            if (data is [5, 255, 200, 4])
            {
                if (mode == "unsupported") throw new TimeoutException();
                byte last = (byte)(mode == "changed-stamp" && timestamps++ > 0 ? 0x41 : 0x40);
                byte[] bytes = mode == "zero-stamp" ? [5,255,200,0,0,0,0] : [5,255,200,0,1,0xE2,last];
                return ValueTask.FromResult<ReadOnlyMemory<byte>>(Packet.Frame(bytes));
            }
            if (data is [0x14, 0, 0, 14])
            {
                Probes++;
                started = true;
                if (mode == "timeout") throw new TimeoutException();
                if (mode != "ok")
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
