using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace GrawlixUtility;

internal static class WindowManager
{
    private const uint SwpNoZOrder = 0x0004, SwpNoActivate = 0x0010, SwpShowWindow = 0x0040;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint WmClose = 0x0010;
    private const int SwRestore = 9, SwMaximize = 3;
    private delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder className, int maxCount);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hwnd, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int command);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder imageName, ref uint size);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)] private struct WindowPlacement
    {
        public int Length, Flags, ShowCommand;
        public System.Drawing.Point MinPosition, MaxPosition;
        public Rect NormalPosition;
    }
    [DllImport("user32.dll")] private static extern bool GetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);
    [DllImport("user32.dll")] private static extern bool SetWindowPlacement(IntPtr hwnd, ref WindowPlacement placement);

    internal sealed record FoundWindow(IntPtr Handle, string Path, string Title, uint ProcessId = 0);
    internal sealed record Target(ExecutableEntry App, List<string> Paths)
    {
        public int Count => Math.Max(1, App.Windows.Count);
        public bool Script => IsBatchScript(App.Path);
    }

    private const int CloseChecks = 40, CloseIntervalMs = 125, PollMs = 250, LaunchLimit = 4;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(12);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    private static bool StillVisible(IntPtr handle, uint processId) =>
        IsWindowVisible(handle) && GetWindowThreadProcessId(handle, out var owner) != 0 && owner == processId;

    public static async Task CloseAllOtherWindowsAsync(uint currentProcessId, Action<string> status)
    {
        var windowsToClose = new List<(IntPtr Handle, uint ProcessId)>();
        var className = new StringBuilder(256);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            if (GetWindowThreadProcessId(hwnd, out var pid) == 0 || pid == currentProcessId) return true;
            className.Clear();
            GetClassName(hwnd, className, className.Capacity);
            if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            windowsToClose.Add((hwnd, pid));
            return true;
        }, IntPtr.Zero);

        status((Ui.Slovak ? $"Zatváram ostatné okná ({windowsToClose.Count})…" : $"Closing {windowsToClose.Count} other windows…"));
        foreach (var (handle, pid) in windowsToClose)
            if (StillVisible(handle, pid)) PostMessage(handle, WmClose, IntPtr.Zero, IntPtr.Zero);
        for (var attempt = 0; attempt < CloseChecks; attempt++)
        {
            if (!windowsToClose.Any(w => StillVisible(w.Handle, w.ProcessId))) break;
            await Task.Delay(CloseIntervalMs);
        }

        var remaining = windowsToClose.Count(w => StillVisible(w.Handle, w.ProcessId));
        if (remaining > 0) status((Ui.Slovak ? $"Počet otvorených okien: {remaining}. Obnovujem rozloženie…" : $"{remaining} window(s) stayed open; restoring layout…"));
    }

    // Targets are fixed for the duration of a restore, including every polling pass.
    private sealed class TargetIndex
    {
        private readonly Dictionary<string, List<Target>> _paths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<Target>> _names = new(StringComparer.OrdinalIgnoreCase);
        internal List<Target> Targets { get; }

        internal TargetIndex(List<Target> targets)
        {
            Targets = targets;
            foreach (var target in targets)
            foreach (var path in target.Paths)
            {
                Add(_paths, path, target);
                Add(_names, Path.GetFileName(path), target);
            }
        }

        private static void Add(Dictionary<string, List<Target>> index, string key, Target target)
        {
            if (!index.TryGetValue(key, out var matches)) index[key] = matches = [];
            // Duplicate paths from one script represent capacity, not extra candidates.
            if (matches.Count == 0 || !ReferenceEquals(matches[^1], target)) matches.Add(target);
        }

        internal List<Target>? Find(string path) =>
            (Path.IsPathRooted(path) ? _paths : _names).GetValueOrDefault(path);
    }

    private static List<FoundWindow> Enumerate(TargetIndex index)
    {
        var found = new List<FoundWindow>();
        var paths = new Dictionary<uint, string?>();
        var title = new StringBuilder(512);
        var processPath = new StringBuilder(32768);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            if (GetWindowThreadProcessId(hwnd, out var pid) == 0) return true;
            try
            {
                if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = GetProcessPath(pid, processPath);
                if (path is null || index.Find(path) == null) return true;
                title.Clear();
                GetWindowText(hwnd, title, title.Capacity);
                found.Add(new(hwnd, path, title.ToString(), pid));
            }
            catch (Exception ex) { Diagnostics.Log(ex); }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    private static WindowRect? CaptureRect(IntPtr hwnd)
    {
        bool maximized = IsZoomed(hwnd);
        Rect r;
        if (maximized || IsIconic(hwnd))
        {
            var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
            if (!GetWindowPlacement(hwnd, ref placement)) return null;
            r = placement.NormalPosition;
            maximized |= (placement.Flags & 2) != 0;
            if (!maximized)
            {
                var screen = System.Windows.Forms.Screen.FromHandle(hwnd);
                int dx = screen.WorkingArea.Left - screen.Bounds.Left, dy = screen.WorkingArea.Top - screen.Bounds.Top;
                r.Left += dx;
                r.Right += dx;
                r.Top += dy;
                r.Bottom += dy;
            }
        }
        else if (!GetWindowRect(hwnd, out r)) return null;
        return new() { X = r.Left, Y = r.Top, Width = Math.Max(100, r.Right - r.Left),
            Height = Math.Max(80, r.Bottom - r.Top), Maximized = maximized };
    }

    private static string? GetProcessPath(uint processId, StringBuilder buffer)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process != IntPtr.Zero)
        {
            try
            {
                buffer.Clear();
                uint size = (uint)buffer.Capacity;
                if (QueryFullProcessImageName(process, 0, buffer, ref size)) return buffer.ToString();
            }
            finally { CloseHandle(process); }
        }

        try
        {
            using var fallback = Process.GetProcessById((int)processId);
            return fallback.ProcessName + ".exe";
        }
        catch (Exception ex) { Diagnostics.Log(ex); return null; }
    }

    // A window belongs to only one entry. Use titles to disambiguate shared targets,
    // never to discard additional windows of an ordinary executable.
    internal static Dictionary<Target, List<FoundWindow>> Assign(List<Target> targets, List<FoundWindow> windows, bool capture, HashSet<IntPtr>? beforeLaunch = null)
        => Assign(new TargetIndex(targets), windows, capture, beforeLaunch);

    private static Dictionary<Target, List<FoundWindow>> Assign(TargetIndex index, List<FoundWindow> windows, bool capture, HashSet<IntPtr>? beforeLaunch = null)
    {
        var result = index.Targets.ToDictionary(t => t, _ => new List<FoundWindow>());
        if (windows.Count == 0) return result;
        var candidates = windows.Select(w => (Window: w, Options: index.Find(w.Path) ?? []));
        bool Named(Target t, FoundWindow w) => w.Title.Contains(t.App.Name, StringComparison.OrdinalIgnoreCase);
        foreach (var (window, options) in candidates.OrderByDescending(c => c.Options.Any(t => Named(t, c.Window))))
        {
            if (options.Count == 1 && !options[0].Script)
            {
                result[options[0]].Add(window);
                continue;
            }
            var owner = options.Where(t => !t.Script || (result[t].Count < t.Paths.Count &&
                    (capture || Named(t, window) || beforeLaunch?.Contains(window.Handle) == false)))
                .OrderByDescending(t => Named(t, window))
                .ThenByDescending(t => result[t].Count < (capture ? 1 : t.Count))
                .ThenBy(t => result[t].Count).FirstOrDefault();
            if (owner is not null) result[owner].Add(window);
        }
        return result;
    }

    public static Dictionary<string, List<WindowRect>> Capture(IEnumerable<string> paths)
    {
        var targets = paths.Select(p => new Target(new() { Path = p }, GetExpectedWindowPaths(p))).ToList();
        var index = new TargetIndex(targets);
        return Assign(index, Enumerate(index), true).ToDictionary(pair => Normalize(pair.Key.App.Path),
            pair => pair.Value.Select(w => CaptureRect(w.Handle)).OfType<WindowRect>().ToList(), StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<string?> LaunchAsync(Target target, int missing, SemaphoreSlim slots)
    {
        if (missing <= 0) return null;
        if (!File.Exists(target.App.Path)) return (Ui.Slovak ? $"Nepodarilo sa spustiť {target.App.Name}: súbor nie je dostupný." : $"Could not launch {target.App.Name}: file unavailable.");
        await slots.WaitAsync();
        try
        {
            await Task.Run(() =>
            {
                int launches = target.Script ? 1 : missing;
                for (int i = 0; i < launches; i++)
                    Process.Start(new ProcessStartInfo(target.App.Path) { UseShellExecute = true })?.Dispose();
            });
            return null;
        }
        catch (Exception ex) { return (Ui.Slovak ? $"Nepodarilo sa spustiť {target.App.Name}: {ex.Message}" : $"Could not launch {target.App.Name}: {ex.Message}"); }
        finally { slots.Release(); }
    }

    public static async Task RestoreAsync(Profile profile, Action<string> status)
    {
        var targets = profile.Applications.Select(a => new Target(a, GetExpectedWindowPaths(a.Path))).ToList();
        if (targets.Count == 0) { status(Ui.Text("Add an application first.", "Najprv pridajte aplikáciu.")); return; }
        status((Ui.Slovak ? $"Obnovujem rozloženie {profile.Name}…" : $"Restoring {profile.Name}..."));
        var index = new TargetIndex(targets);
        var initial = Enumerate(index);
        var beforeLaunch = initial.Select(w => w.Handle).ToHashSet();
        var matches = Assign(index, initial, false, beforeLaunch);
        using var slots = new SemaphoreSlim(LaunchLimit);
        var pending = targets.Where(t => matches[t].Count < t.Count).ToList();
        var errors = await Task.WhenAll(pending.Select(t => LaunchAsync(t, t.Count - matches[t].Count, slots)));
        var issues = errors.OfType<string>().ToList();
        var waiting = pending.Where((t, i) => errors[i] is null && t.Paths.Count > 0).ToHashSet();
        var timer = Stopwatch.StartNew();
        while (waiting.Count > 0)
        {
            matches = Assign(index, Enumerate(index), false, beforeLaunch);
            if (waiting.All(t => matches[t].Count >= t.Count) || timer.Elapsed >= StartupTimeout) break;
            await Task.Delay(PollMs);
        }

        int moved = 0;
        var screens = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).ToArray();
        var bounds = screens.Select(s => s.Bounds).ToArray();
        var workAreas = screens.Select(s => s.WorkingArea).ToArray();
        foreach (var target in targets)
        {
            var windows = matches[target];
            if (waiting.Contains(target) && windows.Count < target.Count)
                issues.Add((Ui.Slovak ? $"{target.App.Name}: nájdené okná: {windows.Count} z {target.Count}" : $"{target.App.Name}: found {windows.Count} of {target.Count} windows"));
            if (target.Paths.Count == 0 && target.App.Windows.Count > 0)
                issues.Add((Ui.Slovak ? $"{target.App.Name}: nepodarilo sa určiť ciele skriptu" : $"{target.App.Name}: could not determine script targets"));
            foreach (var (window, rect) in windows.Zip(target.App.Windows))
            {
                if (StillVisible(window.Handle, window.ProcessId) &&
                    Position(window.Handle, rect, rect.Maximized ? bounds : workAreas)) moved++;
                else issues.Add((Ui.Slovak ? $"Nepodarilo sa umiestniť okno aplikácie {target.App.Name}" : $"Could not position {target.App.Name}"));
            }
        }
        status(issues.Count > 0 ? string.Join("; ", issues) : (Ui.Slovak ? $"Rozloženie {profile.Name} bolo obnovené. Počet umiestnených okien: {moved}." : $"Restored {profile.Name}. Positioned {moved} windows."));
    }

    internal static WindowRect Fit(WindowRect rect, System.Drawing.Rectangle[] areas)
    {
        var width = Math.Max(100, rect.Width);
        var height = Math.Max(80, rect.Height);
        if (areas.Any(a => rect.X < a.Right - 48 && (long)rect.X + width > a.Left + 48 &&
                           (long)rect.Y >= (long)a.Top - 8 && rect.Y < a.Bottom - 32))
            return rect with { Width = width, Height = height };
        var area = areas[0];
        return rect with { X = area.Left, Y = area.Top, Width = Math.Min(width, area.Width), Height = Math.Min(height, area.Height) };
    }

    private static bool Position(IntPtr handle, WindowRect saved, System.Drawing.Rectangle[] areas)
    {
        if (areas.Length == 0) return false;
        var rect = Fit(saved, areas);
        if (rect.Maximized)
        {
            var placement = new WindowPlacement
            {
                Length = Marshal.SizeOf<WindowPlacement>(), ShowCommand = SwMaximize,
                NormalPosition = new Rect { Left = rect.X, Top = rect.Y, Right = rect.X + rect.Width, Bottom = rect.Y + rect.Height }
            };
            return SetWindowPlacement(handle, ref placement);
        }
        ShowWindow(handle, SwRestore);
        return SetWindowPos(handle, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, SwpNoZOrder | SwpNoActivate | SwpShowWindow);
    }

    private static string Normalize(string path)
    {
        try { return System.IO.Path.GetFullPath(path); } catch (Exception ex) { Diagnostics.Log(ex); return path; }
    }

    private static bool IsBatchScript(string path) =>
        System.IO.Path.GetExtension(path).Equals(".bat", StringComparison.OrdinalIgnoreCase) ||
        System.IO.Path.GetExtension(path).Equals(".cmd", StringComparison.OrdinalIgnoreCase);

    private static List<string> GetExpectedWindowPaths(string path)
    {
        var extension = System.IO.Path.GetExtension(path);
        if (extension.Equals(".bat", StringComparison.OrdinalIgnoreCase) || extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase))
            return FindStartedExecutables(path);
        return [GetExpectedWindowPath(path)];
    }

    private static List<string> FindStartedExecutables(string scriptPath)
    {
        var matches = new List<string>();
        var currentDirectory = System.IO.Path.GetDirectoryName(Normalize(scriptPath)) ?? Environment.CurrentDirectory;
        try
        {
            foreach (var rawLine in File.ReadLines(scriptPath))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('@')) line = line[1..].TrimStart();

                var cdMatch = Regex.Match(line, "^(?:cd|chdir)\\s+(?:/d\\s+)?(?:\"(?<quoted>[^\"]+)\"|(?<plain>.+))$", RegexOptions.IgnoreCase);
                if (cdMatch.Success)
                {
                    var directory = Environment.ExpandEnvironmentVariables(cdMatch.Groups["quoted"].Success ? cdMatch.Groups["quoted"].Value : cdMatch.Groups["plain"].Value.Trim());
                    if (!System.IO.Path.IsPathRooted(directory)) directory = System.IO.Path.Combine(currentDirectory, directory);
                    directory = Normalize(directory);
                    if (Directory.Exists(directory)) currentDirectory = directory;
                    continue;
                }

                var startMatch = Regex.Match(line, "^start\\b(?<tail>.*)$", RegexOptions.IgnoreCase);
                if (!startMatch.Success) continue;
                var command = GetStartCommand(startMatch.Groups["tail"].Value);
                if (string.IsNullOrWhiteSpace(command) || !System.IO.Path.GetExtension(command).Equals(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                command = Environment.ExpandEnvironmentVariables(command);
                var executable = System.IO.Path.IsPathRooted(command) ? command : System.IO.Path.Combine(currentDirectory, command);
                if (!File.Exists(executable)) executable = FindOnPath(command) ?? executable;
                if (File.Exists(executable)) matches.Add(Normalize(executable));
            }
        }
        catch (Exception ex) { Diagnostics.Log(ex); }
        return matches;
    }

    private static string GetStartCommand(string tail)
    {
        tail = tail.TrimStart();
        while (tail.StartsWith('/'))
        {
            var space = tail.IndexOfAny([' ', '\t']);
            if (space < 0) return "";
            var option = tail[..space];
            tail = tail[(space + 1)..].TrimStart();
            if (option.Equals("/d", StringComparison.OrdinalIgnoreCase) && tail.Length > 0)
            {
                if (tail[0] == '"')
                {
                    var end = tail.IndexOf('"', 1);
                    if (end >= 0) tail = tail[(end + 1)..].TrimStart();
                }
                else
                {
                    var end = tail.IndexOfAny([' ', '\t']);
                    tail = end < 0 ? "" : tail[(end + 1)..].TrimStart();
                }
            }
        }

        if (tail.Length == 0) return "";
        if (tail[0] == '"')
        {
            var end = tail.IndexOf('"', 1);
            if (end < 0) return "";
            var first = tail[1..end];
            if (first.Length > 0 && System.IO.Path.GetExtension(first).Equals(".exe", StringComparison.OrdinalIgnoreCase)) return first;
            tail = tail[(end + 1)..].TrimStart(); // start treats a first quoted argument as the window title
            if (tail.Length == 0) return "";
            if (tail[0] == '"')
            {
                end = tail.IndexOf('"', 1);
                return end > 0 ? tail[1..end] : "";
            }
        }
        var separator = tail.IndexOfAny([' ', '\t']);
        return separator < 0 ? tail : tail[..separator];
    }

    private static string? FindOnPath(string fileName)
    {
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = System.IO.Path.Combine(directory.Trim('"'), fileName);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    private static string GetExpectedWindowPath(string path)
    {
        if (!System.IO.Path.GetExtension(path).Equals(".lnk", StringComparison.OrdinalIgnoreCase)) return Normalize(path);
        object? shell = null;
        object? shortcut = null;
        try
        {
            var shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null) return Normalize(path);
            shell = Activator.CreateInstance(shellType);
            if (shell is null) return Normalize(path);
            dynamic automation = shell;
            shortcut = automation.CreateShortcut(path);
            dynamic link = shortcut;
            string target = link.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? Normalize(path) : Normalize(target);
        }
        catch (Exception ex) { Diagnostics.Log(ex); return Normalize(path); }
        finally
        {
            if (shortcut is not null && Marshal.IsComObject(shortcut)) Marshal.FinalReleaseComObject(shortcut);
            if (shell is not null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell);
        }
    }
}
