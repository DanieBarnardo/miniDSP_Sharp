namespace MiniDSPSharp.Core;

public sealed class PresetStore(string? directory = null)
{
    private readonly string root = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniDSPSharp", "Presets");

    public string[] Devices() => !Directory.Exists(root) ? [] : Directory.EnumerateDirectories(root)
        .Select(Path.GetFileName).OfType<string>().Where(Valid).Order().ToArray();

    public static DspProfile ProfileFor(string device) =>
        device.StartsWith("10x10HD-", StringComparison.Ordinal) ? DspProfile.Ten : DspProfile.Two;

    public static string DeviceKey(DspProfile profile, string serial) =>
        profile.IsTen ? "10x10HD-" + serial : serial;

    private static bool Valid(string device) => ValidSerial(ProfileFor(device).IsTen ? device["10x10HD-".Length..] : device);
    private static bool ValidSerial(string device) => device == "Demo" ||
        ushort.TryParse(device, out var id) && id is > 0 and < ushort.MaxValue && device == id.ToString();

    private string FileName(string device, byte slot)
    {
        if (!Valid(device) || slot > 3) throw new ArgumentException("Choose a device and Config 1-4.");
        return Path.Combine(root, device, $"Config{slot+1}.xml");
    }

    public DspConfiguration? Load(string device, byte slot)
    {
        try
        {
            using var input = File.OpenRead(FileName(device, slot));
            var config = DspConfiguration.FromXml(input);
            CheckProfile(device, config);
            config.ValidatePreset();
            return config;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }

    private static void CheckProfile(string device, DspConfiguration config)
    {
        if (ProfileFor(device) != config.Profile)
            throw new InvalidDataException($"Preset profile does not match {device}.");
    }

    public void Save(string device, byte slot, DspConfiguration config)
    {
        CheckProfile(device, config);
        string path = FileName(device, slot);
        var backups = Directory.CreateDirectory(Path.Combine(root, device, "Backups"));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                config.WriteXml(stream, local: true);
                stream.Flush(true);
            }
            if (File.Exists(path))
            {
                string backup = Path.Combine(backups.FullName, $"Config{slot+1}-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.xml");
                File.Replace(temp, path, backup);
            }
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }
}
