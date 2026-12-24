using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

public sealed partial class DspConfiguration
{
    public uint? PluginTimestamp { get; private init; }

    // Legacy miniDSP 2x4 HD <setting> format, as in minidsp-rs test_fixtures/config1.
    public static DspConfiguration FromXml(Stream stream)
    {
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 4_000_000
        });
        var root = XElement.Load(reader);
        if (root.Name == "miniDSPSharp") return ReadTenXml(root);
        if (root.Name != "setting" || (int?)root.Element("dspversion") != 100 ||
            !root.Elements("filter").Any(x => (string?)x.Attribute("name") == "PEQ_1_10" && (int?)x.Attribute("addr") == 8325))
            throw new InvalidDataException("Expected a 96 kHz 2x4 HD setting XML file.");

        var result = new DspConfiguration
        {
            template = root,
            PluginTimestamp = uint.TryParse(root.Element("timestamp")?.Value, NumberStyles.None,
                CultureInfo.InvariantCulture, out var stamp) ? stamp : null
        };
        var items = root.Elements().Where(x => x.Attribute("addr") != null)
            .ToDictionary(x => (int)x.Attribute("addr")!);
        float Number(int address) => (float?)items.GetValueOrDefault(address)?.Element("dec") ?? float.NaN;
        for (int i = 0; i < 6; i++)
        {
            result.Add(new Gain(i, Number(26 + i)));
            if (Number(i) is 1 or 2) result.Add(new Mute(i, Number(i) == 1));
            for (int b = 0; b < 10; b++)
            {
                if (!items.TryGetValue(8325 + 50 * i - 5 * b, out var eq)) continue;
                EqShape? shape = eq.Element("type")?.Value switch
                {
                    "PK" => EqShape.Peak, "SL" or "LS" => EqShape.LowShelf,
                    "SH" or "HS" => EqShape.HighShelf, "NOTCH" => EqShape.Notch, _ => null
                };
                if (shape != null && (int?)eq.Element("bypass") is 0 or 1)
                    result.Add(new Peq(i, b, shape.Value, (float)eq.Element("freq")!,
                        (float)eq.Element("boost")!, (float)eq.Element("q")!, (int)eq.Element("bypass")! == 0));
            }
        }
        for (int i = 0; i < 8; i++)
            if (Number(6 + i) is 1 or 2)
                result.Add(new Route(i / 4, i % 4, Number(32 + i), Number(6 + i) == 2));

        for (int i = 0; i < 4; i++)
        {
            result.Add(new Delay(i, Number(64 + i)));
            if (Number(80 + i) is 0 or 1) result.Add(new Polarity(i, Number(80 + i) == 1));
            int a = 40 + 6 * i;
            if (Number(22 + i) is 2 or 3)
                result.Add(new Compressor(i, Number(a), Number(a+2), Number(a+4), Number(a+5), Number(22+i) == 2));
            for (int group = 0; group < 2; group++)
            {
                if (!items.TryGetValue(8580 + 40 * i + 20 * group, out var x)) continue;
                string code = x.Element("type")?.Value ?? "";
                Slope? slope = code.Replace("HPF", "PF").Replace("LPF", "PF") switch
                {
                    "LRPF_8" => Slope.LinkwitzRiley48, "LRPF_4" => Slope.LinkwitzRiley24,
                    "BWPF_2" or "BTPF_2" => Slope.Butterworth12,
                    "BWPF_4" or "BTPF_4" => Slope.Butterworth24, _ => null
                };
                if (slope != null && (int?)x.Element("bypass") is 0 or 1)
                    result.Add(new Crossover(i, code.Contains("HPF"), (float)x.Element("freq")!,
                        slope.Value, (int)x.Element("bypass")! == 0));
            }
            int address = 84 + i * 2049;
            int count = (int)Number(address);
            if (count is < 6 or > 2048 || Number(14 + i) is not (2 or 3) ||
                !items.TryGetValue(address + 1, out var fir)) continue;
            var taps = fir.Descendants("subpara").OrderBy(x => (int?)x.Attribute("row"))
                .SelectMany(x => x.Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Take(count).Select(s => BitConverter.UInt32BitsToSingle(uint.Parse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture)))
                .ToArray();
            if (taps.Length == count && taps.All(float.IsFinite))
                result.Add(new Fir(i, [.. taps], Number(14 + i) == 2));
        }
        if (result.Count == 0) throw new InvalidDataException("No supported DSP parameters found.");
        return result;
    }
}
