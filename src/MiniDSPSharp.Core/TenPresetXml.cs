using System.Xml.Linq;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

public sealed partial class DspConfiguration
{
    // This versioned app format stores design parameters only. It must not be
    // mistaken for the manufacturer's <setting> file or a hardware backup.
    private void WriteTenXml(Stream output)
    {
        static XAttribute Attr(string name, object value) => new(name, value);
        static XElement Node(DspSetting block)
        {
            var node = new XElement(block.GetType().Name, Attr("index", block.Index));
            switch (block)
            {
                case Gain g: node.Add(Attr("db", g.Db)); break;
                case Mute m: node.Add(Attr("muted", m.Muted)); break;
                case Route r: node.Add(Attr("output", r.Slot), Attr("enabled", r.Enabled)); break;
                case Polarity p: node.Add(Attr("inverted", p.Inverted)); break;
                case Delay d: node.Add(Attr("ms", d.Ms)); break;
                case Peq p:
                    node.Add(Attr("band", p.Slot), Attr("shape", p.Shape), Attr("hz", p.Hz),
                        Attr("db", p.Db), Attr("q", p.Q), Attr("enabled", p.Enabled));
                    break;
                case Crossover x:
                    node.Add(Attr("highPass", x.HighPass), Attr("hz", x.Hz),
                        Attr("slope", x.Slope), Attr("enabled", x.Enabled));
                    break;
                default: throw new InvalidDataException("Unsupported 10x10 HD setting.");
            }
            return node;
        }

        new XElement("miniDSPSharp", Attr("version", 1), Attr("profile", "10x10HD"),
            Attr("sampleRate", Profile.SampleRate), Blocks.Select(Node), template?.Elements("metadata")).Save(output);
    }

    private static DspConfiguration ReadTenXml(XElement root)
    {
        if ((string?)root.Attribute("profile") != "10x10HD" || (int?)root.Attribute("version") != 1 ||
            (int?)root.Attribute("sampleRate") != DspProfile.Ten.SampleRate)
            throw new InvalidDataException("Expected a miniDSPSharp 10x10 HD v1 preset at 48 kHz.");

        var result = new DspConfiguration(DspProfile.Ten) { template = root };
        foreach (var node in root.Elements().Where(n => n.Name != "metadata"))
        {
            XAttribute Required(string name) => node.Attribute(name) ??
                throw new InvalidDataException($"Missing {name} on {node.Name}.");
            T Choice<T>(string name) where T : struct, Enum =>
                Enum.TryParse<T>(Required(name).Value, out var value) && Enum.IsDefined(value)
                    ? value : throw new InvalidDataException($"Invalid {name} on {node.Name}.");

            int i = (int)Required("index");
            DspSetting block = node.Name.ToString() switch
            {
                nameof(Gain) => new Gain(i, (float)Required("db")),
                nameof(Mute) => new Mute(i, (bool)Required("muted")),
                nameof(Route) => new Route(i, (int)Required("output"), 0, (bool)Required("enabled")),
                nameof(Polarity) => new Polarity(i, (bool)Required("inverted")),
                nameof(Delay) => new Delay(i, (double)Required("ms")),
                nameof(Peq) => new Peq(i, (int)Required("band"), Choice<EqShape>("shape"),
                    (float)Required("hz"), (float)Required("db"), (float)Required("q"), (bool)Required("enabled")),
                nameof(Crossover) => new Crossover(i, (bool)Required("highPass"), (float)Required("hz"),
                    Choice<Slope>("slope"), (bool)Required("enabled")),
                _ => throw new InvalidDataException($"Unsupported preset block {node.Name}.")
            };
            if (!result.settings.TryAdd((block.GetType(), i, block.Slot), block))
                throw new InvalidDataException($"Duplicate {node.Name} setting.");
        }
        result.ValidatePreset();
        return result;
    }
}
