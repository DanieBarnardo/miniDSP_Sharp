using MiniDSPSharp.Protocol;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

/// <summary>Editing capabilities only. A profile does not grant permission to write to USB.</summary>
public sealed class DspProfile
{
    public static DspProfile Two { get; } = new(false);
    public static DspProfile Ten { get; } = new(true);

    private DspProfile(bool ten) => IsTen = ten;

    public bool IsTen { get; }
    public string Name => IsTen ? "10x10 HD" : "2x4 HD";
    public int SampleRate => IsTen ? TenMap.SampleRate : Biquad.SampleRate;
    public int Inputs => IsTen ? 10 : 2;
    public int Outputs => IsTen ? 10 : 4;
    public int Bands => IsTen ? 6 : 10;
    public int Blocks => (Inputs + Outputs) * (Bands + 2) + Inputs * Outputs + Outputs * (IsTen ? 4 : 6);

    public IReadOnlyList<Command> Commands(DspSetting setting, bool full = false)
    {
        if (IsTen) return TenMap.Commands(setting, full);
        if (!full) return setting.Commands();

        // A full transfer includes bypassed parameters. Never enable the block in transit.
        DspSetting? active = setting switch
        {
            Compressor { Enabled: false } c => c with { Enabled = true },
            Fir { Enabled: false } f => f with { Enabled = true },
            Peq { Enabled: false } p => p with { Enabled = true },
            Crossover { Enabled: false } c => c with { Enabled = true },
            _ => null
        };
        if (active == null) return setting.Commands();
        var bypass = setting.Commands().Single();
        return [bypass, .. active.Commands().SkipLast(1), bypass];
    }
}
