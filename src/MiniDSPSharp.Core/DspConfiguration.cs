using System.Collections.Immutable;
using System.Collections.Concurrent;
using MiniDSPSharp.Protocol;
using static MiniDSPSharp.Core.DspSetting;

namespace MiniDSPSharp.Core;

public sealed partial class DspConfiguration
{
    public DspProfile Profile { get; }
    public DspConfiguration() : this(DspProfile.Two) { }
    public DspConfiguration(DspProfile profile) => Profile = profile ?? throw new ArgumentNullException(nameof(profile));

    private readonly ConcurrentDictionary<(Type, int, int), DspSetting> settings = [];
    private readonly ConcurrentDictionary<(Type, int, int), float[]> coefficients = [];
    public int Count => settings.Count;
    public int RawCount => coefficients.Count;
    public DspSetting? Find(Type type, int index, int slot = 0) => settings.GetValueOrDefault((type, index, slot));
    public float[]? Raw(Type type, int index, int slot) => coefficients.GetValueOrDefault((type, index, slot));

    internal void Invalidate(DspSetting setting)
    {
        var key = (setting.GetType(), setting.Index, setting.Slot);
        settings.TryRemove(key, out _);
        coefficients.TryRemove(key, out _);
    }

    private void Add(DspSetting setting)
    {
        // Validate both imported and received parameters against the editable profile.
        try { _ = Profile.Commands(setting); }
        catch (ArgumentException) { return; }
        settings[(setting.GetType(), setting.Index, setting.Slot)] = setting;
    }

    internal static async Task<DspConfiguration> ReadAsync(MiniDspClient client, Action<int> progress, CancellationToken token)
    {
        var result = new DspConfiguration();
        async Task<float[]> Read(int first, int length)
        {
            var words = new float[length];
            for (int offset = 0; offset < length; offset += Command.ReadFloats.MaxCount)
            {
                token.ThrowIfCancellationRequested();
                int count = Math.Min(Command.ReadFloats.MaxCount, length - offset);
                var reply = (Response.FloatData)await client.SendAsync(
                    new Command.ReadFloats((ushort)(first + offset), (byte)count), token);
                reply.Values.CopyTo(words.AsMemory(offset));
            }
            return words;
        }

        // 0x14 is the Rust client's float dump command. Some firmware exposes only meters.
        // Reject zero-filled and unrelated replies before interpreting any apparent gain values.
        var gates = await Read(0, 14);
        static int Bits(float word) => BitConverter.SingleToInt32Bits(word);
        if (gates.Any(v => Bits(v) is not (1 or 2)))
            throw new InvalidDataException("This firmware did not expose valid DSP registers.");
        var data = await Read(14, 54);
        int Int(int address) => Bits(data[address - 14]);
        float Db(int address) => data[address - 14];
        for (int i = 0; i < 6; i++)
        {
            result.Add(new Mute(i, Bits(gates[i]) == 1));
            result.Add(new Gain(i, Db(26 + i)));
        }
        for (int i = 0; i < 8; i++)
            result.Add(new Route(i / 4, i % 4, Db(32 + i), Bits(gates[6 + i]) == 2));
        for (int i = 0; i < 4; i++)
        {
            if (Int(18 + i) is 2 or 3) result.Add(new Delay(i, Int(64 + i) / 96d));
            int a = 40 + 6 * i;
            if (Int(22 + i) is 2 or 3)
                result.Add(new Compressor(i, Db(a), Db(a + 2), Db(a + 4), Db(a + 5), Int(22 + i) == 2));
        }
        progress(10);
        try
        {
            var polarity = await Read(80, 4);
            for (int i = 0; i < 4; i++)
                if (Bits(polarity[i]) is 0 or 1) result.Add(new Polarity(i, Bits(polarity[i]) == 1));

            int[] counts = new int[4];
            for (int i = 0; i < 4; i++)
                counts[i] = Bits((await Read(84 + i * 2049, 1))[0]);
            if (counts.All(n => n is >= 6 and <= 2048) && counts.Sum() <= 4096)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (Int(14 + i) is 2 or 3)
                    {
                        var taps = await Read(85 + 2049 * i, counts[i]);
                        if (taps.All(float.IsFinite))
                            result.Add(new Fir(i, taps.ToImmutableArray(), Int(14 + i) == 2));
                    }
                    progress(15 + 15 * (i + 1));
                }
            }

            // The wire data has coefficients but no reliable design or bypass metadata.
            var filters = await Read(8280, 460);
            void Filter(int address, DspSetting fallback, int length)
            {
                var values = filters.AsSpan(address - 8280, length);
                if (client.Simulator?.Filter(address) is { } simulated) result.Add(simulated);
                else if (client.Simulator != null && values[0] == 1 && values[1] == 0)
                    result.Add(fallback);
                else if (values.ContainsAnyExcept(0f) && values.ToArray().All(float.IsFinite))
                    result.coefficients[(fallback.GetType(), fallback.Index, fallback.Slot)] = values.ToArray();
            }
            for (int c = 0; c < 6; c++)
                for (int b = 0; b < 10; b++)
                    Filter(8325 + 50 * c - 5 * b, new Peq(c, b, EqShape.Peak, 1000, 0, 0.7071f, false), 5);
            for (int o = 0; o < 4; o++)
                for (int g = 0; g < 2; g++)
                    Filter(8580 + 40 * o + 20 * g, new Crossover(o, g == 1, 80, Slope.LinkwitzRiley24, false), 20);
        }
        catch (Exception e) when (e is InvalidDataException or TimeoutException or NotSupportedException)
        {
            // Higher ranges may be unavailable. Keep only individually validated, complete blocks.
        }
        progress(95);
        return result;
    }
}
