using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace MovieLibrary.GamesImport;

/// <summary>
/// Copies each game's box art into the site at two sizes: a tile thumbnail and a capped full-page copy.
/// </summary>
/// <remarks>
/// <b>One-off, by hand, output committed.</b> No build step runs this. The images sit on third-party hosts,
/// most of them one S3 bucket belonging to a company that is gone, so the committed files may one day be the
/// only copies there are.
///
/// <b>So an existing file is not replaced unless asked.</b> A source that is gone cannot be fetched again, and a
/// host that now answers with something else would put that in place of the box art. A handle with either of its
/// two files is left alone, without a request. That includes a handle with only one of them, because completing
/// it from a new download could pair two different pictures.
///
/// <b>The downloads are untrusted.</b> They go to the directory the caller names, which should be outside the
/// project; nothing here checks that it is. The format is
/// read from the bytes, never from the URL or the Content-Type header; only JPEG, PNG and WebP are decoded; and every output is re-encoded from pixels, so nothing else in a download reaches the repository.
///
/// <b>Neither size is padded.</b> Each keeps the box's own aspect ratio, and a source smaller than a cap is
/// not enlarged, so the files have differing dimensions. A tile that wants a square box gets one from CSS.
/// </remarks>
internal static class BoxImages
{
    private const int TileEdge = 342;
    private const int FullEdge = 1200;
    private const int TileQuality = 82;
    private const int FullQuality = 75;
    private const long MaxDownloadBytes = 20 * 1024 * 1024;
    private const long MaxPixels = 50_000_000;

    public static async Task<int> RunAsync(
        IReadOnlyList<(string Handle, string Url)> boxes, string wwwroot, string downloadDir, bool overwrite)
    {
        var tileDir = Path.Combine(wwwroot, "img", "games");
        var fullDir = Path.Combine(tileDir, "full");
        Directory.CreateDirectory(fullDir);
        Directory.CreateDirectory(downloadDir);

        var requested = boxes.Count;
        if (!overwrite)
        {
            boxes = [.. boxes.Where(b => !File.Exists(Path.Combine(tileDir, $"{b.Handle}.webp"))
                                         && !File.Exists(Path.Combine(fullDir, $"{b.Handle}.webp")))];

            if (boxes.Count < requested)
                Console.Error.WriteLine(
                    $"{requested - boxes.Count} games already have a box image, and those files were left as they "
                    + "are. These images cannot be fetched again if their source is gone, and a host that now "
                    + "answers with something else would replace the art. To replace them anyway, add --overwrite.");
        }

        var failed = await FetchAsync(boxes, downloadDir);
        var formats = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var transparent = new List<string>();

        foreach (var (handle, url) in boxes.Where(b => !failed.ContainsKey(b.Handle)))
        {
            var download = Path.Combine(downloadDir, DownloadName(handle, url));
            using var image = Decode(await File.ReadAllBytesAsync(download), out var format, out var why);
            if (image is null)
            {
                failed[handle] = why;
                continue;
            }

            formats[format] = formats.GetValueOrDefault(format) + 1;
            if (HasTransparency(image)) transparent.Add(handle);

            // Both are encoded before either is written, so a failed encode leaves the pair as it was.
            using var full = Encode(image, FullEdge, FullQuality);
            using var tile = Encode(image, TileEdge, TileQuality);
            if (full is null || tile is null)
            {
                failed[handle] = "it could not be encoded as WebP";
                continue;
            }

            Write(full, Path.Combine(fullDir, $"{handle}.webp"), overwrite);
            Write(tile, Path.Combine(tileDir, $"{handle}.webp"), overwrite);
        }

        Console.WriteLine($"Source formats, read from the bytes: {string.Join(", ", formats.Select(f => $"{f.Key} {f.Value}"))}");
        Console.WriteLine($"Sources with transparent pixels: {transparent.Count}");
        Report("Tile", tileDir);
        Report("Full", fullDir);
        Console.WriteLine($"{boxes.Count - failed.Count} of {requested} box images written.");

        // Reported, never swallowed: a handle with no file needs the page's placeholder.
        foreach (var (handle, why) in failed.OrderBy(f => f.Key, StringComparer.Ordinal))
            Console.Error.WriteLine($"  no file: {handle} ({why})");

        return failed.Count == 0 ? 0 : 2;
    }

    /// <summary>
    /// The download's file name. It carries the URL as well as the handle, so a game whose image URL has changed
    /// is fetched again instead of being served the old download.
    /// </summary>
    internal static string DownloadName(string handle, string url) =>
        $"{handle}-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..16]}";

    /// <summary>
    /// One request per handle and URL not already in the download directory; a failure is recorded, not retried.
    /// </summary>
    private static async Task<Dictionary<string, string>> FetchAsync(
        IReadOnlyList<(string Handle, string Url)> boxes, string downloadDir)
    {
        using var http = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = MaxDownloadBytes,
        };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("BoxImageCopy/1.0");

        var failed = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();

        await Parallel.ForEachAsync(boxes, new ParallelOptions { MaxDegreeOfParallelism = 8 }, async (box, token) =>
        {
            var path = Path.Combine(downloadDir, DownloadName(box.Handle, box.Url));
            if (File.Exists(path)) return;

            try
            {
                var bytes = await http.GetByteArrayAsync(box.Url, token);
                await File.WriteAllBytesAsync(path + ".part", bytes, token);
                File.Move(path + ".part", path);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                          or InvalidOperationException or UriFormatException)
            {
                failed[box.Handle] = $"{ex.GetType().Name}: {ex.Message}";
            }
        });

        return new Dictionary<string, string>(failed);
    }

    /// <summary>
    /// The image as upright sRGB pixels, or null with the reason. A truncated or damaged file is refused rather
    /// than kept with its missing part blank.
    /// </summary>
    private static SKBitmap? Decode(byte[] bytes, out string format, out string why)
    {
        format = why = "";
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data);

        if (codec is null
            || codec.EncodedFormat is not (SKEncodedImageFormat.Jpeg or SKEncodedImageFormat.Png
                or SKEncodedImageFormat.Webp))
        {
            why = "the bytes are not a JPEG, PNG or WebP image";
            return null;
        }

        format = codec.EncodedFormat.ToString();
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        if ((long)width * height > MaxPixels)
        {
            why = $"{width}x{height} is over the pixel limit";
            return null;
        }

        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        var decoded = new SKBitmap(info);
        var result = codec.GetPixels(info, decoded.GetPixels());
        if (result != SKCodecResult.Success)
        {
            decoded.Dispose();
            why = $"decoding ended in {result}";
            return null;
        }

        return Upright(decoded, codec.EncodedOrigin);
    }

    /// <summary>Applies the camera orientation tag, which re-encoding would otherwise drop.</summary>
    private static SKBitmap Upright(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return source;

        float w = source.Width, h = source.Height;
        var turned = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop
            or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var matrix = origin switch
        {
            SKEncodedOrigin.TopRight => new SKMatrix(-1, 0, w, 0, 1, 0, 0, 0, 1),
            SKEncodedOrigin.BottomRight => new SKMatrix(-1, 0, w, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.BottomLeft => new SKMatrix(1, 0, 0, 0, -1, h, 0, 0, 1),
            SKEncodedOrigin.LeftTop => new SKMatrix(0, 1, 0, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightTop => new SKMatrix(0, -1, h, 1, 0, 0, 0, 0, 1),
            SKEncodedOrigin.RightBottom => new SKMatrix(0, -1, h, -1, 0, w, 0, 0, 1),
            _ => new SKMatrix(0, 1, 0, -1, 0, w, 0, 0, 1),
        };

        var target = new SKBitmap(source.Info.WithSize(turned ? source.Height : source.Width,
            turned ? source.Width : source.Height));
        using (var canvas = new SKCanvas(target))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.SetMatrix(matrix);
            canvas.DrawBitmap(source, 0, 0, SKSamplingOptions.Default);
        }

        source.Dispose();
        return target;
    }

    /// <summary>The image as WebP with its long edge capped, or null where the encoder gives nothing.</summary>
    private static SKData? Encode(SKBitmap source, int edge, int quality)
    {
        var scale = Math.Min(1d, (double)edge / Math.Max(source.Width, source.Height));
        var width = Math.Max(1, (int)Math.Round(source.Width * scale));
        var height = Math.Max(1, (int)Math.Round(source.Height * scale));

        // Halved until it is within reach of the target, because one large step would alias fine print.
        var current = source;
        while (current.Width >= width * 2 && current.Height >= height * 2)
            current = Replace(current, current.Width / 2, current.Height / 2,
                new SKSamplingOptions(SKFilterMode.Linear));
        if (current.Width != width || current.Height != height)
            current = Replace(current, width, height, new SKSamplingOptions(SKCubicResampler.Mitchell));

        var encoded = current.Encode(SKEncodedImageFormat.Webp, quality);
        if (current != source) current.Dispose();
        return encoded;

        SKBitmap Replace(SKBitmap from, int w, int h, SKSamplingOptions sampling)
        {
            var resized = from.Resize(from.Info.WithSize(w, h), sampling)
                ?? throw new InvalidOperationException($"Could not resize to {w}x{h}.");
            if (from != source) from.Dispose();
            return resized;
        }
    }

    /// <summary>
    /// Writes beside the target and then renames over it, so an interrupted write never leaves a partial image
    /// under the real name.
    /// </summary>
    private static void Write(SKData data, string path, bool overwrite)
    {
        var temporary = path + ".tmp";
        using (var file = File.Create(temporary))
            data.SaveTo(file);

        File.Move(temporary, path, overwrite);
    }

    private static bool HasTransparency(SKBitmap image)
    {
        var pixels = image.GetPixelSpan();
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] < 250) return true;
        return false;
    }

    private static void Report(string label, string directory)
    {
        var files = new DirectoryInfo(directory).GetFiles("*.webp");
        var largest = files.MaxBy(f => f.Length);
        Console.WriteLine(
            $"{label}: {files.Length} files, {files.Sum(f => f.Length):N0} bytes, "
            + $"largest {largest?.Name} at {largest?.Length ?? 0:N0} bytes.");
    }
}
