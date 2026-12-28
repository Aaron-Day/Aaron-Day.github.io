using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>The games' own map, and every walk of the maps that has to include it.</summary>
public class PreferenceStoreGameTests
{
    private const string Handle = "gloomhaven";

    private static async Task<(PreferenceStore Store, FakePreferenceStorage Storage)> LoadedAsync(string? saved = null)
    {
        var storage = new FakePreferenceStorage(saved);
        var store = new PreferenceStore(storage);
        await store.LoadAsync();

        return (store, storage);
    }

    [Fact]
    public async Task AGameIsFiledApartFromASeriesOfTheSameName()
    {
        var (store, storage) = await LoadedAsync();

        await store.SetFavoriteAsync(TitleKind.Game, "fargo", 0, true);
        await store.SetRatingAsync(TitleKind.Game, "fargo", 0, 8);

        var (reloaded, _) = await LoadedAsync(storage.Json);
        Assert.True(reloaded.IsFavorite(TitleKind.Game, "fargo"));
        Assert.Equal(8, reloaded.RatingOf(TitleKind.Game, "fargo"));
        Assert.False(reloaded.IsFavorite(TitleKind.Series, "fargo"));
        Assert.Null(reloaded.RatingOf(TitleKind.Series, "fargo"));
    }

    [Fact]
    public async Task ADocumentWithThreeMapsReadsAsHoldingNoGames()
    {
        const string three = "{\"v\":1,\"lists\":[],\"films\":{\"1-1\":{\"fav\":true}},\"series\":{},\"episodes\":{}}";
        var (store, _) = await LoadedAsync(three);

        Assert.True(store.IsFavorite(TitleKind.Film, "1-1"));
        Assert.False(store.IsFavorite(TitleKind.Game, Handle));

        var report = store.Inspect(three);
        Assert.Equal(ImportOutcome.Done, report.Outcome);
        Assert.Equal(0, report.Games);
    }

    [Theory]
    [InlineData(ImportMode.Merge)]
    [InlineData(ImportMode.Replace)]
    public async Task AnImportedGameScoreOffTheScaleIsDroppedAndTheStarKept(ImportMode mode)
    {
        var (store, _) = await LoadedAsync();

        var report = await store.ImportAsync(
            "{\"v\":1,\"games\":{\"gloomhaven\":{\"fav\":true,\"rate\":99}}}", mode);

        Assert.Equal(1, report.Games);
        Assert.Equal(1, report.DroppedRatings);
        Assert.True(store.IsFavorite(TitleKind.Game, Handle));
        Assert.Null(store.RatingOf(TitleKind.Game, Handle));
    }

    [Fact]
    public async Task AMergeKeepsBothSidesOfAGame()
    {
        var (store, _) = await LoadedAsync();
        await store.SetFavoriteAsync(TitleKind.Game, Handle, 0, true);

        await store.ImportAsync("{\"v\":1,\"games\":{\"gloomhaven\":{\"rate\":7}}}", ImportMode.Merge);

        Assert.True(store.IsFavorite(TitleKind.Game, Handle));
        Assert.Equal(7, store.RatingOf(TitleKind.Game, Handle));
    }

    [Fact]
    public async Task AListsCountAndItsDeleteReachTheGames()
    {
        var (store, _) = await LoadedAsync();
        var (_, list) = await store.CreateListAsync("Christmas");
        await store.SetMembershipAsync(TitleKind.Game, Handle, 0, list!.Id, true);

        Assert.Equal(1, store.CountIn(list.Id));

        await store.DeleteListAsync(list.Id);

        Assert.DoesNotContain(list.Id, store.Export(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMemberThisBuildDoesNotKnowSurvivesAnEdit()
    {
        var (store, storage) = await LoadedAsync("{\"v\":1,\"puzzles\":{\"a\":{\"fav\":true}}}");

        await store.SetFavoriteAsync(TitleKind.Game, Handle, 0, true);

        Assert.Contains("\"puzzles\":{\"a\":{\"fav\":true}}", storage.Json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ImportMode.Merge)]
    [InlineData(ImportMode.Replace)]
    public async Task AnImportedMemberThisBuildDoesNotKnowIsKept(ImportMode mode)
    {
        var (store, storage) = await LoadedAsync();

        await store.ImportAsync("{\"v\":1,\"puzzles\":{\"a\":{\"fav\":true}}}", mode);

        Assert.Contains("\"puzzles\":{\"a\":{\"fav\":true}}", storage.Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMergeAddsTheUnknownEntriesOnlyTheFileHasAndKeepsItsOwn()
    {
        var (store, storage) = await LoadedAsync("{\"v\":1,\"puzzles\":{\"a\":{\"n\":1}}}");

        await store.ImportAsync("{\"v\":1,\"puzzles\":{\"a\":{\"n\":2},\"b\":{\"n\":3}}}", ImportMode.Merge);

        Assert.Contains("\"a\":{\"n\":1}", storage.Json, StringComparison.Ordinal);
        Assert.Contains("\"b\":{\"n\":3}", storage.Json, StringComparison.Ordinal);
    }

    /// <remarks>A hand-edited file can do this. The merge has already changed the document by then.</remarks>
    [Fact]
    public async Task AnUnknownEntryNamedTwiceIsMergedAndSaved()
    {
        var (store, storage) = await LoadedAsync("{\"v\":1,\"puzzles\":{\"a\":{\"n\":1},\"a\":{\"n\":2}}}");

        await store.ImportAsync(
            "{\"v\":1,\"games\":{\"gloomhaven\":{\"rate\":7}},\"puzzles\":{\"b\":{\"n\":3},\"b\":{\"n\":4}}}",
            ImportMode.Merge);

        Assert.Contains("\"gloomhaven\"", storage.Json, StringComparison.Ordinal);
        Assert.Contains("\"a\":{\"n\":2}", storage.Json, StringComparison.Ordinal);
        Assert.Contains("\"b\":{\"n\":4}", storage.Json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ARefusedMergeLeavesNoUnknownMemberBehind()
    {
        var (store, storage) = await LoadedAsync();
        storage.Refuse = true;

        await Assert.ThrowsAsync<PreferenceStorageException>(
            () => store.ImportAsync("{\"v\":1,\"puzzles\":{\"a\":{}}}", ImportMode.Merge));

        Assert.DoesNotContain("puzzles", store.Export(), StringComparison.Ordinal);
    }
}
