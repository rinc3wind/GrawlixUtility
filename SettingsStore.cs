using System.IO;
using System.Text.Json;

namespace GrawlixUtility;

internal static class Diagnostics
{
    public static void Log(Exception error, [System.Runtime.CompilerServices.CallerMemberName] string caller = "")
        => System.Diagnostics.Trace.TraceWarning("{0}: {1} (0x{2:X})", caller, error.GetType().Name, error.HResult);
}

internal sealed class SettingsStore(string directory)
{
    internal static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private readonly string _path = Path.Combine(directory, "profiles.json");
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, RespectNullableAnnotations = true };
    public bool SavingBlocked { get; private set; }
    private bool _recovering;
    public string? Warning { get; private set; }

    private static AppSettings Read(string path)
    {
        var json = File.ReadAllText(path);
        using var document = JsonDocument.Parse(json);
        var data = document.Deserialize<AppSettings>(Options);
        if (data is null || !document.RootElement.TryGetProperty(nameof(AppSettings.Profiles), out _) ||
            data.Profiles.Count == 0 || data.Profiles.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name) ||
                p.Applications.Any(a => a is null || string.IsNullOrWhiteSpace(a.Path) || a.Windows.Any(w => w is null)) ||
                p.Applications.Select(a => Path.GetFullPath(a.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != p.Applications.Count) ||
            data.WebApps.Any(w => w is null || string.IsNullOrWhiteSpace(w.Url)))
            throw new InvalidDataException("Invalid profile data.");
        return data;
    }

    public AppSettings Load(string? legacy = null)
    {
        try
        {
            if (File.Exists(_path)) return Read(_path);
            if (File.Exists(_path + ".bak")) return Recover();
            if (File.Exists(legacy))
            {
                var migrated = Read(legacy);
                try { Save(migrated); }
                catch (Exception ex) { Diagnostics.Log(ex); Warning = "Could not save migrated settings."; }
                return migrated;
            }
            return new();
        }
        catch (Exception ex)
        {
            Diagnostics.Log(ex);
            try { return Recover(); }
            catch (Exception backupError)
            {
                Diagnostics.Log(backupError);
                SavingBlocked = true;
                Warning = $"Settings unreadable. Saving disabled to preserve data. Check {_path} and its backup.";
                return new();
            }
        }
    }

    private AppSettings Recover()
    {
        var data = Read(_path + ".bak");
        _recovering = true;
        Warning = "Loaded profiles from backup. The damaged file will be preserved on save.";
        return data;
    }

    public void Save(AppSettings settings)
    {
        if (SavingBlocked) throw new InvalidOperationException(Warning);
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.Serialize(settings, Options);
        if (!_recovering && File.Exists(_path) && File.ReadAllText(_path) == json) return;
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(System.Text.Encoding.UTF8.GetBytes(json));
                stream.Flush(true);
            }
            if (File.Exists(_path))
                File.Replace(temp, _path, _recovering ? _path + ".damaged-" + Guid.NewGuid().ToString("N") : _path + ".bak");
            else File.Move(temp, _path);
            _recovering = false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) { Diagnostics.Log(ex); }
        }
    }
}
