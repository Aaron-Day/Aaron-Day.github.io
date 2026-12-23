using System.Text.Json.Serialization;
using MovieLibrary.Core.Caching;
using MovieLibrary.Enrich.Caching;

namespace MovieLibrary.Core.Tests;

/// <summary>
/// A payload write is atomic: a write that is cancelled part-way leaves the ORIGINAL file, whole and readable, and no
/// temporary file behind. The backfill writes ~1,600 payloads in one command the owner is likely to interrupt, and a
/// truncated payload made every later pass throw reading it.
/// </summary>
public class CacheStoreAtomicWriteTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ml-atomic-" + Guid.NewGuid());

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { /* best effort */ } }

    /// <summary>Cancels the token the moment the serializer reaches it, which is INSIDE the write.</summary>
    internal sealed class CancelsMidWrite : JsonConverter<string>
    {
        public static CancellationTokenSource? Source;

        public override string Read(ref System.Text.Json.Utf8JsonReader reader, Type t, System.Text.Json.JsonSerializerOptions o)
            => reader.GetString()!;

        public override void Write(System.Text.Json.Utf8JsonWriter writer, string value, System.Text.Json.JsonSerializerOptions o)
        {
            Source!.Cancel();
            writer.WriteStringValue(value);
        }
    }

    public sealed record Big(
        [property: JsonConverter(typeof(CancelsMidWrite))] string Trigger, IReadOnlyList<string> Filler);

    public sealed record Small(string Name);

    private static Big Large() => new("go", [.. Enumerable.Range(0, 400).Select(i => new string((char)('a' + i % 26), 1000))]);

    [Fact]
    public async Task AWriteCancelledMidSerializeLeavesTheOriginalIntactAndNoTempFile()
    {
        var store = new CacheStore(_dir);
        await store.WritePayloadAsync("movies/1.json", new Small("original"), CancellationToken.None);

        using var cts = new CancellationTokenSource();
        CancelsMidWrite.Source = cts;
        var ex = await Record.ExceptionAsync(() => store.WritePayloadAsync("movies/1.json", Large(), cts.Token));

        Assert.IsAssignableFrom<OperationCanceledException>(ex);
        Assert.True(cts.IsCancellationRequested);
        var read = await store.ReadPayloadAsync<Small>("movies/1.json", CancellationToken.None);
        Assert.Equal("original", read!.Name);
        Assert.Equal(["1.json"], Directory.GetFiles(Path.Combine(_dir, "movies")).Select(Path.GetFileName));
    }

    [Fact]
    public async Task ACancelledFirstWriteLeavesNoFileAtAll()
    {
        var store = new CacheStore(_dir);

        using var cts = new CancellationTokenSource();
        CancelsMidWrite.Source = cts;
        await Record.ExceptionAsync(() => store.WritePayloadAsync("movies/2.json", Large(), cts.Token));

        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "movies")));
        Assert.Null(await store.ReadPayloadAsync<Small>("movies/2.json", CancellationToken.None));
    }

    [Fact]
    public async Task ASuccessfulWriteReplacesTheFileAndLeavesNothingBeside()
    {
        var store = new CacheStore(_dir);
        await store.WritePayloadAsync("tv/9/series.json", new Small("one"), CancellationToken.None);
        await store.WritePayloadAsync("tv/9/series.json", new Small("two"), CancellationToken.None);

        Assert.Equal("two", (await store.ReadPayloadAsync<Small>("tv/9/series.json", CancellationToken.None))!.Name);
        Assert.Equal(["series.json"], Directory.GetFiles(Path.Combine(_dir, "tv", "9")).Select(Path.GetFileName));
    }
}
