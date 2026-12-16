using System.Windows;
using System.Windows.Interop;
using GrawlixUtility;
using TextBox = System.Windows.Controls.TextBox;

// Optional interactive test. Keep the editor and search window in this test
// process and never send input unless our disposable editor owns the focus.
internal sealed class QuickInsertEditorCheck : System.Windows.Application
{
    internal bool Passed { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        foreach (var key in new[] { "Canvas", "Panel", "PanelRaised", "Stroke" })
            Resources[key] = System.Windows.Media.Brushes.Black;
        foreach (var key in new[] { "TextMain", "TextMuted", "Accent" })
            Resources[key] = System.Windows.Media.Brushes.White;
        Ui.Apply(false);
        var editor = new TextBox { AcceptsReturn = true };
        var host = new Window { Content = editor, Width = 440, Height = 140, Title = "Grawlix • Quick Insert test" };
        host.Show();
        editor.Focus();
        await Task.Delay(150);
        var handle = new WindowInteropHelper(host).Handle;
        var thread = KeyboardNative.GetWindowThreadProcessId(handle, out uint pid);
        var target = new InsertTarget(handle, handle, thread, pid, new(250, 180, 1, 16));
        var snippet = new Snippet("example", "Hello ž");
        var options = new ExpansionOptions { Snippets = [snippet] };
        var rules = new ExpansionRules(options);
        var popup = new QuickInsertWindow(InsertResult.Create(options, [], DateTime.Now), target.Anchor);
        popup.Show();
        await Task.Delay(150);
        Console.WriteLine($"Picker active: {popup.IsActive}, search focused: {popup.Query.IsKeyboardFocused}");
        if (popup.IsActive && popup.Query.IsKeyboardFocused && !target.Insert("wrong", rules))
        {
            popup.Query.Text = "exm";
            bool restored = false;
            popup.Finished += selected => restored = selected == snippet && target.Restore(new WindowInteropHelper(popup).Handle);
            var enter = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                PresentationSource.FromVisual(popup), 0, System.Windows.Input.Key.Enter)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
            popup.Query.RaiseEvent(enter);
            await Task.Delay(50);
            Console.WriteLine($"Restored: {restored}, editor active: {host.IsActive}, focused: {editor.IsKeyboardFocused}");
            if (restored && host.IsActive && editor.IsKeyboardFocused && target.Insert(snippet.Text, rules))
            {
                await Task.Delay(150);
                Passed = editor.Text == snippet.Text;
            }
        }
        Console.WriteLine(Passed ? "PASS focused editor insertion" : "Editor activation or insertion failed");
        Shutdown();
    }
}
