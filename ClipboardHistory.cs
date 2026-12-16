using System.Windows.Media.Imaging;

namespace GrawlixUtility;

public sealed record ClipboardOptions
{
    public bool Enabled { get; init; }
    public string Exclusions { get; init; } = "1Password.exe, Bitwarden.exe, KeePass.exe, KeePassXC.exe";
    public int ExpiryMinutes { get; init; } = 60;
}

internal sealed class Clip
{
    public string? Text { get; }
    public BitmapSource? Image { get; }
    public DateTime Captured { get; internal set; }
    public bool Pinned { get; internal set; }
    public string Preview => Text is string text ? text[..Math.Min(256, text.Length)].ReplaceLineEndings(" ") :
        $"{Image!.PixelWidth} × {Image.PixelHeight}";
    public string PreviewText => Text is { Length: > 8192 } ? Text[..8192] + "…" : Text ?? "";
    public string Time => Captured.ToLocalTime().ToString("t");
    public string Label => (Pinned ? "★  " : "") + Time;
    internal long Bytes => Image == null ? 2L * Text!.Length : 4L * Image.PixelWidth * Image.PixelHeight;

    internal Clip(string text) => Text = text;
    internal Clip(BitmapSource image) => Image = image;
}

internal sealed class ClipboardHistory
{
    internal const int Limit = 100, MaxText = 256 * 1024;
    internal const long MaxBytes = 64L * 1024 * 1024;
    private readonly List<Clip> _items = [];
    internal IReadOnlyList<Clip> Items => _items;

    internal bool Add(Clip item, DateTime now)
    {
        if (item.Text is { Length: 0 or > MaxText } || item.Bytes > MaxBytes) return false;
        if (item.Text != null && _items.Find(c => c.Text == item.Text) is { } duplicate)
        {
            _items.Remove(duplicate);
            item = duplicate;
        }
        long bytes = _items.Sum(c => c.Bytes) + item.Bytes;
        if (_items.Where(c => c.Pinned).Sum(c => c.Bytes) + item.Bytes > MaxBytes ||
            _items.Count(c => c.Pinned) >= Limit) return false;
        while (_items.Count >= Limit || bytes > MaxBytes)
        {
            int last = _items.FindLastIndex(c => !c.Pinned);
            bytes -= _items[last].Bytes;
            _items.RemoveAt(last);
        }
        item.Captured = now;
        _items.Insert(0, item);
        return true;
    }

    internal List<Clip> Search(string query) => _items.Where(c =>
        string.IsNullOrWhiteSpace(query) || (c.Text ?? c.Preview).Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(c => c.Pinned).ToList();

    internal bool Expire(DateTime now, int minutes) => minutes > 0 &&
        _items.RemoveAll(c => !c.Pinned && now - c.Captured >= TimeSpan.FromMinutes(minutes)) > 0;
    internal void Remove(Clip item) => _items.Remove(item);
    internal void Clear() => _items.Clear();
}
