using System.Xml.Linq;
using MiniDSPSharp.Core;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Tests;

public class TenPresetTests
{
    private static DspConfiguration Example() => DspConfiguration.NewPreset(DspProfile.Ten)
        .Copy(null, new Gain(19, -4))
        .Copy(null, new Mute(19, false))
        .Copy(null, new Delay(9, 7.25))
        .Copy(null, new Polarity(8, true))
        .Copy(null, new Route(9, 0, 0, true))
        .Copy(null, new Peq(19, 5, EqShape.LowShelf, 37, -4.5f, .7071f, true))
        .Copy(null, new Crossover(9, true, 18, Slope.Butterworth24, true));

    private static XElement Xml()
    {
        using var stream = new MemoryStream();
        Example().WriteXml(stream);
        stream.Position = 0;
        return XElement.Load(stream);
    }

    private static DspConfiguration Read(XElement root)
    {
        using var stream = new MemoryStream();
        root.Save(stream);
        stream.Position = 0;
        return DspConfiguration.FromXml(stream);
    }

    [Fact]
    public void RoundTripsAllSettingsIncludingDigitalChannelsAndMetadata()
    {
        var root = Xml();
        Assert.Null(root.Element("dspversion"));
        root.Add(new XElement("metadata", new XElement("description", "REW test")));
        var copy = Read(root);
        Assert.Same(DspProfile.Ten, copy.Profile);
        Assert.Equal(300, copy.Count);
        Assert.Equal(Example().Blocks.ToArray(), copy.Blocks.ToArray());
        Assert.Null(copy.PluginTimestamp);
        using var output = new MemoryStream();
        copy.Copy(null, new Gain(1, -2)).WriteXml(output);
        output.Position = 0;
        Assert.Equal("REW test", XElement.Load(output).Element("metadata")?.Element("description")?.Value);
    }

    [Fact]
    public void RejectsWrongProfileRateDuplicateInvalidAndMissingBlocks()
    {
        var root = Xml();
        root.SetAttributeValue("sampleRate", 96000);
        Assert.Throws<InvalidDataException>(() => Read(root));
        root.SetAttributeValue("sampleRate", 48000);
        root.SetAttributeValue("profile", "2x4HD");
        Assert.Throws<InvalidDataException>(() => Read(root));
        root.SetAttributeValue("profile", "10x10HD");
        root.Add(new XElement(root.Elements().First()));
        Assert.Throws<InvalidDataException>(() => Read(root));
        root.Elements().Last().Remove();
        var delay = root.Elements("Delay").Last();
        delay.SetAttributeValue("ms", 9);
        Assert.ThrowsAny<ArgumentException>(() => Read(root));
        delay.Remove();
        Assert.ThrowsAny<ArgumentException>(() => Read(root));
    }

    [Theory]
    [InlineData("Demo")]
    [InlineData("1234")]
    public void SameSerialAndSlotHaveSeparateStores(string id)
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var store = new PresetStore(dir.FullName);
            var ten = PresetStore.DeviceKey(DspProfile.Ten, id);
            var preset = Example();
            var two = DspConfiguration.NewPreset();
            store.Save(id, 3, two);
            store.Save(ten, 3, preset);
            Assert.Equal(104, store.Load(id, 3)!.Count);
            Assert.Equal(300, store.Load(ten, 3)!.Count);
            Assert.Null(store.Load(ten, 0));
            Assert.Throws<InvalidDataException>(() => store.Save(ten, 3, two));
            Assert.Throws<InvalidDataException>(() => store.Save(id, 3, preset));
            Assert.Throws<ArgumentException>(() => store.Load("10x10HD-../other", 3));
            store.Save(ten, 3, preset.Copy(null, new Gain(19, -9)));
            using var backup = Assert.Single(dir.GetFiles("Config4-*.xml", SearchOption.AllDirectories)).OpenRead();
            Assert.Equal(new Gain(19, -4), DspConfiguration.FromXml(backup).Find(typeof(Gain), 19));
            File.Copy(Path.Combine(dir.FullName, id, "Config4.xml"), Path.Combine(dir.FullName, ten, "Config4.xml"), true);
            Assert.Throws<InvalidDataException>(() => store.Load(ten, 3));
        }
        finally { dir.Delete(true); }
    }
}
