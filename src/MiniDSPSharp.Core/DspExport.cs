using System.Globalization;
using System.Xml.Linq;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

public sealed partial class DspConfiguration
{
    private XElement? template;
    public IReadOnlyList<DspSetting> Blocks => settings.Values.OrderBy(s => s.GetType().Name, StringComparer.Ordinal)
        .ThenBy(s => s.Index).ThenBy(s => s.Slot).ToArray();

    public DspConfiguration Copy(uint? timestamp, DspSetting? edit = null)
    {
        var copy = new DspConfiguration(Profile) { PluginTimestamp = timestamp, template = template };
        foreach (var pair in settings) copy.settings[pair.Key] = pair.Value;
        if (edit != null)
        {
            _ = Profile.Commands(edit);
            copy.settings[(edit.GetType(), edit.Index, edit.Slot)] = edit;
        }
        return copy;
    }

    public static DspConfiguration NewPreset() => NewPreset(DspProfile.Two);

    public static DspConfiguration NewPreset(DspProfile profile)
    {
        var result = new DspConfiguration(profile);
        for (int i = 0; i < profile.Inputs + profile.Outputs; i++)
        {
            result.Add(new Gain(i, 0));
            result.Add(new Mute(i, i >= profile.Inputs));
            for (int b = 0; b < profile.Bands; b++) result.Add(new Peq(i, b, EqShape.Peak, 1000, 0, .7071f, false));
        }
        for (int i = 0; i < profile.Outputs; i++)
        {
            for (int j = 0; j < profile.Inputs; j++) result.Add(new Route(j, i, 0, j == i % profile.Inputs));
            result.Add(new Delay(i, 0));
            result.Add(new Polarity(i, false));
            if (!profile.IsTen) result.Add(new Compressor(i, -30, 4, 40, 100, false));
            if (!profile.IsTen) result.Add(new Fir(i, [1,0,0,0,0,0], false));
            foreach (bool high in new[] { false, true })
                result.Add(new Crossover(i, high, 80, Slope.LinkwitzRiley24, false));
        }
        return result;
    }

    public void ValidatePreset()
    {
        if (Count != Profile.Blocks) throw new ArgumentException($"A complete {Profile.Name} preset requires {Profile.Blocks} supported blocks. Found {Count}.");
        int total = 0;
        foreach (var block in Blocks)
        {
            foreach (var command in Profile.Commands(block, full: Profile.IsTen)) _ = command.Encode();
            if (block is not Fir f) continue;
            if (f.Taps.Length is < 6 or > 2048 || !f.Taps.All(float.IsFinite))
                throw new ArgumentException("Invalid FIR taps.");
            total += f.Taps.Length;
        }
        if (total > 4096) throw new ArgumentException("The four FIR allocations exceed 4,096 taps.");
    }

    // Legacy 1.21 setting format. Keep labels, links and other plug-in-only fields on import.
    public void WriteXml(Stream output, bool local = false)
    {
        ValidatePreset();
        if (Profile.IsTen) { WriteTenXml(output); return; }
        var root = template == null ? new XElement("setting", new XAttribute("version", "1.21")) : new XElement(template);
        root.SetElementValue("timestamp", local ? PluginTimestamp ?? 0 : 0);
        root.SetElementValue("dspversion", 100);
        if (template == null)
        {
            root.Add(new XElement("master_mute", 0));
            void Label(string name, string value) => root.Add(new XElement("label",
                new XAttribute("name", name), new XAttribute("text", value)));
            foreach (string name in new[] { "Input1","Input2","Output1","Output2","Output3","Output4" }) Label(name, name);
            for (int i = 3; i <= 6; i++)
            {
                Label($"FIR_{i}_Coeffs", "Default taps used.");
                Label($"FIR_{i}_Min_Taps", "6");
                Label($"FIR_{i}_Max_Taps", "2048");
            }
            Label("FIR_Max_Taps_Total", "4096");
        }
        var map = root.Elements().Where(x => x.Attribute("addr") != null).ToDictionary(x => (int)x.Attribute("addr")!);
        XElement Node(int address, string name, string tag = "item")
        {
            if (!map.TryGetValue(address, out var node))
                map[address] = node = new XElement(tag, new XAttribute("name", name), new XAttribute("addr", address));
            return node;
        }
        static string Hex(float value) => BitConverter.SingleToUInt32Bits(value).ToString("x8");
        void Item(int address, string name, double value, bool floating = false, int? samples = null)
        {
            var node = Node(address, name);
            node.SetElementValue("dec", (float)value);
            node.SetElementValue("hex", floating ? Hex((float)value) : (samples ?? (int)value).ToString("x8"));
        }
        void Filter(int address, string name, float hz, float q, float gain, string type, bool enabled, float[] values)
        {
            var node = Node(address, name, "filter");
            node.SetElementValue("freq", hz);
            node.SetElementValue("q", q);
            node.SetElementValue("boost", gain);
            node.SetElementValue("type", type);
            node.SetElementValue("bypass", enabled ? 0 : 1);
            node.SetElementValue("dec", string.Join(",", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + ",");
            node.SetElementValue("hex", string.Join(",", values.Select(Hex)) + ",");
        }
        for (int i = 68; i < 80; i++)
            if (!map.ContainsKey(i)) Item(i, i < 70 ? $"Meter02_C1_{i-68}" :
                i < 78 ? $"Meter10_C1_{i-70}" : $"polarity_in_{i-77}_0", 0);
        foreach (var block in Blocks)
        {
            int i = block.Index, n = i + 3;
            switch (block)
            {
                case Gain g: Item(26+i, $"DGain_{i+1}_0", g.Db, true); break;
                case Mute m: Item(i, $"DGain_{i+1}_0_status", m.Muted ? 1 : 2); break;
                case Route r:
                    int offset = i * 4 + r.Slot;
                    string mixer = $"MixerNxMSmoothed1_{i}_{r.Slot}";
                    Item(6+offset, mixer+"_status", r.Enabled ? 2 : 1);
                    Item(32+offset, mixer, r.Db, true);
                    break;
                case Delay d:
                    Item(18+i, $"Delay_{n}_0_status", d.Ms > 0 ? 2 : 3);
                    Item(64+i, $"Delay_{n}_0", d.Ms, samples: (int)Math.Round(d.Ms*96, MidpointRounding.AwayFromZero));
                    break;
                case Polarity p: Item(80+i, $"polarity_out_{i+1}_0", p.Inverted ? 1 : 0); break;
                case Compressor c:
                    int a = 40 + i*6;
                    string comp = $"COMP_{n}_0_";
                    Item(22+i, comp+"status", c.Enabled ? 2 : 3);
                    Item(a, comp+"threshold", c.Threshold, true);
                    if (!map.ContainsKey(a+1)) Item(a+1, comp+"gain", 0, true);
                    Item(a+2, comp+"ratio", c.Ratio, true);
                    if (!map.ContainsKey(a+3)) Item(a+3, comp+"knee", 20, true);
                    Item(a+4, comp+"atime", c.Attack, true);
                    Item(a+5, comp+"rtime", c.Release, true);
                    break;
                case Peq p:
                    string type = p.Shape switch { EqShape.LowShelf => "SL", EqShape.HighShelf => "SH", EqShape.Notch => "NOTCH", _ => "PK" };
                    var eq = p.Db == 0 && p.Shape != EqShape.Notch ? Biquad.Identity : Biquad.Equalizer(p.Shape,p.Hz,p.Db,p.Q);
                    Filter(8325+50*i-5*p.Slot, $"PEQ_{i+1}_{10-p.Slot}", p.Hz,p.Q,p.Db,type,p.Enabled,eq.Coefficients);
                    break;
                case Crossover c:
                    string code = (c.Slope is Slope.Butterworth12 or Slope.Butterworth24 ? "BW" : "LR") +
                        (c.HighPass ? "HPF_" : "LPF_") + (c.Slope == Slope.Butterworth12 ? 2 : c.Slope == Slope.LinkwitzRiley48 ? 8 : 4);
                    var stages = Biquad.Crossover(c.HighPass,c.Hz,c.Slope);
                    Filter(8580+40*i+(c.HighPass ? 20 : 0), $"BPF_{n}_{(c.HighPass ? 5 : 1)}", c.Hz,0,0,code,c.Enabled,
                        stages.Concat(Enumerable.Repeat(Biquad.Identity, 4-stages.Length)).SelectMany(s => s.Coefficients).ToArray());
                    break;
                case Fir f:
                    int addr = 84 + i*2049;
                    Item(14+i, $"FIR_{n}_0_status", f.Enabled ? 2 : 3);
                    Item(addr, $"FIR_{n}_0_Taps", f.Taps.Length);
                    var padded = new float[2048];
                    f.Taps.CopyTo(padded);
                    Node(addr+1, $"FIR_{n}_0", "fir").ReplaceNodes(new XElement("para",
                        new XAttribute("count",2048), new XAttribute("rows",103), padded.Chunk(20).Select((row,index) =>
                            new XElement("subpara", new XAttribute("row",index), string.Join(",",row.Select(Hex))))));
                    break;
            }
        }
        root.Elements().Where(x => x.Attribute("addr") != null || x.Name == "link").Remove();
        root.Add(map.OrderBy(p => p.Key).Select(p => p.Value));
        root.Add(template?.Element("link") ?? new XElement("link"));
        root.Save(output, SaveOptions.OmitDuplicateNamespaces);
    }
}
