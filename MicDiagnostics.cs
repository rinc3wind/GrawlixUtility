using System.IO;

namespace GrawlixUtility;

internal static class MicDiagnostics
{
    // Manual snapshots contain no audio, device names, permanent IDs or application names.
    internal static string Describe(IEnumerable<AudioDeviceNames.IInput> devices, string? multimedia, string? communications)
    {
        var lines = devices.Select(device =>
        {
            bool primary = string.Equals(device.Id, multimedia, StringComparison.OrdinalIgnoreCase);
            bool calls = string.Equals(device.Id, communications, StringComparison.OrdinalIgnoreCase);
            var role = (primary, calls) switch
            {
                (true, true) => "multimedia+communications",
                (true, false) => "multimedia",
                (false, true) => "communications",
                _ => "no longer default or role unknown"
            };
            return $"{role} muted={device.Muted} level={device.Level?.ToString("P0") ?? "unknown"}";
        });
        return string.Join(", ", lines.DefaultIfEmpty("no input"));
    }

    internal static bool Write(string warning)
    {
        try
        {
            var directory = Directory.CreateDirectory(Path.Combine(SettingsStore.Local, "GrawlixUtility"));
            var path = Path.Combine(directory.FullName, "microphone.log");
            if (File.Exists(path) && new FileInfo(path).Length >= 65536)
                File.Move(path, path + ".previous", true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {warning}{Environment.NewLine}");
            return true;
        }
        catch (Exception ex) { Diagnostics.Log(ex); return false; }
    }
}
