using MiniDSPSharp.Core;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class PresetTests
{
    private static DspConfiguration Example() => DspConfiguration.NewPreset()
        .Copy(42, new Gain(0, -3))
        .Copy(42, new Delay(1, 2.5))
        .Copy(42, new Route(0, 2, -2, true))
        .Copy(42, new Peq(2, 7, EqShape.LowShelf, 65, 3, .7f, true))
        .Copy(42, new Crossover(1, true, 30, Slope.Butterworth24, true))
        .Copy(42, new Fir(1, [0,1,0,0,0,0,0], false))
        .Copy(42, new Fir(2, [1,0,-.2f,0,0,0,0], true));

    private static void Compare(DspConfiguration original, DspConfiguration copy)
    {
        Assert.Equal(104, copy.Count);
        foreach (var block in original.Blocks)
        {
            var found = copy.Find(block.GetType(), block.Index, block.Slot);
            if (block is Fir fir)
            {
                var other = Assert.IsType<Fir>(found);
                Assert.Equal(fir.Enabled, other.Enabled);
                Assert.Equal(fir.Taps.ToArray(), other.Taps.ToArray());
            }
            else Assert.Equal(block, found);
        }
    }

    [Fact]
    public void ExportRoundTripsAllBlocksAndClearsDeviceToken()
    {
        var preset = Example();
        using var output = new MemoryStream();
        preset.WriteXml(output);
        output.Position = 0;
        var copy = DspConfiguration.FromXml(output);
        Assert.Equal(0u, copy.PluginTimestamp);
        Compare(preset, copy);
    }

    [Fact]
    public void LocalCopyIsolatedByDeviceAndSlotAndPreviousVersionIsRecoverable()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PresetStore(dir.FullName);
            var config = Example();
            for (byte i = 0; i < 4; i++) store.Save("1234", i, config.Copy(42, new Gain(0, -i)));
            store.Save("1234", 1, config);
            Assert.Null(store.Load("1235", 1));
            Assert.Throws<ArgumentException>(() => store.Load("..", 0));
            Assert.Throws<ArgumentException>(() => store.Save("1234", 4, config));
            var loaded = store.Load("1234", 1)!;
            Compare(config, loaded);
            Assert.Equal(42u, loaded.PluginTimestamp);
            Assert.Equal(new Gain(0, -2), store.Load("1234", 2)!.Find(typeof(Gain), 0));
            using var backup = Assert.Single(dir.GetFiles("Config2-*.xml", SearchOption.AllDirectories)).OpenRead();
            Assert.Equal(new Gain(0, -1), DspConfiguration.FromXml(backup).Find(typeof(Gain), 0));
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public async Task SynchronizeDemoAndReadBackAllBlocks()
    {
        await using var monitor = new DeviceMonitor(demoOnly: true).WatchAsync().GetAsyncEnumerator();
        Assert.True(await monitor.MoveNextAsync());
        var controls = monitor.Current.Controls;
        var config = Example();
        Assert.True(controls.Synchronize(0, config, null));
        Assert.False(controls.SelectPreset(1));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Null(controls.Error);
        Assert.Equal(100, controls.Progress);
        Assert.True(controls.Download(0));
        Assert.True(await monitor.MoveNextAsync());
        Compare(config, controls.Configuration!);
        Assert.True(controls.Synchronize(1, config, null));
        Assert.True(await monitor.MoveNextAsync());
        Assert.Contains("Preset changed", controls.Error);
    }

    [Fact]
    public void RejectInvalidPresetBeforeWriting()
    {
        var taps = new float[2048];
        var config = Example().Copy(null, new Fir(0, [.. taps], true)).Copy(null, new Fir(1, [.. taps], true));
        using var output = new MemoryStream();
        Assert.Throws<ArgumentException>(() => config.WriteXml(output));
        Assert.Throws<ArgumentException>(() => new DspConfiguration().WriteXml(output));
        Assert.Empty(output.ToArray());
    }
}
