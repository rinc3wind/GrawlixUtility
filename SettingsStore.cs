using System.IO;
using System.Security.Cryptography;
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
    private byte[]? _primaryHash;
    public string? Warning { get; private set; }

    private AppSettings Read(string path, bool importing = false)
    {
        using var input = File.OpenRead(path);
        if (importing && input.Length > MaxBackupSize) throw BackupTooLarge();
        var bytes = new byte[checked((int)input.Length)];
        input.ReadExactly(bytes);
        // Record even a damaged primary so recovery cannot overwrite a later repair.
        if (!importing && path == _path) _primaryHash = SHA256.HashData(bytes);
        using var document = ParseSettings(bytes);
        if (importing && (document.RootElement.ValueKind != JsonValueKind.Object ||
            !document.RootElement.TryGetProperty(nameof(AppSettings.Profiles), out var profiles) ||
            profiles.ValueKind != JsonValueKind.Array || profiles.EnumerateArray().Any(profile =>
                profile.ValueKind != JsonValueKind.Object || !profile.TryGetProperty(nameof(Profile.Name), out _) ||
                !profile.TryGetProperty(nameof(Profile.Applications), out _))))
            throw new InvalidDataException(Ui.Text("This file is not a Grawlix backup.", "Tento súbor nie je zálohou aplikácie Grawlix."));
        var data = document.Deserialize<AppSettings>(Options);
        if (data is null || !document.RootElement.TryGetProperty(nameof(AppSettings.Profiles), out _) ||
            data.Profiles.Count == 0 || data.Profiles.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name) ||
                p.Applications.Any(a => a is null || string.IsNullOrWhiteSpace(a.Path) || a.Windows.Any(w => w is null)) ||
                p.Applications.Select(a => Path.GetFullPath(a.Path)).Distinct(StringComparer.OrdinalIgnoreCase).Count() != p.Applications.Count) ||
            data.WebApps.Any(w => w is null || string.IsNullOrWhiteSpace(w.Url)) ||
            data.Expander.Snippets.Any(s => s is null || s.Key is null || s.Text is null))
            throw new InvalidDataException(Ui.Text("Invalid profile data.", "Neplatné údaje profilu."));
        return data;
    }

    private const int MaxBackupSize = 32 * 1024 * 1024;
    private static InvalidDataException BackupTooLarge() => new(Ui.Text(
        "The backup exceeds 32 MiB.", "Záloha je väčšia ako 32 MiB."));

    internal AppSettings ReadImport(string path)
    {
        var data = Read(path, importing: true);
        var folders = data.Expander.Folders.ToHashSet(StringComparer.Ordinal);
        if (data.Profiles.Select(p => p.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Profiles.Count ||
            data.Profiles.SelectMany(p => p.Applications).Any(a => !MainWindow.IsSupportedApplication(a.Path)) ||
            data.WebApps.Any(w => !WebAppEntry.IsWebAddress(w.Url)) ||
            (data.ChromePath.Length > 0 && (!Path.IsPathFullyQualified(data.ChromePath) ||
                !data.ChromePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) ||
            data.Expander.Folders.Distinct(StringComparer.OrdinalIgnoreCase).Count() != data.Expander.Folders.Count ||
            folders.Any(string.IsNullOrWhiteSpace) ||
            data.Expander.Snippets.Any(s => s.Folder.Length > 0 && !folders.Contains(s.Folder)))
            throw new InvalidDataException(Ui.Text("Invalid Grawlix backup.", "Neplatná záloha aplikácie Grawlix."));

        _ = new ExpansionRules(data.Expander);
        _ = HotkeyChord.Bindings(data.Hotkeys, data.Expander);
        // A backup must never silently start collecting the recipient's clipboard.
        data.ClipboardHistory = data.ClipboardHistory with { Enabled = false };
        data.SelectedProfile = data.Profiles.FirstOrDefault(p => p.Name == data.SelectedProfile)?.Name ?? data.Profiles[0].Name;
        // A scheduled task must always point to this installation.
        data.ScheduledStartupPath = data.StartAutomaticallyOnWindowsBoot && data.ScheduledStartupPath != null
            ? Environment.ProcessPath ?? throw new InvalidOperationException() : null;
        return data;
    }

    internal void Export(string path, AppSettings settings)
    {
        var full = Path.GetFullPath(path);
        if (full.Equals(Path.GetFullPath(_path), StringComparison.OrdinalIgnoreCase) ||
            full.Equals(Path.GetFullPath(_path + ".bak"), StringComparison.OrdinalIgnoreCase))
            throw new IOException(Ui.Text("Choose a different file from the active settings and recovery backup.",
                "Vyberte iný súbor ako aktívne nastavenia a zálohu na obnovenie."));
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
        if (bytes.Length > MaxBackupSize) throw BackupTooLarge();
        WriteAtomic(full, bytes, null);
    }

    internal string? InstallImport(AppSettings current, AppSettings imported)
    {
        Directory.CreateDirectory(directory);
        string? backup = null;
        if (!SavingBlocked)
        {
            backup = Path.Combine(directory, $"before-import-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.json");
            Export(backup, current);
        }
        SaveCore(imported, preserveDamaged: SavingBlocked || _recovering);
        return backup;
    }

    private static JsonDocument ParseSettings(byte[] bytes)
    {
        // Current files are UTF-8. Preserve BOM detection for legacy exports.
        if (bytes.Length == 0 || bytes[0] is not (0xEF or 0xFE or 0xFF or 0))
            return JsonDocument.Parse(bytes.AsMemory());
        using var reader = new StreamReader(new MemoryStream(bytes));
        return JsonDocument.Parse(reader.ReadToEnd());
    }

    public AppSettings Load(string? legacy = null)
    {
        SavingBlocked = false;
        Warning = null;
        _recovering = false;
        _primaryHash = null;
        try
        {
            if (File.Exists(_path)) return Read(_path);
            if (File.Exists(_path + ".bak")) return Recover();
            if (File.Exists(legacy))
            {
                var migrated = Read(legacy);
                try { Save(migrated); }
                catch (Exception ex) { Diagnostics.Log(ex); Warning = Ui.Text("Could not save migrated settings.", "Prenesené nastavenia sa nepodarilo uložiť."); }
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
                Warning = (Ui.Slovak ? $"Nastavenia sa nedajú načítať. Ukladanie je vypnuté na ochranu údajov. Skontrolujte súbor {_path} a jeho zálohu." : $"Settings unreadable. Saving disabled to preserve data. Check {_path} and its backup.");
                return new();
            }
        }
    }

    private AppSettings Recover()
    {
        var data = Read(_path + ".bak");
        _recovering = true;
        Warning = Ui.Text("Loaded profiles from backup. The damaged file will be preserved on save.", "Profily sa načítali zo zálohy. Pri ukladaní sa zachová poškodený súbor.");
        return data;
    }

    public void Save(AppSettings settings)
    {
        if (SavingBlocked) throw new InvalidOperationException(Warning);
        SaveCore(settings, _recovering);
    }

    private void SaveCore(AppSettings settings, bool preserveDamaged)
    {
        Directory.CreateDirectory(directory);
        var json = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
        var nextHash = SHA256.HashData(json);
        var exists = File.Exists(_path);
        byte[]? currentHash = null;
        if (exists)
        {
            using var input = File.OpenRead(_path);
            currentHash = SHA256.HashData(input);
        }
        if (!preserveDamaged && nextHash.AsSpan().SequenceEqual(currentHash))
        {
            _primaryHash = nextHash;
            return;
        }
        if (!currentHash.AsSpan().SequenceEqual(_primaryHash))
            throw new IOException(Ui.Text("Settings changed on disk. Restart Grawlix to load the latest version.",
                "Nastavenia na disku sa zmenili. Reštartujte Grawlix a načítajte najnovšiu verziu."));
        var backup = preserveDamaged ? _path + ".damaged-" + Guid.NewGuid().ToString("N") : _path + ".bak";
        WriteAtomic(_path, json, exists ? backup : null, overwrite: false);
        _primaryHash = nextHash;
        _recovering = false;
    }

    private static void WriteAtomic(string path, byte[] json, string? backup, bool overwrite = true)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(json);
                stream.Flush(true);
            }
            if (backup != null) File.Replace(temp, path, backup);
            else File.Move(temp, path, overwrite);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) { Diagnostics.Log(ex); }
        }
    }
}
