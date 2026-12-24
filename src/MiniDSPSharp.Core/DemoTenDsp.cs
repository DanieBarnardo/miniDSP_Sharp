using System.Buffers.Binary;
using MiniDSPSharp.Protocol;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

// The 10x10 simulator accepts only mapped short-address writes. Keep design metadata
// separately because the original EQ shape and parameters cannot be recovered from words.
internal sealed class DemoTenDsp : IDemoDsp
{
    internal const int RegisterCount = 1234; // Through the last output gain register.
    private readonly uint[] words = new uint[RegisterCount];
    private readonly HashSet<int> scalar = [];
    private readonly Dictionary<int, int> stageGroups = [];
    private readonly Dictionary<int, DspSetting> parameters = [];
    private readonly HashSet<int> bypassed = [];

    public DemoTenDsp()
    {
        var profile = DspProfile.Ten;
        for (int i = 0; i < profile.Inputs + profile.Outputs; i++)
        {
            scalar.Add(TenMap.Mute(i));
            scalar.Add(TenMap.Gain(i));
            for (int band = 0; band < profile.Bands; band++)
            {
                int start = TenMap.Peq(i, band);
                stageGroups.Add(start, start);
            }
        }
        for (int output = 0; output < profile.Outputs; output++)
        {
            scalar.Add(TenMap.Delay(output));
            scalar.Add(TenMap.Polarity(output));
            for (int input = 0; input < profile.Inputs; input++)
                scalar.Add(TenMap.Route(input, output));
            foreach (bool high in new[] { false, true })
            {
                int start = TenMap.Crossover(output, high);
                for (int stage = 0; stage < 4; stage++)
                    stageGroups.Add(start + stage * 5, start);
            }
        }
        foreach (var setting in DspConfiguration.NewPreset(profile).Blocks)
        {
            foreach (var command in profile.Commands(setting, full: true)) Write(command.Encode());
            Remember(setting);
        }
    }

    public byte[] Write(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 3) throw new InvalidDataException("Truncated DSP command.");
        int header = BinaryPrimitives.ReadUInt16BigEndian(payload[1..]);
        bool flag = (header & 0x8000) != 0;
        int address = header & 0x7FFF;
        switch (payload)
        {
            case [0x13, _, _, _, _, _, _] when flag && scalar.Contains(address):
                words[address] = BinaryPrimitives.ReadUInt32BigEndian(payload[3..]);
                break;
            case [0x19, _, _] when stageGroups.TryGetValue(address, out var start) && start == address:
                if (flag) bypassed.Add(address);
                else bypassed.Remove(address);
                break;
            case [0x30, _, _, 0, 0, ..] when flag && payload.Length == 25 && stageGroups.TryGetValue(address, out var group):
                parameters.Remove(group);
                for (int i = 0; i < 5; i++)
                    words[address + i] = BinaryPrimitives.ReadUInt32BigEndian(payload[(5 + 4 * i)..]);
                break;
            default: throw new InvalidDataException("Invalid simulated 10x10 HD command.");
        }
        return [];
    }

    public void Remember(DspSetting setting)
    {
        // Bypass alone must leave the existing design intact. A coefficient write
        // invalidated the previous metadata above, so only then can TryAdd replace it.
        if (setting is Peq p) parameters.TryAdd(TenMap.Peq(p.Index, p.Slot), p);
        if (setting is Crossover c) parameters.TryAdd(TenMap.Crossover(c.Index, c.HighPass), c);
    }

    public DspSetting? Filter(int address) => parameters.GetValueOrDefault(address) switch
    {
        Peq p => p with { Enabled = !bypassed.Contains(address) },
        Crossover c => c with { Enabled = !bypassed.Contains(address) },
        _ => null
    };

    public byte[] ReadRegisters(int address, int count)
    {
        // Simulator-only 0x14 dump. The response carries raw bits in little-endian
        // words like the 2x4 simulator. This is not a claim about 10x10 USB readback.
        if (address + count > words.Length) throw new InvalidDataException("Invalid simulated register range.");
        var data = new byte[3 + 4 * count];
        data[0] = 0x14;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1), (ushort)address);
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(3 + 4 * i), words[address + i]);
        return data;
    }
}

public sealed partial class DspConfiguration
{
    internal static async Task<DspConfiguration> ReadTenDemoAsync(MiniDspClient client, Action<int> progress,
        CancellationToken token)
    {
        if (client.Simulator is not DemoTenDsp bank) throw new NotSupportedException("10x10 readback is Demo only.");
        var words = new uint[DemoTenDsp.RegisterCount];
        for (int i = 0; i < words.Length; i += Command.ReadFloats.MaxCount)
        {
            int count = Math.Min(Command.ReadFloats.MaxCount, words.Length - i);
            var reply = (Response.FloatData)await client.SendAsync(new Command.ReadFloats((ushort)i, (byte)count), token);
            for (int j = 0; j < count; j++) words[i + j] = BitConverter.SingleToUInt32Bits(reply.Values.Span[j]);
            progress(95 * (i + count) / words.Length);
        }

        var result = new DspConfiguration(DspProfile.Ten);
        void Filter(int address, Type type, int index, int slot, int length)
        {
            if (bank.Filter(address) is { } design) result.Add(design);
            else result.coefficients[(type, index, slot)] = words[address..(address + length)].Select(FixedPoint.Decode).ToArray();
        }

        for (int i = 0; i < result.Profile.Inputs + result.Profile.Outputs; i++)
        {
            float linear = FixedPoint.Decode(words[TenMap.Gain(i)]);
            // Quantizing the minimum gain can round it just below the editable limit.
            result.Add(new Gain(i, Math.Clamp(20 * MathF.Log10(linear), -72, 12)));
            result.Add(new Mute(i, words[TenMap.Mute(i)] == 0));
            for (int b = 0; b < result.Profile.Bands; b++)
                Filter(TenMap.Peq(i, b), typeof(Peq), i, b, 5);
        }
        for (int output = 0; output < result.Profile.Outputs; output++)
        {
            for (int input = 0; input < result.Profile.Inputs; input++)
                result.Add(new Route(input, output, 0, words[TenMap.Route(input, output)] != 0));
            result.Add(new Delay(output, words[TenMap.Delay(output)] * 1000d / result.Profile.SampleRate));
            result.Add(new Polarity(output, words[TenMap.Polarity(output)] == 0xFF800000));
            Filter(TenMap.Crossover(output, true), typeof(Crossover), output, 0, 20);
            Filter(TenMap.Crossover(output, false), typeof(Crossover), output, 1, 20);
        }
        return result;
    }
}
