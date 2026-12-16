using System.Diagnostics;
using System.Windows;

namespace GrawlixUtility;

public partial class App : System.Windows.Application
{
    private EventWaitHandle? _activation;
    private RegisteredWaitHandle? _listener;

    internal static void StartReplacement()
    {
        var executable = System.IO.Path.Combine(AppContext.BaseDirectory, "GrawlixUtility.exe");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        start.ArgumentList.Add("--restart-after");
        start.ArgumentList.Add(Environment.ProcessId.ToString());
        using var replacement = Process.Start(start) ?? throw new InvalidOperationException(
            Ui.Text("Could not start Grawlix Utility.", "Nepodarilo sa spustiť Grawlix Utility."));
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Wait for settings, hooks and the single-instance event to be released.
        if (e.Args is ["--restart-after", var id] && int.TryParse(id, out int pid) && pid > 0 && pid != Environment.ProcessId)
        {
            try
            {
                using var previous = Process.GetProcessById(pid);
                // A stale PID must not block startup indefinitely. The instance
                // event below still arbitrates ownership if the wait times out.
                previous.WaitForExit(30000);
            }
            catch (ArgumentException) { } // The previous process already exited.
            catch (InvalidOperationException ex) { Diagnostics.Log(ex); }
            catch (System.ComponentModel.Win32Exception ex) { Diagnostics.Log(ex); }
        }
        // The named event also queues activation while the first window is loading.
        _activation = new EventWaitHandle(false, EventResetMode.AutoReset,
            @"Local\GrawlixUtility.Activate", out bool firstInstance);
        if (!firstInstance)
        {
            _activation.Set();
            Shutdown();
            return;
        }

        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        _listener = ThreadPool.RegisterWaitForSingleObject(_activation, (_, _) =>
            Dispatcher.InvokeAsync(window.RestoreFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _listener?.Unregister(null);
        _activation?.Dispose();
        base.OnExit(e);
    }
}
