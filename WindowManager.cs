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
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hwnd);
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

    internal sealed record FoundWindow(IntPtr Handle, string Path, string Title);
    internal sealed record Target(ExecutableEntry App, List<string> Paths)
    {
        public int Count => Math.Max(1, App.Windows.Count);
        public bool Script => IsBatchScript(App.Path);
    }

    private const int CloseChecks = 40, CloseIntervalMs = 125, PollMs = 250, LaunchLimit = 4;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(12);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hwnd);

    public static async Task CloseAllOtherWindowsAsync(uint currentProcessId, Action<string> status)
    {
        var windowsToClose = new List<IntPtr>();
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            if (pid == currentProcessId) return true;
            var className = new StringBuilder(256);
            GetClassName(hwnd, className, className.Capacity);
            if (className.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return true;
            windowsToClose.Add(hwnd);
            return true;
        }, IntPtr.Zero);

        status($"Closing {windowsToClose.Count} other windows…");
        foreach (var hwnd in windowsToClose) PostMessage(hwnd, WmClose, IntPtr.Zero, IntPtr.Zero);
        for (var attempt = 0; attempt < CloseChecks; attempt++)
        {
            if (windowsToClose.All(hwnd => !IsWindow(hwnd) || !IsWindowVisible(hwnd))) break;
            await Task.Delay(CloseIntervalMs);
        }

        var remaining = windowsToClose.Count(hwnd => IsWindow(hwnd) && IsWindowVisible(hwnd));
        if (remaining > 0) status($"{remaining} window(s) stayed open; restoring layout…");
    }

    private static List<FoundWindow> Enumerate(List<Target> targets)
    {
        var found = new List<FoundWindow>();
        var paths = new Dictionary<uint, string?>();
        var expected = targets.SelectMany(t => t.Paths).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var title = new StringBuilder(512);
        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            GetWindowThreadProcessId(hwnd, out var pid);
            try
            {
                if (!paths.TryGetValue(pid, out var path)) paths[pid] = path = GetProcessPath(pid);
                if (path is null || !MatchesExpectedPath(expected, path)) return true;
                title.Clear();
                GetWindowText(hwnd, title, title.Capacity);
                found.Add(new(hwnd, path, title.ToString()));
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

    private static string? GetProcessPath(uint processId)
    {
        var process = OpenProcess(ProcessQueryLimitedInformation, false, processId);
        if (process != IntPtr.Zero)
        {
            try
            {
                var buffer = new StringBuilder(32768);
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
    {
        var result = targets.ToDictionary(t => t, _ => new List<FoundWindow>());
        var candidates = windows.Select(w => (Window: w, Options: targets
            .Where(t => MatchesExpectedPath(t.Paths, w.Path)).ToList())).ToList();
        bool Named(Target t, FoundWindow w) => w.Title.Contains(t.App.Name, StringComparison.OrdinalIgnoreCase);
        foreach (var (window, options) in candidates.OrderByDescending(c => c.Options.Any(t => Named(t, c.Window))))
        {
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
        return Assign(targets, Enumerate(targets), true).ToDictionary(pair => Normalize(pair.Key.App.Path),
            pair => pair.Value.Select(w => CaptureRect(w.Handle)).OfType<WindowRect>().ToList(), StringComparer.OrdinalIgnoreCase);
    }

    private static async Task<string?> LaunchAsync(Target target, int missing, SemaphoreSlim slots)
    {
        if (missing <= 0) return null;
        if (!File.Exists(target.App.Path)) return $"Could not launch {target.App.Name}: file unavailable.";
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
        catch (Exception ex) { return $"Could not launch {target.App.Name}: {ex.Message}"; }
        finally { slots.Release(); }
    }

    public static async Task RestoreAsync(Profile profile, Action<string> status)
    {
        var targets = profile.Applications.Select(a => new Target(a, GetExpectedWindowPaths(a.Path))).ToList();
        if (targets.Count == 0) { status("Add an application first."); return; }
        status($"Restoring {profile.Name}...");
        var initial = Enumerate(targets);
        var beforeLaunch = initial.Select(w => w.Handle).ToHashSet();
        var matches = Assign(targets, initial, false, beforeLaunch);
        using var slots = new SemaphoreSlim(LaunchLimit);
        var pending = targets.Where(t => matches[t].Count < t.Count).ToList();
        var errors = await Task.WhenAll(pending.Select(t => LaunchAsync(t, t.Count - matches[t].Count, slots)));
        var issues = errors.OfType<string>().ToList();
        var waiting = pending.Where((t, i) => errors[i] is null && t.Paths.Count > 0).ToList();
        var timer = Stopwatch.StartNew();
        while (waiting.Count > 0)
        {
            matches = Assign(targets, Enumerate(targets), false, beforeLaunch);
            if (waiting.All(t => matches[t].Count >= t.Count) || timer.Elapsed >= StartupTimeout) break;
            await Task.Delay(PollMs);
        }

        int moved = 0;
        foreach (var target in targets)
        {
            var windows = matches[target];
            if (waiting.Contains(target) && windows.Count < target.Count)
                issues.Add($"{target.App.Name}: found {windows.Count} of {target.Count} windows");
            if (target.Paths.Count == 0 && target.App.Windows.Count > 0)
                issues.Add($"{target.App.Name}: could not determine script targets");
            foreach (var (window, rect) in windows.Zip(target.App.Windows))
            {
                if (Position(window.Handle, rect)) moved++;
                else issues.Add($"Could not position {target.App.Name}");
            }
        }
        status(issues.Count > 0 ? string.Join("; ", issues) : $"Restored {profile.Name}. Positioned {moved} windows.");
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

    private static bool Position(IntPtr handle, WindowRect saved)
    {
        var screens = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary);
        var rect = Fit(saved, screens.Select(s => saved.Maximized ? s.Bounds : s.WorkingArea).ToArray());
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

    private static bool MatchesExpectedPath(IEnumerable<string> expectedPaths, string actualPath)
    {
        if (!System.IO.Path.IsPathRooted(actualPath))
            return expectedPaths.Any(p => System.IO.Path.GetFileName(p).Equals(actualPath, StringComparison.OrdinalIgnoreCase));
        return expectedPaths is HashSet<string> set ? set.Contains(actualPath)
            : expectedPaths.Contains(actualPath, StringComparer.OrdinalIgnoreCase);
    }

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
