using System.Globalization;
using System.Xml;

namespace MiniDSPSharp.Core;

/// <summary>Read-only lookup of device-specific legacy miniDSP 2x4 HD plug-in XML files.</summary>
public sealed class PluginPresetStore
{
    private readonly string[] folders;

    public PluginPresetStore(IEnumerable<string>? documentsFolders = null)
    {
        folders = (documentsFolders ?? DocumentsFolders())
            .Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathFullyQualified(p))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Select(p => Path.Combine(p, "miniDSP", "MiniDSP-2x4-HD", "setting")).ToArray();
    }

    private static IEnumerable<string> DocumentsFolders()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (string name in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } root)
                yield return Path.Combine(root, "Documents");
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(home, "OneDrive", "Documents");
        yield return Path.Combine(home, "Documents");
    }

    internal Task<DspConfiguration?> FindAsync(ushort serial, byte preset, uint stamp, CancellationToken token) =>
        Task.Run(() =>
        {
            if (serial is 0 or ushort.MaxValue || preset > 3 || stamp is 0 or uint.MaxValue) return null;
            foreach (string folder in folders)
            {
                token.ThrowIfCancellationRequested();
                // The parent settingN.xml files can be unrelated offline edits, even when newer.
                var path = Path.Combine(folder, serial.ToString(CultureInfo.InvariantCulture), $"setting{preset + 1}.xml");
                try
                {
                    using var stream = File.OpenRead(path);
                    var config = DspConfiguration.FromXml(stream);
                    if (config.Profile == DspProfile.Two && config.PluginTimestamp == stamp) return config;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException or
                    InvalidDataException or FormatException or OverflowException or ArgumentException or NotSupportedException)
                {
                    // Missing, inaccessible or incomplete files are never treated as device settings.
                }
            }
            return null;
        }, token);
}
