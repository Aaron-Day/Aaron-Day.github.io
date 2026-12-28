using MovieLibrary.GamesImport;
using SkiaSharp;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// What protects the committed box art from the tool that wrote it. Everything runs in temporary directories,
/// and no case makes a request: each download is either seeded already or has a URL that cannot be requested.
/// </summary>
public sealed class BoxImagesTests : IDisposable
{
    private const string Url = "unrequestable-url";

    private readonly string root = Directory.CreateTempSubdirectory("boximages-").FullName;

    private string Downloads => Path.Combine(root, "downloads");
    private string Tile => Path.Combine(root, "wwwroot", "img", "games", "a.webp");
    private string Full => Path.Combine(root, "wwwroot", "img", "games", "full", "a.webp");

    public void Dispose() => Directory.Delete(root, recursive: true);

    private Task<int> RunAsync(string url, bool overwrite) =>
        BoxImages.RunAsync([("a", url)], Path.Combine(root, "wwwroot"), Downloads, overwrite);

    private void SeedDownload(string url)
    {
        Directory.CreateDirectory(Downloads);
        using var bitmap = new SKBitmap(8, 4);
        bitmap.Erase(SKColors.Red);
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(Path.Combine(Downloads, BoxImages.DownloadName("a", url)), png.ToArray());
    }

    private static void Seed(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "the owner's art");
    }

    [Fact]
    public async Task ExistingImagesAreLeftAsTheyAre()
    {
        SeedDownload(Url);
        Seed(Tile);
        Seed(Full);

        Assert.Equal(0, await RunAsync(Url, overwrite: false));

        Assert.Equal("the owner's art", File.ReadAllText(Tile));
        Assert.Equal("the owner's art", File.ReadAllText(Full));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHandleWithOnlyOneOfItsFilesIsLeftAsItIs(bool hasTile)
    {
        SeedDownload(Url);
        var (there, absent) = hasTile ? (Tile, Full) : (Full, Tile);
        Seed(there);

        await RunAsync(Url, overwrite: false);

        Assert.Equal("the owner's art", File.ReadAllText(there));
        Assert.False(File.Exists(absent));
    }

    [Fact]
    public async Task OverwriteReplacesBothImagesAndLeavesNoTemporaryFile()
    {
        SeedDownload(Url);
        Seed(Tile);
        Seed(Full);

        Assert.Equal(0, await RunAsync(Url, overwrite: true));

        Assert.Equal("RIFF"u8.ToArray(), File.ReadAllBytes(Tile)[..4]);
        Assert.Equal("RIFF"u8.ToArray(), File.ReadAllBytes(Full)[..4]);
        Assert.Empty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ADownloadMadeForAnotherUrlIsNotReused()
    {
        SeedDownload(Url);

        Assert.Equal(2, await RunAsync("a-changed-url", overwrite: false));

        Assert.False(File.Exists(Tile));
        Assert.False(File.Exists(Full));
    }
}
