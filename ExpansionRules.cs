namespace GrawlixUtility;

public sealed record Snippet(string Key, string Text, string Folder = "")
{
    internal string Expand(DateTime now) => Text.Replace("{date}", now.ToString("dd.MM.yyyy"))
        .Replace("{time}", now.ToString("HH':'mm")).ReplaceLineEndings("\r");
}

public sealed record ExpansionOptions
{
    public bool Enabled { get; init; }
    public bool QuickInsertEnabled { get; init; }
    public string QuickInsertHotkey { get; init; } = "Ctrl + Space";
    public string Prefix { get; init; } = "%";
    public bool AfterSpace { get; init; }
    public string Exclusions { get; init; } = "";
    public List<Snippet> Snippets { get; init; } = [];
    public List<string> Folders { get; init; } = [];

    internal ExpansionOptions ChangeFolder(string? oldName, string? newName)
    {
        if (newName != null && (string.IsNullOrWhiteSpace(newName) ||
            Folders.Any(f => f != oldName && string.Equals(f, newName, StringComparison.OrdinalIgnoreCase))))
            throw new ArgumentException(Ui.Text("Choose a unique folder name.", "Zadajte jedinečný názov priečinka."));
        var folders = Folders.ToList();
        if (oldName == null) folders.Add(newName!);
        else if (newName == null) folders.Remove(oldName);
        else folders[folders.IndexOf(oldName)] = newName;
        return this with
        {
            Folders = folders,
            Snippets = Snippets.Select(s => s.Folder == oldName ? s with { Folder = newName ?? "" } : s).ToList()
        };
    }

    internal IEnumerable<Snippet> InFolder(string? folder) =>
        Snippets.Where(s => folder == null || s.Folder == folder);
}

internal sealed class ExpansionRules
{
    private sealed class Node
    {
        internal readonly Dictionary<char, Node> Next = [];
        internal Snippet? Match;
    }

    private readonly Node _root = new();
    private Node _current;
    private readonly ExpansionOptions _options;
    private readonly HashSet<string> _excluded;

    internal ExpansionRules(ExpansionOptions options)
    {
        _current = _root;
        _options = options;
        if (options.Prefix.Length is < 1 or > 4 || options.Prefix.Any(c => !char.IsPunctuation(c) && !char.IsSymbol(c)))
            throw new ArgumentException(Ui.Text("Use 1–4 punctuation marks or symbols as the prefix.", "Ako predponu použite 1 až 4 symboly alebo interpunkčné znamienka."));
        _excluded = options.Exclusions.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in options.Snippets)
        {
            if (item is null || item.Key.Length is < 1 or > 40 || item.Key.Any(c => !char.IsLetterOrDigit(c) && c is not ('_' or '-')) ||
                string.IsNullOrEmpty(item.Text) || item.Text.Length > 4096)
                throw new ArgumentException(Ui.Text("Enter a name (letters, digits, _ or -) and replacement text.", "Zadajte názov (písmená, číslice, _ alebo -) a text náhrady."));
            var node = _root;
            foreach (char c in options.Prefix + item.Key)
            {
                if (!options.AfterSpace && node.Match != null) throw Overlap();
                if (!node.Next.TryGetValue(c, out var next)) node.Next[c] = next = new();
                node = next;
            }
            if (node.Match != null)
                throw new ArgumentException(Ui.Text("This shortcut already exists.", "Táto skratka už existuje."));
            if (!options.AfterSpace && node.Next.Count != 0) throw Overlap();
            node.Match = item;
        }
    }

    private static ArgumentException Overlap() => new(Ui.Text(
        "One shortcut starts with another. Enable expansion after Space or rename it.",
        "Jedna skratka začína inou. Zapnite rozbalenie po medzere alebo ju premenujte."));

    private static string ProcessName(string name) => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    internal bool Excludes(string process) => _excluded.Contains(ProcessName(process));
    internal bool HasExclusions => _excluded.Count != 0;
    internal bool Pending => _current != _root;
    internal char PrefixStart => _options.Prefix[0];
    internal void Reset() => _current = _root;

    // Keep only a position in the configured shortcuts, never a buffer of typed text.
    internal (int Erase, string Text)? Feed(char c, DateTime now)
    {
        Snippet? match;
        if (_options.AfterSpace && c == ' ') match = _current.Match;
        else
        {
            _current = _current.Next.GetValueOrDefault(c) ?? _root.Next.GetValueOrDefault(c) ?? _root;
            match = _options.AfterSpace ? null : _current.Match;
            if (match == null) return null;
        }
        Reset();
        if (match == null) return null;
        // The hook consumes the last key (or Space) before it reaches the target.
        return (_options.Prefix.Length + match.Key.Length - (_options.AfterSpace ? 0 : 1), match.Expand(now));
    }
}
