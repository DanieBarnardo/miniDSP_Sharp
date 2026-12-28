// Addresses and command conventions adapted from minidsp-rs protocol/src/device/m10x10hd.rs
// and protocol/src/dialect.rs at 8e987f9 (Apache-2.0).
using MiniDSPSharp.Protocol;

namespace MiniDSPSharp.Core;

/// <summary>Provisional full 10x10 HD plug-in mapping for offline work and simulation only.</summary>
public static class TenMap
{
    // The manual specifies 48 kHz for ten inputs. Rust's 96 kHz value conflicts with that.
    public const int SampleRate = 48000;
    private const uint Unity = 0x0080_0000;

    // Global channel order: eight analogue then two digital inputs, followed by outputs in the same order.
    private static readonly int[] Gains = [11, 12, 13, 14, 15, 16, 17, 18, 54, 55, 1224, 1225, 1233, 1226, 1227, 1228, 1229, 1230, 1231, 1232];
    private static readonly int[] Mutes = [59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 1214, 1215, 1216, 1223, 1217, 1218, 1219, 1220, 1221, 1222];
    private static readonly int[] Delays = [1194, 1203, 1195, 1196, 1197, 1198, 1199, 1200, 1201, 1202];
    private static readonly int[] Polarities = [1204, 1212, 1213, 1211, 1210, 1209, 1208, 1207, 1206, 1205];

    // Six ordinary PEQs, no SUB_EQ mode. Use the upstream PEQ_n_6 symbols even for outputs,
    // where the generated descriptors omit them. Confirm ordering against an official export.
    private static readonly int[] PeqStarts = [106, 136, 166, 196, 226, 256, 286, 316, 346, 376, 1159, 919, 949, 1189, 979, 1009, 1039, 1069, 1099, 1129];

    // Rust's nested gate tables in input-major order. Routing is on/off with no per-route gain.
    private static readonly int[,] Routes =
    {
        { 465, 412, 467, 477, 429, 448, 482, 470, 406, 438 },
        { 399, 419, 394, 391, 455, 401, 459, 454, 417, 464 },
        { 422, 426, 436, 483, 395, 432, 416, 414, 446, 449 },
        { 439, 392, 456, 468, 474, 423, 408, 452, 461, 453 },
        { 444, 404, 440, 424, 437, 415, 413, 403, 460, 480 },
        { 434, 471, 393, 445, 397, 400, 462, 472, 458, 466 },
        { 433, 388, 390, 402, 430, 431, 442, 475, 441, 476 },
        { 421, 420, 435, 411, 389, 384, 457, 386, 418, 447 },
        { 387, 443, 405, 407, 428, 427, 473, 398, 409, 478 },
        { 410, 451, 450, 425, 469, 396, 463, 481, 385, 479 },
    };

    private static int Index(int index, int count)
    {
        if ((uint)index >= count) throw new ArgumentOutOfRangeException(nameof(index));
        return index;
    }

    public static int Gain(int channel) => Gains[Index(channel, 20)];
    public static int Mute(int channel) => Mutes[Index(channel, 20)];
    public static int Delay(int output) => Delays[Index(output, 10)];
    public static int Polarity(int output) => Polarities[Index(output, 10)];
    public static int Route(int input, int output) => Routes[Index(input, 10), Index(output, 10)];
    public static int Peq(int channel, int band) => PeqStarts[Index(channel, 20)] - 5 * Index(band, 6);

    // BPF_n_1 and BPF_n_5. The HP/LP assignment follows the 2x4 HD convention pending verification.
    public static int Crossover(int output, bool highPass) => 494 + 40 * Index(output, 10) + (highPass ? 20 : 0);

    public static IReadOnlyList<Command> Commands(DspSetting setting, bool full = false)
    {
        int i = setting.Index;
        switch (setting)
        {
            case DspSetting.Gain g:
                DspSetting.Range(g.Db, -72, 12, "Channel gain");
                return [DspCommand.Word(Gain(i), FixedPoint.Encode((float)Math.Pow(10, g.Db / 20d)))];
            case DspSetting.Mute mute:
                return [DspCommand.Word(Mute(i), mute.Muted ? 0 : Unity)];
            case DspSetting.Route route:
                DspSetting.Range(route.Db, 0, 0, "Routing gain");
                return [DspCommand.Word(Route(i, route.Slot), route.Enabled ? Unity : 0)];
            case DspSetting.Delay delay:
                DspSetting.Range(delay.Ms, 0, i < 8 ? 15 : 8, "Delay in ms");
                uint samples = (uint)Math.Round(delay.Ms * SampleRate / 1000, MidpointRounding.AwayFromZero);
                return [DspCommand.Word(Delay(i), samples)];
            case DspSetting.Polarity polarity:
                return [DspCommand.Word(Polarity(i), polarity.Inverted ? 0xFF80_0000 : Unity)];
            case DspSetting.Peq p:
                DspSetting.Range(p.Hz, 10, 20000, "Frequency");
                DspSetting.Range(p.Db, -16, 16, "EQ gain");
                DspSetting.Range(p.Q, 0.1, 50, "Q");
                return Filter(Peq(i, p.Slot), p.Enabled, full,
                    [Biquad.Equalizer(p.Shape, p.Hz, p.Db, p.Q, SampleRate)], 1);
            case DspSetting.Crossover x:
                DspSetting.Range(x.Hz, 10, 20000, "Frequency");
                return Filter(Crossover(i, x.HighPass), x.Enabled, full,
                    Biquad.Crossover(x.HighPass, x.Hz, x.Slope, SampleRate), 4);
            default:
                throw new ArgumentException("This block is unavailable on the 10x10 HD profile.", nameof(setting));
        }
    }

    private static IReadOnlyList<Command> Filter(int address, bool enabled, bool full, Biquad[] stages, int count)
    {
        var result = new List<Command>();
        if (!enabled) result.Add(DspCommand.ShortBypass(address, true));
        if (enabled || full)
        {
            for (int i = 0; i < count; i++)
            {
                var stage = i < stages.Length ? stages[i].Quantize() : Biquad.Identity;
                result.Add(DspCommand.FixedBiquad(address + i * 5, stage.Coefficients));
            }
        }
        if (enabled) result.Add(DspCommand.ShortBypass(address, false));
        return result;
    }
}
