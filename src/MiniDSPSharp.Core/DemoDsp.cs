using System.Buffers.Binary;
using System.Numerics;

namespace MiniDSPSharp.Core;

// One DSP bank per demo preset. Consume the actual command payloads, including FIR chunks.
internal sealed class DemoDsp : IDemoDsp
{
    private readonly int[] integers = new int[6232];
    private readonly float[] gains = new float[64];
    private readonly Dictionary<int, Biquad> filters = [];
    private readonly HashSet<int> bypassed = [];
    private readonly float[][] taps = new float[4][];
    private readonly Dictionary<int, DspSetting> parameters = [];

    // Filter design parameters are not uniquely recoverable from five coefficients.
    // Keep them on the simulated device, separately from the UI's session history.
    public void Remember(DspSetting setting)
    {
        if (setting is DspSetting.Peq p)
            parameters[8325 + 50 * p.Index - 5 * p.Slot] = p;
        if (setting is DspSetting.Crossover c)
            parameters[8580 + 40 * c.Index + (c.HighPass ? 20 : 0)] = c;
    }

    public DspSetting? Filter(int address)
    {
        bool active = filters.ContainsKey(address) && !bypassed.Contains(address);
        return parameters.GetValueOrDefault(address) switch
        {
            DspSetting.Peq p => p with { Enabled = active },
            DspSetting.Crossover c => c with { Enabled = active },
            _ => null
        };
    }

    public byte[] ReadRegisters(int address, int count)
    {
        byte[] data = new byte[3 + count * 4];
        data[0] = 0x14;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(1), (ushort)address);
        for (int i = 0; i < count; i++)
        {
            int a = address + i;
            var dst = data.AsSpan(3 + i * 4);
            if (a >= 8280 && a < 8740)
            {
                int start = a - a % 5;
                BinaryPrimitives.WriteSingleLittleEndian(dst, filters.GetValueOrDefault(start, Biquad.Identity).Coefficients[a % 5]);
            }
            else if (a >= 84 && a < 8280 && (a - 84) % 2049 != 0)
            {
                int output = (a - 84) / 2049, tap = (a - 84) % 2049 - 1;
                BinaryPrimitives.WriteSingleLittleEndian(dst, taps[output].ElementAtOrDefault(tap));
            }
            else if (a is >= 26 and < 64) BinaryPrimitives.WriteSingleLittleEndian(dst, gains[a]);
            else if (a < integers.Length) BinaryPrimitives.WriteInt32LittleEndian(dst, integers[a]);
            else throw new InvalidDataException("Invalid DSP address.");
        }
        return data;
    }
    private readonly List<float> upload = [];
    private int target = -1;
    private readonly double[] reduction = new double[4];
    private double lastTime;

    public DemoDsp()
    {
        Array.Fill(integers, 2, 0, 6);
        Array.Fill(integers, 1, 6, 8);
        Array.Fill(integers, 3, 14, 12);
        for (int i = 0; i < 4; i++)
        {
            taps[i] = [1, 0, 0, 0, 0, 0];
            gains[40 + 6 * i] = -20;
            gains[42 + 6 * i] = 2;
            gains[44 + 6 * i] = 10;
            gains[45 + 6 * i] = 100;
            integers[6 + (i % 2) * 4 + i] = 2;
            integers[84 + 2049 * i] = 6;
        }
    }

    public byte[] Write(ReadOnlySpan<byte> payload)
    {
        int address = payload.Length >= 4 ? BinaryPrimitives.ReadUInt16BigEndian(payload[2..]) : -1;
        switch (payload)
        {
            case [0x13, 0x80, _, _, _, _, _, _] when address < integers.Length:
                if (address is >= 26 and < 64)
                    gains[address] = BinaryPrimitives.ReadSingleLittleEndian(payload[4..]);
                else
                    integers[address] = BinaryPrimitives.ReadUInt16LittleEndian(payload[4..]);
                break;
            case [0x19, var flag, _, _]:
                if (flag == 0) bypassed.Remove(address);
                else bypassed.Add(address);
                break;
            case [0x30, ..] when payload.Length == 26:
                var c = payload[6..];
                parameters.Remove(address < 8580 ? address : address - (address - 8580) % 20);
                filters[address] = new(Read(c), Read(c[4..]), Read(c[8..]), Read(c[12..]), Read(c[16..]));
                break;
            case [0x39, var output] when output < 4:
                target = output;
                upload.Clear();
                int available = 4096;
                for (int i = 0; i < 4; i++)
                    if (i != target) available -= integers[84 + 2049 * i];
                available = Math.Clamp(available, 0, 2048);
                return [0x39, (byte)(available >> 8), (byte)available];
            case [0x3A, var output, ..] when output == target && payload.Length % 4 == 2:
                for (int i = 2; i < payload.Length; i += 4) upload.Add(Read(payload[i..]));
                break;
            case [0x3B] when target >= 0:
                if (upload.Count == integers[84 + target * 2049]) taps[target] = upload.ToArray();
                target = -1;
                break;
            default: throw new InvalidDataException("Invalid simulated DSP command.");
        }
        return [];
    }

    private static float Read(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadSingleLittleEndian(data);
    private static double Linear(double db) => Math.Pow(10, db / 20);
    private static double Db(double amplitude) => 20 * Math.Log10(Math.Max(1e-6, amplitude));

    private Complex Channel(int channel, Complex z)
    {
        if (integers[channel] != 2) return 0;
        Complex gain = Linear(gains[26 + channel]);
        for (int j = 0; j < 10; j++)
        {
            int address = 8280 + channel * 50 + 5 * j;
            if (!bypassed.Contains(address) && filters.TryGetValue(address, out var eq))
                gain *= eq.Response(z);
        }
        return gain;
    }

    private Complex Output(int output, Complex z)
    {
        Complex result = Channel(output + 2, z) * Complex.Pow(z, integers[64 + output]);
        if (integers[80 + output] == 1) result = -result;
        for (int group = 0; group < 2; group++)
        {
            int start = 8580 + 40 * output + 20 * group;
            if (bypassed.Contains(start)) continue;
            for (int j = 0; j < 4; j++)
                if (filters.TryGetValue(start + 5 * j, out var stage)) result *= stage.Response(z);
        }
        if (integers[14 + output] == 2)
        {
            Complex fir = 0;
            for (int j = taps[output].Length - 1; j >= 0; j--) fir = fir * z + taps[output][j];
            result *= fir;
        }
        return result;
    }

    // Evaluate a synthetic multitone signal at the current phase. No audio is captured or played.
    public byte[] Meters(double t, byte source, byte attenuation, bool muted)
    {
        ReadOnlySpan<double> frequencies = [20, 32, 50, 63, 80, 100, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];
        Span<double> power = stackalloc double[6];
        Span<Complex> inputs = stackalloc Complex[2];
        Span<double> samples = stackalloc double[4];
        power.Clear();
        samples.Clear();
        foreach (double hz in frequencies)
        {
            var z = Biquad.UnitDelay(hz);
            for (int i = 0; i < 2; i++)
            {
                double db = -21 + 7 * Math.Sin((2 + source * 0.5) * t + i) + 3 * Math.Cos(8 * t + i);
                inputs[i] = Complex.FromPolarCoordinates(Linear(db), 2 * Math.PI * hz * t + i) * Channel(i, z);
                power[i] += inputs[i].Magnitude * inputs[i].Magnitude;
            }
            for (int o = 0; o < 4; o++)
            {
                Complex mix = 0;
                for (int i = 0; i < 2; i++)
                {
                    int pos = 4 * i + o;
                    if (integers[6 + pos] == 2) mix += inputs[i] * Linear(gains[32 + pos]);
                }
                var signal = mix * Output(o, z);
                power[o + 2] += signal.Magnitude * signal.Magnitude;
                samples[o] += signal.Real;
            }
        }
        var data = new byte[43];
        data[0] = 0x14;
        data[2] = 68;
        for (int i = 0; i < 6; i++)
        {
            double db = Db(Math.Sqrt(power[i] / frequencies.Length));
            if (i >= 2)
            {
                int o = i - 2, address = 40 + 6 * o;
                double targetDb = integers[22 + o] == 2
                    ? Math.Max(0, db - gains[address]) * (1 - 1 / Math.Max(1, gains[address + 2])) : 0;
                double ms = gains[address + (targetDb > reduction[o] ? 4 : 5)];
                reduction[o] = ms <= 0 || integers[22 + o] != 2 ? 0 :
                    targetDb + (reduction[o] - targetDb) * Math.Exp(-1000 * (t - lastTime) / ms);
                db = muted ? -120 : db - attenuation * 0.5 - reduction[o];
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(11 + 4 * o), (float)-reduction[o]);
                LastSamples[o] = muted ? 0 : samples[o] * Linear(-attenuation * 0.5 - reduction[o]) / frequencies.Length;
            }
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(3 + 4 * (i < 2 ? i : i + 4)), (float)Math.Clamp(db, -120, 0));
        }
        lastTime = t;
        return data;
    }

    public double[] LastSamples { get; } = new double[4];
}
