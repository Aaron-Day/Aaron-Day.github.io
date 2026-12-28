using System.Buffers.Binary;
using System.Security.Cryptography;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// The committed box images, checked from their bytes alone. It reads no catalogue, so it says nothing about
/// which games have an image: a game without art is legitimate.
/// </summary>
public sealed class GameImagesTests
{
    private const int TileEdge = 342;
    private const int FullEdge = 1200;

    private static string ImageRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MovieLibrary.slnx")))
            dir = dir.Parent;

        Assert.NotNull(dir);
        return Path.Combine(dir.FullName, "src", "MovieLibrary.Web", "wwwroot", "img", "games");
    }

    private static SortedDictionary<string, byte[]> Images(string directory) =>
        new(Directory.GetFiles(directory).ToDictionary(f => Path.GetFileName(f), File.ReadAllBytes),
            StringComparer.Ordinal);

    /// <summary>The canvas size from a WebP's first chunk, in any of the format's three layouts.</summary>
    private static (int Width, int Height)? Dimensions(byte[] b)
    {
        if (b.Length < 30) return null;

        return System.Text.Encoding.ASCII.GetString(b, 12, 4) switch
        {
            "VP8 " => (BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(26)) & 0x3FFF,
                       BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(28)) & 0x3FFF),
            "VP8L" => (1 + (int)(BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(21)) & 0x3FFF),
                       1 + (int)((BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(21)) >> 14) & 0x3FFF)),
            "VP8X" => (1 + (b[24] | b[25] << 8 | b[26] << 16), 1 + (b[27] | b[28] << 8 | b[29] << 16)),
            _ => null,
        };
    }

    [Fact]
    public void EveryBoxImageIsAWholeWebPWithinItsSizeAndPairedWithItsOtherSize()
    {
        var root = ImageRoot();
        var tiles = Images(root);
        var fulls = Images(Path.Combine(root, "full"));

        Assert.NotEmpty(tiles);
        Assert.Equal(tiles.Keys, fulls.Keys);

        var faults = new List<string>();
        foreach (var (name, tile) in tiles)
        {
            var sizes = new List<(int Width, int Height)>();
            foreach (var (label, bytes, edge) in new[] { ("tile", tile, TileEdge), ("full", fulls[name], FullEdge) })
            {
                if (bytes.Length < 12 || !bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8)
                    || !bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
                    faults.Add($"{label} {name}: not a WebP");
                else if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4)) + 8L != bytes.Length)
                    faults.Add($"{label} {name}: declared length does not match its size on disk");
                else if (Dimensions(bytes) is not { Width: > 0, Height: > 0 } size)
                    faults.Add($"{label} {name}: no readable dimensions");
                else if (Math.Max(size.Width, size.Height) > edge)
                    faults.Add($"{label} {name}: {size.Width}x{size.Height} is over {edge}");
                else
                    sizes.Add(size);
            }

            // Each side of each file was rounded to a whole pixel, so the tile's short side may differ from the
            // scaled full one by up to a pixel.
            if (sizes is [var small, var large])
            {
                var scale = (double)Math.Max(small.Width, small.Height) / Math.Max(large.Width, large.Height);
                if (Math.Abs(small.Width - large.Width * scale) > 1
                    || Math.Abs(small.Height - large.Height * scale) > 1)
                    faults.Add($"{name}: {small.Width}x{small.Height} and {large.Width}x{large.Height} differ in shape");
            }
        }

        // One placeholder served for many URLs shows up as the same bytes under many names.
        faults.AddRange(tiles.Select(i => (Name: $"tile {i.Key}", i.Value))
            .Concat(fulls.Select(i => (Name: $"full {i.Key}", i.Value)))
            .GroupBy(i => Convert.ToHexString(SHA256.HashData(i.Value)))
            .Where(g => g.Count() > 1)
            .Select(g => $"identical: {string.Join(", ", g.Select(i => i.Name))}"));

        Assert.True(faults.Count == 0, string.Join(Environment.NewLine, faults));
    }
}
