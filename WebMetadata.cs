using System.Buffers;
using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace GrawlixUtility;

internal static class WebMetadata
{
    private static readonly HttpClient Client = new();
    private static readonly SemaphoreSlim Slots = new(4);
    private static readonly TimeSpan CacheLifetime = TimeSpan.FromDays(7);
    private const int TitleLimit = 128 * 1024, IconLimit = 512 * 1024;

    private static string CachePath(string key, string folder, string extension)
    {
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(SettingsStore.Local, "GrawlixUtility", folder, hash + extension);
    }

    private static class Pending<T> where T : class
    {
        internal static readonly ConcurrentDictionary<string, Lazy<Task<T?>>> Reads = new(StringComparer.OrdinalIgnoreCase);
    }

    internal static Task<T?> CachedAsync<T>(string path, int limit, Func<byte[], T?> decode,
        Func<Task<(byte[] Bytes, T Value)?>> fetch) where T : class
    {
        // Pages on the same origin share a favicon. Only the winning lazy task
        // gets a download slot, and only that task removes its pending entry.
        return Pending<T>.Reads.GetOrAdd(path, _ => new Lazy<Task<T?>>(Load)).Value;

        async Task<T?> Load()
        {
            try { return await ReadOrFetchAsync(path, limit, decode, fetch).ConfigureAwait(false); }
            finally { Pending<T>.Reads.TryRemove(path, out _); }
        }
    }

    private static async Task<T?> ReadOrFetchAsync<T>(string path, int limit, Func<byte[], T?> decode,
        Func<Task<(byte[] Bytes, T Value)?>> fetch) where T : class
    {
        await Slots.WaitAsync().ConfigureAwait(false);
        try
        {
            T? stale = null;
            try
            {
                var file = new FileInfo(path);
                if (file.Exists && file.Length > 0 && file.Length <= limit)
                {
                    stale = decode(await File.ReadAllBytesAsync(path).ConfigureAwait(false));
                    if (stale is not null && DateTime.UtcNow - file.LastWriteTimeUtc < CacheLifetime) return stale;
                }
            }
            catch (Exception ex) { Diagnostics.Log(ex); }
            try
            {
                if (await fetch().ConfigureAwait(false) is not { } result) return stale;
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        await File.WriteAllBytesAsync(temporary, result.Bytes).ConfigureAwait(false);
                        File.Move(temporary, path, overwrite: true);
                    }
                    finally { File.Delete(temporary); }
                }
                catch (Exception ex) { Diagnostics.Log(ex); }
                return result.Value;
            }
            catch (Exception ex) { Diagnostics.Log(ex); return stale; }
        }
        finally { Slots.Release(); }
    }

    internal static async Task<byte[]> ReadLimitedAsync(Stream stream, int limit, bool prefix, CancellationToken token)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(limit);
        try
        {
            var length = await stream.ReadAtLeastAsync(buffer.AsMemory(0, limit), limit, false, token).ConfigureAwait(false);
            if (!prefix && length == limit && await stream.ReadAsync(new byte[1], token).ConfigureAwait(false) != 0)
                throw new InvalidDataException("Icon exceeds download limit.");
            return buffer[..length];
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static async Task<byte[]> DownloadAsync(Uri uri, bool title)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        using var response = await Client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        if (!title && response.Content.Headers.ContentLength > IconLimit) throw new InvalidDataException();
        using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        var bytes = await ReadLimitedAsync(stream, title ? TitleLimit : IconLimit, title, timeout.Token).ConfigureAwait(false);
        if (title && response.Content.Headers.ContentType?.CharSet is { } charset)
            return Encoding.Convert(Encoding.GetEncoding(charset.Trim('"')), Encoding.UTF8, bytes);
        return bytes;
    }

    internal static string? ParseTitle(string html)
    {
        var match = Regex.Match(html, @"<title\b[^>]*>(.*?)</title\s*>",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.NonBacktracking);
        if (!match.Success) return null;
        var title = System.Net.WebUtility.HtmlDecode(Regex.Replace(match.Groups[1].Value, "<[^>]+>", " ", RegexOptions.NonBacktracking));
        return Regex.Replace(title, @"\s+", " ").Trim();
    }

    public static Task<string?> TitleAsync(Uri uri) =>
        CachedAsync(CachePath(uri.AbsoluteUri, "title-cache", ".txt"), TitleLimit, b => Encoding.UTF8.GetString(b), async () =>
        {
            var title = ParseTitle(Encoding.UTF8.GetString(await DownloadAsync(uri, true).ConfigureAwait(false)));
            return string.IsNullOrEmpty(title) ? null : (Encoding.UTF8.GetBytes(title), title);
        });

    private static BitmapImage DecodeIcon(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.DecodePixelWidth = 32;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static Task<BitmapImage?> IconAsync(Uri uri) =>
        CachedAsync(CachePath(uri.GetLeftPart(UriPartial.Authority), "favicon-cache", ".img"), IconLimit, DecodeIcon, async () =>
        {
            foreach (var name in new[] { "/favicon.ico", "/favicon.png" })
            {
                try
                {
                    var bytes = await DownloadAsync(new Uri(uri, name), false).ConfigureAwait(false);
                    return (bytes, DecodeIcon(bytes));
                }
                catch (Exception ex) { Diagnostics.Log(ex); }
            }
            return null;
        });
}
