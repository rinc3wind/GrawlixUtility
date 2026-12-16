using System.IO;
using GrawlixUtility;
using static GrawlixUtility.WindowManager;

static void Check(bool ok, string description)
{
    if (!ok) throw new Exception(description);
    Console.WriteLine($"PASS {description}");
}

var dir = Directory.CreateTempSubdirectory("GrawlixTests-");
try
{
    var store = new SettingsStore(dir.FullName);
    var file = Path.Combine(dir.FullName, "profiles.json");
    var data = store.Load();
    Check(data.ScheduledStartupPath is null, "Scheduled startup is opt-in");
    data.StartAutomaticallyOnWindowsBoot = true;
    data.ScheduledStartupPath = @"C:\Program Files\GrawlixUtility.exe";
    data.Profiles[0].Name = "Work";
    data.Profiles[0].Applications.Add(new() { Path = @"C:\Editor.exe", Windows = [new() { X = 45 }] });
    store.Save(data);
    Check(store.Load().ScheduledStartupPath == data.ScheduledStartupPath, "Scheduled startup path survives reload");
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
}
finally { dir.Delete(true); }

const string path = @"C:\Editor.exe";
var a = new Target(new() { Path = @"C:\Work.lnk" }, [path]);
var b = new Target(new() { Path = @"C:\Home.lnk" }, [path]);
List<FoundWindow> windows = [new(1, path, "Editor"), new(2, path, "Work")];
var assigned = Assign([a,b], windows, true);
Check(assigned[a].Single().Handle == 2 && assigned[b].Single().Handle == 1, "Unique shortcut ownership");
Check(Assign([a], windows, false)[a].Count == 2, "Include untitled matches");
var area = new System.Drawing.Rectangle(0,0,1920,1080);
var saved = new WindowRect { X = -1200, Width = 900, Height = 400 };
Check(Fit(saved, [area]).X == 0, "Recover missing monitor");
Check(Fit(saved, [area, new(-1920,0,1920,1080)]) == saved, "Preserve connected left monitor");
var message = "";
await RestoreAsync(new(), text => message = text);
Check(message.Contains("Add"), "Empty restore returns immediately");
Check(WebMetadata.ParseTitle("<TITLE> One &amp;\nTwo </TITLE>") == "One & Two", "HTML title");
Check((await WebMetadata.ReadLimitedAsync(new MemoryStream(new byte[10]), 5, true, default)).Length == 5, "Limit HTML prefix");
try
{
    await WebMetadata.ReadLimitedAsync(new MemoryStream(new byte[10]), 5, false, default);
    throw new Exception("Oversized icon");
}
catch (InvalidDataException) { Check(true, "Reject oversized icon"); }

var script = new Target(new() { Path = @"C:\StartEditor.cmd" }, [path]);
Check(Assign([script], windows, false, [1])[script].Single().Handle == 2, "Script ignores unrelated existing windows");
Check(MainWindow.TryNormalizeWebUrl("EXAMPLE.org/Case", out var upper) &&
      MainWindow.TryNormalizeWebUrl("example.org/case", out var lower) &&
      upper == "https://example.org/Case" && lower != upper, "Preserve URL path case");

var missing = new Profile { Applications = [new() { Path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".exe") }] };
await RestoreAsync(missing, text => message = text).WaitAsync(TimeSpan.FromSeconds(4));
Check(message.Contains("file unavailable"), "Missing launch returns without polling");

bool held = false;
Check(ScrollLockShortcut.PressedOnce(ref held, true) &&
      !ScrollLockShortcut.PressedOnce(ref held, true) &&
      !ScrollLockShortcut.PressedOnce(ref held, false) &&
      ScrollLockShortcut.PressedOnce(ref held, true), "One toggle per Scroll Lock press");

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
