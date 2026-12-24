// 2x4 HD register map and sequencing adapted from minidsp-rs (Apache-2.0).
using System.Collections.Immutable;
using System.Globalization;
using MiniDSPSharp.Protocol;
using static MiniDSPSharp.Protocol.DspCommand;

namespace MiniDSPSharp.Core;

// Channels index inputs first, then outputs. Output-only settings start at zero.
// Parameterless Commands() is the original 2x4 HD implementation.
public abstract record DspSetting(int Index, int Slot = 0)
{
    public abstract IReadOnlyList<Command> Commands();
    protected internal static void Range(double number, double min, double max, string name)
    {
        if (!double.IsFinite(number) || number < min || number > max)
            throw new ArgumentException($"{name} must be between {min} and {max}.");
    }
    protected void Output() => Range(Index, 0, 3, "Output index");

    public sealed record Gain(int Channel, float Db) : DspSetting(Channel)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Range(Index, 0, 5, "Channel index");
            Range(Db, -72, 12, "Channel gain");
            return [Float(26 + Index, Db)];
        }
    }

    public sealed record Mute(int Channel, bool Muted) : DspSetting(Channel)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Range(Index, 0, 5, "Channel index");
            return [Integer(Index, Muted ? 1 : 2)];
        }
    }

    public sealed record Route(int Input, int Destination, float Db, bool Enabled) : DspSetting(Input, Destination)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Range(Index, 0, 1, "Input index");
            Range(Slot, 0, 3, "Output index");
            Range(Db, -72, 12, "Routing gain");
            int i = Index * 4 + Slot;
            return Enabled ? [Float(32 + i, Db), Integer(6 + i, 2)] : [Integer(6 + i, 1), Float(32 + i, Db)];
        }
    }

    public sealed record Delay(int Destination, double Ms) : DspSetting(Destination)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Output();
            Range(Ms, 0, 80, "Delay in ms");
            return [Integer(64 + Index, (int)Math.Round(Ms * 96, MidpointRounding.AwayFromZero))];
        }
    }

    public sealed record Polarity(int Destination, bool Inverted) : DspSetting(Destination)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Output();
            return [Integer(80 + Index, Inverted ? 1 : 0)];
        }
    }

    public sealed record Peq(int Channel, int Band, EqShape Shape, float Hz, float Db, float Q, bool Enabled)
        : DspSetting(Channel, Band)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Range(Index, 0, 5, "Channel index");
            Range(Slot, 0, 9, "Band index");
            Range(Hz, 10, 20000, "Frequency");
            Range(Db, -16, 16, "EQ gain");
            Range(Q, 0.1, 50, "Q");
            int address = 8325 + 50 * Index - 5 * Slot;
            if (!Enabled) return [Bypass(address, true)];
            var filter = Core.Biquad.Equalizer(Shape, Hz, Db, Q);
            return [DspCommand.Biquad(address, filter.Coefficients), Bypass(address, false)];
        }
    }

    public sealed record Crossover(int Destination, bool HighPass, float Hz, Slope Slope, bool Enabled)
        : DspSetting(Destination, HighPass ? 0 : 1)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Output();
            Range(Hz, 10, 20000, "Frequency");
            int address = 8580 + 40 * Index + (HighPass ? 20 : 0);
            if (!Enabled) return [Bypass(address, true)];
            var stages = Core.Biquad.Crossover(HighPass, Hz, Slope);
            var commands = new List<Command>();
            for (int i = 0; i < 4; i++)
                commands.Add(DspCommand.Biquad(address + i * 5,
                    (i < stages.Length ? stages[i] : Core.Biquad.Identity).Coefficients));
            commands.Add(Bypass(address, false));
            return commands;
        }
    }

    public sealed record Compressor(int Destination, float Threshold, float Ratio, float Attack, float Release,
        bool Enabled) : DspSetting(Destination)
    {
        public override IReadOnlyList<Command> Commands()
        {
            Output();
            Range(Threshold, -60, 0, "Threshold");
            Range(Ratio, 1, 100, "Ratio");
            Range(Attack, 0.1, 1000, "Attack");
            Range(Release, 1, 5000, "Release");
            if (!Enabled) return [Integer(22 + Index, 3)];
            int address = 40 + 6 * Index;
            return [Float(address, Threshold), Float(address + 2, Ratio), Float(address + 4, Attack),
                Float(address + 5, Release), Integer(22 + Index, 2)];
        }
    }

    public sealed record Fir(int Destination, ImmutableArray<float> Taps, bool Enabled) : DspSetting(Destination)
    {
        public static ImmutableArray<float> Parse(string text)
        {
            var tokens = text.Split([' ', '\r', '\n', '\t', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
            Range(tokens.Length, 6, 2048, "Tap count");
            return tokens.Select(s => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture,
                out float f) && float.IsFinite(f) ? f : throw new ArgumentException("Use finite numbers with decimal points."))
                .ToImmutableArray();
        }

        public override IReadOnlyList<Command> Commands()
        {
            Output();
            if (!Enabled) return [Integer(14 + Index, 3)];
            Range(Taps.Length, 6, 2048, "Tap count");
            byte index = (byte)Index;
            var commands = new List<Command> { Integer(84 + Index * 2049, Taps.Length), FirStart(index) };
            for (var i = 0; i < Taps.Length; i += 14)
                commands.Add(FirData(index, Taps.AsSpan(i, Math.Min(14, Taps.Length - i))));
            commands.Add(FirEnd());
            commands.Add(Integer(14 + Index, 2));
            return commands;
        }
    }
}
