using System.IO;
using GrawlixUtility;
using static GrawlixUtility.WindowManager;
using Role = GrawlixUtility.AudioDeviceNames.AudioDeviceRole;

if (args.Contains("--color-picker"))
{
    bool passed = false;
    var thread = new Thread(() => passed = ColorPickerCheck.Run());
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    Check(passed, "Screen color selection and Escape cancellation");
    return;
}

if (args.Contains("--quick-editor"))
{
    var editorThread = new Thread(() =>
    {
        var test = new QuickInsertEditorCheck();
        test.Run();
        Environment.ExitCode = test.Passed ? 0 : 1;
    });
    editorThread.SetApartmentState(ApartmentState.STA);
    editorThread.Start();
    editorThread.Join();
    return;
}

static void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine($"PASS {description}");
}

var languageTest = new Thread(() =>
{
    var app = new App();
    app.InitializeComponent();
    Ui.Apply(false);
    var label = new System.Windows.Controls.TextBlock();
    var window = new System.Windows.Window { Content = label };
    label.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty, "UiSettings");
    Check(label.Text == "Settings", "English settings label");
    Ui.Apply(true);
    Check(label.Text == "Nastavenia", "Existing control switches to Slovak");
    Ui.Apply(false);
    Check(label.Text == "Settings", "Existing control switches back to English");
    var rowTemplate = (System.Windows.DataTemplate)app.Resources["HotkeyRowTemplate"];
    var keyGrid = (System.Windows.Controls.Grid)rowTemplate.LoadContent();
    var keyRow = new MainWindow.HotkeyRow(HotkeyAction.Speakers, "Ctrl + Scroll Lock", true);
    keyGrid.DataContext = keyRow;
    window.Content = keyGrid;
    keyGrid.Measure(new System.Windows.Size(580, 80));
    keyGrid.Arrange(new System.Windows.Rect(0, 0, 580, 80));
    keyGrid.UpdateLayout();
    var modBox = (System.Windows.Controls.ComboBox)keyGrid.Children[1];
    var keyBox = (System.Windows.Controls.ComboBox)keyGrid.Children[2];
    Check((string)modBox.SelectedItem == "Ctrl" && (string)keyBox.SelectedItem == "Scroll Lock",
        "Hotkey editor displays existing binding");
    modBox.SelectedItem = "Ctrl + Shift";
    keyBox.SelectedItem = "M";
    ((System.Windows.Controls.CheckBox)keyGrid.Children[0]).IsChecked = false;
    Check(keyRow.Shortcut == "Ctrl + Shift + M" && !keyRow.Enabled, "Hotkey editor updates assigned key and toggle");
    var picker = new QuickInsertWindow([new(new Snippet("email", "Example"), "%email", "Example")], default);
    Check(picker.Results.SelectedIndex == 0, "Picker selects the first shortcut");
    picker.Query.Text = "unknown";
    Check(picker.Results.Items.Count == 0 && picker.Empty.Visibility == System.Windows.Visibility.Visible, "Empty search feedback");
    picker.Query.Text = "example";
    Check(picker.Results.SelectedIndex == 0, "Searching replacement text restores selection");
    Ui.Apply(true);
    Check(picker.Title == "Rýchle vkladanie", "Picker follows the selected language");
    Ui.Apply(false);
    if (args.Contains("--quick-insert"))
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
        using (new ClipboardListener(handle, "", _ => throw new Exception("Unexpected clipboard read"))) { }
        using (new ClipboardListener(handle, "", _ => throw new Exception("Unexpected clipboard read")))
            Check(true, "Clipboard listener registers again after disposal");
        var testChord = HotkeyChord.Parse("Ctrl + Alt + Shift + F10");
        var otherHandle = new System.Windows.Interop.WindowInteropHelper(picker).EnsureHandle();
        using var collision = new HotkeyManager(otherHandle, _ => { });
        HotkeyAction? received = null;
        using (var registration = new HotkeyManager(handle, action => received = action))
        {
            registration.Apply(new() { [testChord] = HotkeyAction.QuickInsert }, () => { });
            try
            {
                collision.Apply(new() { [testChord] = HotkeyAction.Speakers }, () => throw new Exception("Saved a conflicting shortcut"));
                throw new Exception("Duplicate global shortcut accepted");
            }
            catch (ArgumentException) { Check(true, "Report global hotkey conflict"); }
            registration.Apply(new() { [testChord] = HotkeyAction.Microphone }, () => { });
            HotkeyTestMessage.Dispatch(handle, testChord);
            Check(received == HotkeyAction.Microphone, "Window message dispatches the remapped action");
            Check(registration.IsActive(HotkeyAction.Microphone) && !registration.IsActive(HotkeyAction.QuickInsert),
                "Reuse an existing registration when changing its assigned action");
            try { registration.Apply([], () => throw new IOException("Synthetic failed save")); }
            catch (IOException) { Check(registration.IsActive(HotkeyAction.Microphone), "Keep shortcuts on failed save"); }
        }
        collision.Apply(new() { [testChord] = HotkeyAction.ShowWindow }, () => { });
        Check(collision.IsActive(HotkeyAction.ShowWindow), "Release and reacquire global shortcut");
    }
    picker.Close();
    var clips = new ClipboardHistory();
    var stamp = DateTime.UtcNow;
    var favorite = new Clip("Test favorite") { Pinned = true };
    clips.Add(favorite, stamp);
    clips.Add(new Clip("Test favorite"), stamp.AddSeconds(1));
    Check(clips.Items.Single() == favorite && favorite.Captured > stamp, "Duplicate clipboard text retains its pin");
    for (int i = 0; i < 110; i++) clips.Add(new Clip(i.ToString()), stamp);
    Check(clips.Items.Count == 100 && clips.Items.Last() == favorite && clips.Search("")[0] == favorite,
        "Clipboard limit keeps pinned items first in search");
    Check(!clips.Expire(stamp.AddHours(2), 0) && clips.Expire(stamp.AddHours(1), 60) &&
        clips.Items.Single() == favorite, "Clipboard expiry preserves pins and supports session mode");
    Check(!clips.Add(new Clip(new string('x', ClipboardHistory.MaxText + 1)), stamp), "Reject oversized clipboard text");
    var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(2, 2, 96, 96,
        System.Windows.Media.PixelFormats.Bgra32, null, new byte[16], 8);
    bitmap.Freeze();
    clips.Add(new Clip(bitmap), stamp);
    var paste = new QuickInsertWindow(clips, default);
    Check(paste.Results.Items.Count == 2 && clips.Items.First().Bytes == 16, "Clipboard picker includes bitmaps and text");
    paste.Query.Text = "FAVORITE";
    Check(paste.Results.Items.Count == 1 && paste.Results.SelectedItem == favorite, "Clipboard picker filters case independently");
    paste.Close();
    clips.Clear();
    Check(clips.Items.Count == 0, "Clear clipboard history includes pinned items");
    Check(ClipboardListener.ParseExclusions("Safe.exe, secret; Test.EXE").SetEquals(["safe", "SECRET", "test"]),
        "Clipboard exclusions accept process and executable names");
    if (args.Contains("--devices"))
    {
        foreach (var flow in new[] { AudioDeviceNames.DataFlow.Capture, AudioDeviceNames.DataFlow.Render })
        {
            var (devices, selected) = AudioDeviceNames.GetDevices(flow);
            var combo = new System.Windows.Controls.ComboBox
            {
                ItemTemplate = (System.Windows.DataTemplate)app.Resources["AudioDeviceTemplate"],
                SelectedValuePath = "Id", ItemsSource = devices, SelectedValue = selected
            };
            window.Content = combo;
            combo.Measure(new System.Windows.Size(260, 40));
            combo.Arrange(new System.Windows.Rect(0, 0, 260, 40));
            combo.UpdateLayout();
            Check(selected == null || combo.SelectedItem is AudioDeviceInfo device &&
                FindLabel(combo)?.Text == device.Name, $"{flow}: displayed default among {devices.Count} devices");
        }
    }
    window.Close();
    app.Shutdown();
});
static System.Windows.Controls.TextBlock? FindLabel(System.Windows.DependencyObject parent)
{
    if (parent is System.Windows.Controls.TextBlock text) return text;
    for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        if (FindLabel(System.Windows.Media.VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
    return null;
}
languageTest.SetApartmentState(ApartmentState.STA);
languageTest.Start();
languageTest.Join();

static (int Erase, string Text)? TypeShortcut(ExpansionRules rules, string keys)
{
    foreach (var key in keys)
        if (rules.Feed(key, new DateTime(2026, 12, 16, 8, 5, 0)) is { } result) return result;
    return null;
}

var expansion = new ExpansionOptions
{
    Enabled = true, Exclusions = "example.exe, Editor",
    Snippets = [new("email", "test@example.com"), new("sign", "Ďakujem\r\n{date} {time}")]
};
var rules = new ExpansionRules(expansion);
var quickOptions = new ExpansionOptions
{
    QuickInsertEnabled = true, Prefix = "::",
    Snippets = [new("email2", "Second", "Personal"), new("email", "First", "Office"), new("clock", "Now {time}\n{date}", "Tools")]
};
var rows = InsertResult.Create(quickOptions, ["clock", "email2"], new DateTime(2026, 12, 16, 8, 5, 0));
Check(!quickOptions.Enabled && rows[0].Item.Key == "clock" && rows[0].Preview == "Now 08:05 16.12.2026",
    "Quick Insert works independently and previews variables in recent order");
Check(InsertResult.Search(rows, "EMAIL").First().Item.Key == "email", "Exact name outranks recent prefix matches");
Check(InsertResult.Search(rows, "::eml").Count == 2, "Fuzzy search includes configured prefix");
Check(InsertResult.Search(rows, "offc first").Single().Item.Key == "email", "Search terms span folder and replacement");
Check(InsertResult.Search(rows, "08:05").Single().Item.Key == "clock", "Find resolved variable text");
Check(InsertResult.Search(rows, "xyz").Count == 0 && InsertResult.Search(rows, "  ").Count == 3, "Clear search returns all folders");
var leftScreen = new System.Drawing.Rectangle(-1920, 0, 1920, 1040);
var nearEdge = QuickInsertWindow.Position(leftScreen, new(-10, 980, 1, 15), 520, 356);
Check(nearEdge.X == -520 && nearEdge.Y + 356 < 980, "Position above caret and inside left-hand monitor");
Check(QuickInsertWindow.Position(leftScreen, new(-1400, 10, 1, 20), 520, 356).Y == 36, "Prefer below caret");
var oldSnippet = System.Text.Json.JsonSerializer.Deserialize<Snippet>("""{"Key":"old","Text":"Legacy"}""");
Check(oldSnippet?.Folder == "", "Legacy snippets are unfiled");
var grouped = expansion.ChangeFolder(null, "Work").ChangeFolder(null, "Private");
grouped.Snippets[1] = grouped.Snippets[1] with { Folder = "Work" };
Check(grouped.InFolder("Work").Single().Key == "sign" && grouped.InFolder("").Single().Key == "email" &&
    grouped.InFolder(null).Count() == 2, "Filter snippets by folder or show all");
var renamed = grouped.ChangeFolder("Work", "Office");
Check(renamed.InFolder("Office").Single().Key == "sign" && !renamed.Folders.Contains("Work"),
    "Rename folder with its shortcuts");
var removed = renamed.ChangeFolder("Office", null);
Check(removed.InFolder("").Count() == 2 && removed.Folders.Single() == "Private", "Delete folder without deleting snippets");
Check(TypeShortcut(new ExpansionRules(grouped), "%sign") != null, "Folder membership does not limit shortcut matching");
bool duplicateFolder = false;
try { grouped.ChangeFolder(null, "WORK"); } catch (ArgumentException) { duplicateFolder = true; }
Check(duplicateFolder, "Reject duplicate folder names");
if (args.Contains("--expander-smoke"))
{
    // No snippets in this smoke test, so no simulated keystrokes can be sent.
    using (var hook = new ExpansionHook(new ExpansionRules(new ExpansionOptions())))
        hook.UpdateRules(new ExpansionRules(new ExpansionOptions { Prefix = "::" }));
    Check(true, "Register, update and dispose Text Expander hooks");
}
Check(TypeShortcut(rules, "email %other") == null && !rules.Pending, "Ignore ordinary text and unknown shortcuts");
Check(TypeShortcut(rules, "%email") == (5, "test@example.com"), "Consume final letter and replace %email");
Check(TypeShortcut(rules, "%sign") == (4, "Ďakujem\r16.12.2026 08:05"), "Multiline Unicode snippet with date and time");
Check(rules.Excludes("EXAMPLE") && rules.Excludes("Editor.exe") && !rules.Excludes("Other"), "Process exclusions");
TypeShortcut(rules, "%em");
rules.Reset();
Check(TypeShortcut(rules, "ail") == null, "Focus reset cancels partial shortcut");
var overlap = expansion with { Prefix = "::", Snippets = [new("a", "short"), new("abc", "long")] };
var spaced = new ExpansionRules(overlap with { AfterSpace = true });
Check(TypeShortcut(spaced, "::abc") == null && TypeShortcut(spaced, " ") == (5, "long"), "Space mode and custom prefix");
Check(TypeShortcut(spaced, "::a ") == (3, "short"), "Shorter shortcut after Space");
foreach (var invalid in new[] { overlap, expansion with { Prefix = "" }, expansion with { Snippets = [new("a", "1"), new("a", "2")] } })
{
    bool rejected = false;
    try { _ = new ExpansionRules(invalid); } catch (ArgumentException) { rejected = true; }
    Check(rejected, "Reject ambiguous or invalid shortcut settings");
}
var strokes = ExpansionHook.BuildInput(5, "Ď🙂");
Check(strokes.Length == 16 && strokes[0].Data.Key.VirtualKey == 8 && strokes[10].Data.Key.ScanCode == 'Ď' &&
    strokes[15].Data.Key.Flags == 6, "Backspace pairs followed by UTF-16 input pairs");

var dir = Directory.CreateTempSubdirectory("GrawlixTests-");
try
{
    var store = new SettingsStore(dir.FullName);
    var file = Path.Combine(dir.FullName, "profiles.json");
    var data = store.Load();
    Check(!data.Expander.Enabled && data.Expander.Snippets.Count == 0, "Text Expander is opt-in");
    Check(!data.Expander.QuickInsertEnabled && data.Expander.QuickInsertHotkey == "Ctrl + Space", "Quick Insert opt-in default");
    data.Expander = grouped with { QuickInsertEnabled = true, QuickInsertHotkey = "Ctrl + Shift + Space" };
    data.Hotkeys = new HotkeyOptions { Microphone = "Ctrl + Shift + M", Speakers = "F8", BindShowWindow = true };
    Check(!data.UseSlovak, "English by default");
    Check(data.AutoHeadphones, "Headphone switching enabled by default");
    data.AutoHeadphones = false;
    data.UseSlovak = true;
    Check(data.ScheduledStartupPath is null, "Scheduled startup is opt-in");
    data.StartAutomaticallyOnWindowsBoot = true;
    data.ScheduledStartupPath = @"C:\Program Files\GrawlixUtility.exe";
    data.Profiles[0].Name = "Work";
    data.Profiles[0].Applications.Add(new() { Path = @"C:\Editor.exe", Windows = [new() { X = 45 }] });
    store.Save(data);
    var restoredOptions = store.Load().Expander;
    Check(restoredOptions.QuickInsertEnabled && restoredOptions.QuickInsertHotkey == "Ctrl + Shift + Space",
        "Quick Insert enablement and hotkey survive reload");
    Check(restoredOptions.Folders.SequenceEqual(grouped.Folders), "Empty and populated folders survive reload");
    Check(restoredOptions.Enabled && restoredOptions.Snippets.SequenceEqual(grouped.Snippets) &&
        restoredOptions.Exclusions == expansion.Exclusions, "Text Expander settings survive reload");
    Check(store.Load().UseSlovak, "Slovak preference survives reload");
    Check(!store.Load().AutoHeadphones, "Manual output preference survives reload");
    Check(store.Load().ScheduledStartupPath == data.ScheduledStartupPath, "Scheduled startup path survives reload");
    var portable = Path.Combine(dir.FullName, "export.json");
    var destination = dir.CreateSubdirectory("destination");
    var importer = new SettingsStore(destination.FullName);
    var original = importer.Load();
    original.Profiles[0].Name = "Original";
    importer.Save(original);
    data.SelectedProfile = "Work";
    data.WebApps.Add(new() { Url = "https://example.org/Case" });
    data.ClipboardHistory = new ClipboardOptions { Enabled = true, ExpiryMinutes = 15 };
    store.Export(portable, data);
    var imported = importer.ReadImport(portable);
    Check(!imported.ClipboardHistory.Enabled && imported.ClipboardHistory.ExpiryMinutes == 15,
        "Clipboard capture requires opt-in after import");
    Check(imported.ScheduledStartupPath == Environment.ProcessPath && imported.StartAutomaticallyOnWindowsBoot,
        "Imported startup task uses local executable");
    Check(importer.Load().Profiles.Single().Name == "Original", "Backup preview leaves live settings intact");
    var safetyCopy = importer.InstallImport(original, imported);
    Check(safetyCopy != null && importer.ReadImport(safetyCopy).Profiles.Single().Name == "Original",
        "Import preserves a separately restorable safety copy");
    var installed = new SettingsStore(destination.FullName).Load();
    Check(installed.Hotkeys == data.Hotkeys, "Custom hotkeys survive save, export and import");
    Check(installed.SelectedProfile == "Work" && installed.Profiles.Single().Applications.Single().Windows.Single().X == 45 &&
        installed.UseSlovak && !installed.AutoHeadphones && installed.WebApps.Single().Url == "https://example.org/Case",
        "Backup round trip restores preferences, links and layout coordinates");
    Check(installed.Expander.Snippets.SequenceEqual(data.Expander.Snippets) &&
        installed.Expander.Folders.SequenceEqual(data.Expander.Folders) && installed.Expander.QuickInsertEnabled,
        "Backup round trip restores shortcuts, folders and Quick Insert");
    try { store.Export(file, data); throw new Exception("Export replaced live file"); }
    catch (IOException) { Check(store.Load().WebApps.Count == 0, "Protect active settings from export"); }
    data.WebApps.Clear();
    var invalid = Path.Combine(dir.FullName, "invalid.json");
    File.WriteAllText(invalid, """{"Profiles":[{}]}""");
    try { importer.ReadImport(invalid); throw new Exception("Accepted incomplete profile"); }
    catch (InvalidDataException) { Check(true, "Reject incomplete backup"); }
    var conflicting = new AppSettings { Expander = new() { Snippets = [new("same", "a"), new("same", "b")] } };
    importer.Export(invalid, conflicting);
    try { importer.ReadImport(invalid); throw new Exception("Accepted duplicate shortcut"); }
    catch (ArgumentException) { Check(importer.Load().SelectedProfile == "Work", "Invalid shortcuts leave current backup destination unchanged"); }
    var damaged = dir.CreateSubdirectory("damaged");
    File.WriteAllText(Path.Combine(damaged.FullName, "profiles.json"), "invalid");
    var blockedImport = new SettingsStore(damaged.FullName);
    var fallbackData = blockedImport.Load();
    Check(blockedImport.SavingBlocked, "Damaged store starts in recovery mode");
    blockedImport.InstallImport(fallbackData, blockedImport.ReadImport(portable));
    Check(blockedImport.Load().SelectedProfile == "Work" && File.ReadAllText(damaged.GetFiles("*.damaged-*").Single().FullName) == "invalid",
        "Explicit import repairs a blocked store while retaining damaged data");
    var snapshot = data.Profiles[0].Snapshot();
    data.Profiles[0].Applications[0].Windows[0].X = 0;
    data.Profiles[0].Applications.Clear();
    Check(snapshot.Applications.Single().Windows.Single().X == 45, "Snapshot isolates edits during restore");
    store.Save(data);
    Check(new SettingsStore(dir.FullName).Load().Profiles[0].Applications.Count == 0, "Round trip");
    File.WriteAllText(file, "{");
    var recovery = new SettingsStore(dir.FullName);
    var restored = recovery.Load();
    Check(restored.Profiles[0].Applications.Single().Windows[0].X == 45, "Recover previous settings");
    recovery.Save(restored);
    Check(dir.GetFiles("*.damaged-*").Length == 1 && File.Exists(file + ".bak"), "Preserve damaged and backup files");
    File.WriteAllText(file, "{}");
    File.WriteAllText(file + ".bak", "null");
    var blocked = new SettingsStore(dir.FullName);
    var defaults = blocked.Load();
    try { blocked.Save(defaults); throw new Exception("Unsafe save"); }
    catch (InvalidOperationException) { Check(File.ReadAllText(file) == "{}", "Block destructive fallback"); }

    File.WriteAllText(file, """{"Profiles":[{"Name":"Repaired"}]}""");
    var repaired = blocked.Load();
    Check(!blocked.SavingBlocked && blocked.Warning == null && repaired.Profiles[0].Name == "Repaired",
        "Reload after repair clears read-only state");
    var other = new SettingsStore(dir.FullName);
    var external = other.Load();
    external.Profiles[0].Name = "External";
    other.Save(external);
    repaired.Profiles[0].Name = "Local";
    var savedBackup = File.ReadAllBytes(file + ".bak");
    try { blocked.Save(repaired); throw new Exception("Overwrote concurrent edit"); }
    catch (IOException)
    {
        Check(new SettingsStore(dir.FullName).Load().Profiles[0].Name == "External" &&
            savedBackup.SequenceEqual(File.ReadAllBytes(file + ".bak")), "Conflicting save preserves external changes and backup");
    }
    File.WriteAllText(file, "{");
    var pendingRecovery = new SettingsStore(dir.FullName);
    var fromBackup = pendingRecovery.Load();
    File.WriteAllText(file, """{"Profiles":[{"Name":"Fixed externally"}]}""");
    try { pendingRecovery.Save(fromBackup); throw new Exception("Overwrote external repair"); }
    catch (IOException) { Check(File.ReadAllText(file).Contains("Fixed externally"), "Recovery respects an external repair"); }
    var afterRepair = pendingRecovery.Load();
    pendingRecovery.Save(afterRepair);
    pendingRecovery.Save(afterRepair);
    Check(dir.GetFiles("*.damaged-*").Length == 1, "Reload clears pending recovery and unchanged saves keep backup history");
    File.WriteAllText(file, """{"Profiles":[{"Name":"Práca"}]}""", System.Text.Encoding.Unicode);
    Check(pendingRecovery.Load().Profiles.Single().Name == "Práca", "Retain legacy UTF-16 profile support");
    File.Delete(file);
    try { pendingRecovery.Save(afterRepair); throw new Exception("Recreated externally removed settings"); }
    catch (IOException) { Check(!File.Exists(file), "Respect externally deleted settings"); }
}
finally { dir.Delete(true); }

const string path = @"C:\Editor.exe";
var a = new Target(new() { Path = @"C:\Work.lnk" }, [path]);
var b = new Target(new() { Path = @"C:\Home.lnk" }, [path]);
List<FoundWindow> windows = [new(1, path, "Editor"), new(2, path, "Work")];
var assigned = Assign([a,b], windows, true);
if (args.Contains("--allocations"))
{
    static void Measure(string name, Action operation)
    {
        for (int i = 0; i < 5; i++) operation();
        long start = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++) operation();
        Console.WriteLine($"{name}: {(GC.GetAllocatedBytesForCurrentThread() - start) / 50} bytes/op");
    }

    var icons = new byte[4096];
    Measure("4 KiB icon read", () =>
    {
        using var stream = new MemoryStream(icons);
        WebMetadata.ReadLimitedAsync(stream, 512 * 1024, false, default).GetAwaiter().GetResult();
    });
    var targets = Enumerable.Range(0, 100).Select(i =>
        new Target(new() { Path = $@"C:\App{i}.exe" }, [$@"C:\App{i}.exe"])).ToList();
    var desktop = targets.Select((t, i) => new FoundWindow(i + 1, t.App.Path, "Document")).ToList();
    Measure("100 distinct window matches", () => Assign(targets, desktop, false));
    var scratch = Directory.CreateTempSubdirectory("GrawlixSaveBench-");
    try
    {
        var storage = new SettingsStore(scratch.FullName);
        var sample = storage.Load();
        sample.Expander = new ExpansionOptions
        {
            Snippets = Enumerable.Range(0, 250).Select(i => new Snippet($"key{i}", new string('a', 256))).ToList()
        };
        storage.Save(sample);
        Measure("Unchanged save with 250 snippets", () => storage.Save(sample));
    }
    finally { scratch.Delete(true); }
}
Check(assigned[a].Single().Handle == 2 && assigned[b].Single().Handle == 1, "Unique shortcut ownership");
Check(Assign([a], windows, false)[a].Count == 2, "Include untitled matches");
Check(Assign([a], windows, false)[a].Select(w => w.Handle).SequenceEqual(new IntPtr[] { 2, 1 }),
    "Single-owner matching keeps title-first placement order");
var unrelated = new FoundWindow(3, @"D:\Unrelated.exe", "Work");
Check(Assign([a], [unrelated], false)[a].Count == 0, "Title alone cannot claim an unrelated application");
var fallback = Assign([a,b], [new(1, "EDITOR.exe", "Home"), new(2, path.ToLowerInvariant(), "Work")], false);
Check(fallback[a].Single().Handle == 2 && fallback[b].Single().Handle == 1, "Preserve case-insensitive paths and filename fallback");
var sameName = new Target(new() { Path = @"D:\Editor.exe" }, [@"D:\Editor.exe"]);
var exact = Assign([a, sameName], [new(1, path, "Editor")], true);
Check(exact[a].Count == 1 && exact[sameName].Count == 0, "Absolute paths disambiguate same-name programs");
Check(MainWindow.IsSupportedApplication(@"C:\Apps\Tool.EXE") && !MainWindow.IsSupportedApplication("Tool.exe") &&
    !MainWindow.IsSupportedApplication(@"C:\Apps\Other.url"), "Require absolute supported application paths");
Check(WebAppEntry.IsWebAddress("https://example.org/a") && !WebAppEntry.IsWebAddress("file:///C:/test.txt") &&
    !WebAppEntry.IsWebAddress("example.org"), "Reject non-web persisted links");
var area = new System.Drawing.Rectangle(0,0,1920,1080);
var saved = new WindowRect { X = -1200, Width = 900, Height = 400 };
Check(Fit(saved, [area]).X == 0, "Recover missing monitor");
Check(Fit(saved, [area, new(-1920,0,1920,1080)]) == saved, "Preserve connected left monitor");
var message = "";
await RestoreAsync(new(), text => message = text);
Check(message.Contains("Add"), "Empty restore returns immediately");
Check(WebMetadata.ParseTitle("<TITLE> One &amp;\nTwo </TITLE>") == "One & Two", "HTML title");
var cacheDir = Directory.CreateTempSubdirectory("GrawlixCache-");
try
{
    var file = Path.Combine(cacheDir.FullName, "entry");
    var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    int downloads = 0;
    async Task<(byte[] Bytes, string Value)?> Fetch()
    {
        Interlocked.Increment(ref downloads);
        await gate.Task;
        return ("page"u8.ToArray(), "page");
    }
    Task<string?> ReadPage() => WebMetadata.CachedAsync<string>(file, 128, System.Text.Encoding.UTF8.GetString, Fetch);
    var reads = Enumerable.Range(0, 4).Select(_ => ReadPage()).ToArray();
    gate.SetResult();
    var pages = await Task.WhenAll(reads);
    Check(pages.All(p => p == "page") && downloads == 1, $"Concurrent cache requests share one download (actual {downloads})");
    File.Delete(file);
    Check(await ReadPage() == "page" && downloads == 2, "Completed downloads are released for later retries");
    File.WriteAllBytes(file, []);
    Check(await ReadPage() == "page" && downloads == 3, "Ignore a truncated empty cache file");
    File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-10));
    var stale = await WebMetadata.CachedAsync<string>(file, 128, System.Text.Encoding.UTF8.GetString,
        () => throw new IOException("Synthetic offline failure"));
    Check(stale == "page" && File.ReadAllText(file) == "page", "Failed refresh preserves usable stale metadata");
    Check(await ReadPage() == "page" && downloads == 4 && cacheDir.GetFiles().Length == 1,
        "Failed downloads can retry without leftover temporary files");
}
finally { cacheDir.Delete(true); }
Check((await WebMetadata.ReadLimitedAsync(new MemoryStream(new byte[10]), 5, true, default)).Length == 5, "Limit HTML prefix");
var exactBytes = new byte[] { 1, 2, 3, 4, 5 };
Check((await WebMetadata.ReadLimitedAsync(new MemoryStream(exactBytes), 5, false, default)).SequenceEqual(exactBytes),
    "Accept icons exactly at the byte limit");
Check((await WebMetadata.ReadLimitedAsync(new MemoryStream([42]), 5, false, default)).SequenceEqual(new byte[] { 42 }),
    "Short reads do not expose pooled bytes");
using (var cancelled = new CancellationTokenSource())
{
    cancelled.Cancel();
    try
    {
        await WebMetadata.ReadLimitedAsync(new MemoryStream(exactBytes), 5, true, cancelled.Token);
        throw new Exception("Cancelled download completed");
    }
    catch (OperationCanceledException) { Check(true, "Respect cancelled metadata reads"); }
}
try
{
    await WebMetadata.ReadLimitedAsync(new MemoryStream(new byte[10]), 5, false, default);
    throw new Exception("Oversized icon");
}
catch (InvalidDataException) { Check(true, "Reject oversized icon"); }

var script = new Target(new() { Path = @"C:\StartEditor.cmd" }, [path]);
var repeated = new Target(new() { Path = @"C:\Pair.cmd" }, [path, path]);
Check(Assign([repeated], [..windows, new(3, path, "")], true)[repeated].Count == 2,
    "Repeated script paths preserve launch capacity");
Check(Assign([script], windows, false, [1])[script].Single().Handle == 2, "Script ignores unrelated existing windows");
Check(MainWindow.TryNormalizeWebUrl("EXAMPLE.org/Case", out var upper) &&
      MainWindow.TryNormalizeWebUrl("example.org/case", out var lower) &&
      upper == "https://example.org/Case" && lower != upper, "Preserve URL path case");

var missing = new Profile { Applications = [new() { Path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe") }] };
await RestoreAsync(missing, text => message = text).WaitAsync(TimeSpan.FromSeconds(4));
Check(message.Contains("file unavailable"), "Missing launch returns without polling");

bool held = false;
Check(ScrollLockShortcut.IsScrollEvent(0x03, 0x46, 0) && ScrollLockShortcut.IsScrollEvent(0x03, 0x46, 0x80),
    "Recognize Ctrl + Scroll Lock as nonextended VK_CANCEL on press and release");
Check(!ScrollLockShortcut.IsScrollEvent(0x03, 0x46, 1) && !ScrollLockShortcut.IsScrollEvent(0x03, 0x45, 0),
    "Leave Ctrl + Pause and unrelated Break events alone");
Check(ScrollLockShortcut.IsScrollEvent(0x91, 0x46, 0) && !ScrollLockShortcut.IsScrollEvent(0x91, 0x46, 0x10) &&
    !ScrollLockShortcut.IsScrollEvent(0x03, 0x46, 0x10), "Ignore injected Scroll Lock and Break events");
var standardKeys = HotkeyChord.Bindings(new(), new());
Check(HotkeyChord.Bindings(new() { BindColorPicker = true }, new())[new(3, 0x43)] == HotkeyAction.ColorPicker,
    "Color picker defaults to Ctrl + Alt + C when enabled");
Check(new ScreenColor(0, 10, 255).Hex == "#000AFF" && new ScreenColor(0, 10, 255).Rgb == "rgb(0, 10, 255)",
    "Color picker preserves leading zeros and RGB order");
foreach (var bounds in new[] { new System.Drawing.Rectangle(-1920, -180, 1920, 1080), new System.Drawing.Rectangle(0, 0, 1280, 720) })
{
    var size = new System.Drawing.Size(254, 134);
    foreach (var point in new[] { bounds.Location, new System.Drawing.Point(bounds.Right - 1, bounds.Bottom - 1) })
    {
        var preview = new System.Drawing.Rectangle(ScreenColorPicker.Placement(bounds, point, size), size);
        Check(bounds.Contains(preview) && !preview.Contains(point), "Color preview stays on screen away from the sample");
    }
}
Check(InsertTarget.PasteKeys().Select(k => ((int)k.Data.Key.VirtualKey, (int)k.Data.Key.Flags))
    .SequenceEqual([(17, 0), (86, 0), (86, 2), (17, 2)]), "Paste presses and releases Ctrl + V in order");
Check(HotkeyChord.Bindings(new() { BindClipboard = true }, new())[new(3, 0x56)] == HotkeyAction.Clipboard,
    "Clipboard hotkey defaults to Ctrl + Alt + V when enabled");
try { HotkeyChord.Bindings(new() { BindClipboard = true, Clipboard = "Scroll Lock" }, new()); throw new Exception("Duplicate clipboard hotkey"); }
catch (ArgumentException) { Check(true, "Reject clipboard hotkey collisions"); }
Check(standardKeys.Count == 2 && standardKeys[new(0, 0x91)] == HotkeyAction.Microphone &&
    standardKeys[new(2, 0x91)] == HotkeyAction.Speakers, "Keep default Scroll Lock shortcuts");
var noMic = HotkeyChord.Bindings(new() { BindMicrophone = false }, new());
Check(noMic.Count == 1 && noMic[new(2, 0x91)] == HotkeyAction.Speakers, "Speaker hotkey is independent of the microphone");
var swapped = HotkeyChord.Bindings(new() { Microphone = "Ctrl + Scroll Lock", Speakers = "Scroll Lock" },
    new() { QuickInsertEnabled = true, QuickInsertHotkey = "Ctrl + Alt + K" });
Check(swapped[new(0, 0x91)] == HotkeyAction.Speakers && swapped[new(2, 0x91)] == HotkeyAction.Microphone &&
    swapped[new(3, 0x4B)] == HotkeyAction.QuickInsert, "Swap audio keys and remap Quick Insert");
try { HotkeyChord.Bindings(new(), new() { QuickInsertEnabled = true, QuickInsertHotkey = "Scroll Lock" }); throw new Exception("Duplicate key"); }
catch (ArgumentException) { Check(true, "Reject duplicate enabled hotkeys"); }
foreach (string key in new[] { "A", "Shift + 1", "Space", "Ctrl + Invalid" })
{
    try { HotkeyChord.Parse(key); throw new Exception("Accepted unsafe hotkey"); }
    catch (ArgumentException) { Check(true, "Reject unsafe or invalid hotkey " + key); }
}
var cable = new AudioDeviceInfo("virtual", "Speakers (VB-Audio Virtual Cable)");
var real = new AudioDeviceInfo("real", "Speakers (Realtek USB Audio)");
Check(AudioDeviceNames.ChooseSpeakers([cable, real], cable.Id) == real, "Skip virtual speaker output");
Check(AudioDeviceNames.ChooseSpeakers([cable], null) == null, "No speaker fallback to a virtual cable");
var activeSpeaker = new AudioDeviceInfo("usb", "USB Speakers");
Check(AudioDeviceNames.ChooseSpeakers([real, activeSpeaker], "USB") == activeSpeaker, "Keep active speakers selected");
if (args.Contains("--devices"))
    Console.WriteLine($"Ctrl + Scroll Lock target: {AudioDeviceNames.FindSpeakers()?.Name ?? "none"}");
Check(ScrollLockShortcut.PressedOnce(ref held, true) &&
      !ScrollLockShortcut.PressedOnce(ref held, true) &&
      !ScrollLockShortcut.PressedOnce(ref held, false) &&
      ScrollLockShortcut.PressedOnce(ref held, true), "One toggle per Scroll Lock press");

var outputs = new Dictionary<Role, string?> { [Role.Multimedia] = "speakers", [Role.Console] = null, [Role.Communications] = "headset" };
Check(AudioDeviceNames.OutputChanges([], outputs).Count == 0, "No available headphones leaves output unchanged");
var changes = AudioDeviceNames.OutputChanges(["usb", "HEADSET"], outputs);
Check(changes.Count == 2 && changes[Role.Multimedia] == "headset" && changes[Role.Console] == "headset",
    "Prefer already selected headset and leave its role unchanged");
Check(AudioDeviceNames.OutputChanges(["usb"], outputs).Values.SequenceEqual(["usb", "usb", "usb"]),
    "Switch speakers and missing outputs to active headphones");
outputs[Role.Multimedia] = outputs[Role.Console] = "usb";
Check(AudioDeviceNames.OutputChanges(["usb", "headset"], outputs).Count == 0, "Keep existing headphone defaults");

var first = new FakeInput { Muted = true };
var second = new FakeInput();
AudioDeviceNames.IInput[] inputs = [first, second];
Check(AudioDeviceNames.ReadState([]) == AudioDeviceNames.MicState.Unavailable, "No microphone connected");
Check(AudioDeviceNames.ReadState(inputs) == AudioDeviceNames.MicState.Mixed, "Mixed microphone state");
AudioDeviceNames.Request.Create(inputs).Apply(inputs);
Check(first.Muted && second.Muted, "Mixed defaults mute together");
AudioDeviceNames.Request.Create(inputs).Apply(inputs);
Check(!first.Muted && !second.Muted, "Muted defaults unmute together");
AudioDeviceNames.Request.Create([first]).Apply([first]);
Check(first.Muted && !second.Muted, "Single microphone toggle");

var stuck = new FakeInput { Muted = true, IgnoreWrites = true };
var unmute = AudioDeviceNames.Request.Create([stuck]);
unmute.Apply([stuck]);
Check(unmute.Verify([stuck]) is not null, "Driver accepted unmute but ignored it");
stuck.IgnoreWrites = false;
unmute.Apply([stuck]);
Check(unmute.Verify([stuck]) is null, "Confirmed unmute");
stuck.Muted = true;
Check(unmute.Verify([stuck]) is not null && stuck.Muted, "Detect late re-mute without overriding it");
var replacement = new FakeInput { Muted = true };
Check(unmute.Verify([replacement]) is not null, "Default microphone replaced");
try { unmute.Apply([replacement]); throw new Exception("Stale target accepted"); }
catch (InvalidOperationException) { Check(replacement.Muted, "Replacement never unmuted"); }
Check(unmute.Verify([]) is not null, "Device disconnected during unmute");
stuck.Muted = false;
stuck.Level = 0;
Check(unmute.Verify([stuck]) is not null, "Unmute at zero input level");
var broken = new FakeInput { FailWrites = true };
var healthy = new FakeInput();
var mute = AudioDeviceNames.Request.Create([broken, healthy]);
try { mute.Apply([broken, healthy]); throw new Exception("Write error lost"); }
catch (AggregateException) { Check(healthy.Muted && mute.Verify([healthy, broken]) is not null, "Partial mute failure is visible"); }
try { AudioDeviceNames.Request.Create([]); throw new Exception("Empty toggle accepted"); }
catch (InvalidOperationException) { Check(true, "No devices cannot report success"); }

var alreadyMuted = new FakeInput { Muted = true };
AudioDeviceNames.Request.Create([alreadyMuted], desiredMute: true).Apply([alreadyMuted]);
Check(alreadyMuted.Muted, "A stale Mute button never unmutes");
try
{
    AudioDeviceNames.Request.Create([replacement], false, [alreadyMuted.Id]);
    throw new Exception("Stale Unmute accepted");
}
catch (InvalidOperationException) { Check(replacement.Muted, "Block stale Unmute on a replacement input"); }
try
{
    AudioDeviceNames.Request.Create([replacement], displayed: [alreadyMuted.Id]).Apply([replacement]);
    throw new Exception("Stale keyboard toggle accepted");
}
catch (InvalidOperationException) { Check(replacement.Muted, "Block Scroll Lock unmute on a replacement input"); }
var changedActive = new FakeInput { Muted = false };
AudioDeviceNames.Request.Create([changedActive], displayed: [alreadyMuted.Id]).Apply([changedActive]);
Check(changedActive.Muted, "Scroll Lock can still mute a replacement input");
var alternate = new FakeInput { Muted = true };
var pair = AudioDeviceNames.Request.Create([alreadyMuted, alternate]);
pair.Apply([alternate, alreadyMuted]);
Check(pair.Verify([alreadyMuted, alternate]) is null, "Reordered defaults preserve identity");
for (int i = 0; i < 1000; i++)
{
    var action = AudioDeviceNames.Request.Create([alternate, alreadyMuted]);
    action.Apply([alternate, alreadyMuted]);
    if (action.Verify([alreadyMuted, alternate]) is not null) throw new Exception("Mismatch under repeated toggles");
}
Check(!alternate.Muted && !alreadyMuted.Muted, "1,000 simulated paired toggles");

var detail = MicDiagnostics.Describe([alternate, alreadyMuted], alternate.Id, alreadyMuted.Id);
Check(detail.Contains("multimedia muted=False") && detail.Contains("communications muted=False") &&
      !detail.Contains(alternate.Id) && !detail.Contains(alreadyMuted.Id), "Diagnostic snapshot distinguishes roles without device IDs");

Check(MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Muted, null, true).Success &&
      MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Active, null, true).Message.Contains("unmuted") &&
      MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Mixed, null, true).Message.Contains("Some"),
      "Manual reconnect confirms current mute state");
Check(!MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Unavailable, null, true).Success &&
      !MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Active, "Error", true).Success &&
      !MainWindow.ReconnectNotice(AudioDeviceNames.MicState.Muted, null, false).Success,
      "Missing input, errors and lost notifications prevent a success notice");

using (var icons = new TrayIcons(Path.Combine(AppContext.BaseDirectory, "favicon.ico")))
{
    var states = Enum.GetValues<AudioDeviceNames.MicState>();
    using var preview = new System.Drawing.Bitmap(48 * states.Length, 84);
    using var graphics = System.Drawing.Graphics.FromImage(preview);
    graphics.Clear(System.Drawing.Color.FromArgb(32, 32, 32));
    graphics.FillRectangle(System.Drawing.Brushes.WhiteSmoke, 0, 52, preview.Width, 32);
    for (int i = 0; i < states.Length; i++)
    {
        var icon = icons.For(states[i]);
        graphics.DrawIcon(icon, 8 + i * 48, 8);
        graphics.DrawIcon(icon, new System.Drawing.Rectangle(16 + i * 48, 60, 16, 16));
    }
    Check(states.Select(icons.For).Distinct().Count() == states.Length && states.All(s => ReferenceEquals(icons.For(s), icons.For(s))),
        "Distinct cached microphone tray icons");
    if (args.Contains("--preview")) preview.Save(Path.Combine(AppContext.BaseDirectory, "tray.png"), System.Drawing.Imaging.ImageFormat.Png);
}

if (args.Contains("--audio"))
{
    using var subscription = AudioDeviceNames.Subscribe(() => { });
    Check(subscription is not null, "Register Core Audio notifications");
    using var endpoints = new AudioDeviceNames.Inputs(() => { });
    foreach (var role in Enum.GetValues<AudioDeviceNames.AudioDeviceRole>())
        Console.WriteLine($"{role}: {AudioDeviceNames.GetDefaultCaptureDevice(role)?.Name ?? "none"}");
    endpoints.Reconnect();
    foreach (var input in endpoints.Devices) Console.WriteLine($"Muted={input.Muted}, input level={input.Level:P0}");
    var state = AudioDeviceNames.ReadState(endpoints.Devices);
    Console.WriteLine($"Read {endpoints.Devices.Count()} default input endpoints, state {state}");
    for (int i = 0; i < 30; i++)
    {
        endpoints.Reconnect();
        _ = AudioDeviceNames.ReadState(endpoints.Devices);
        if (!endpoints.NotificationsAvailable) throw new Exception("Lost volume callback registration");
    }
    Check(endpoints.Devices.Count() <= 2, "Reconnect Core Audio endpoints without changing mute");
}

sealed class FakeInput : AudioDeviceNames.IInput
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public float? Level { get; set; } = 1;
    public bool IgnoreWrites, FailWrites;
    public bool Muted
    {
        get;
        set
        {
            if (FailWrites) throw new IOException("Device lost");
            if (!IgnoreWrites) field = value;
        }
    }
}
