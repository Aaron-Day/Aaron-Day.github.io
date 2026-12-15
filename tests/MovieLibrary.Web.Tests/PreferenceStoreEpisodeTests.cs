using System.Text.Json;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The third kind of title the preference store holds, and the one thing about it that is not like the
/// other two: the documents already in the owner's browser do not have it.
/// </summary>
public class PreferenceStoreEpisodeTests
{
    private const string Key = "the-bureau|s3e7";

    /// <remarks>
    /// <c>InProcess</c> is what makes <c>LoadNow</c> answer: the real storage cannot read synchronously in
    /// every renderer, and the fake models that. Without it the store loads nothing and every assertion here
    /// would pass against an empty document.
    /// </remarks>
    private static (PreferenceStore Store, FakePreferenceStorage Storage) Store(string? json = null)
    {
        var storage = new FakePreferenceStorage(json) { InProcess = true };
        var store = new PreferenceStore(storage);

        store.LoadNow();

        return (store, storage);
    }

    /// <remarks>
    /// The point of the third kind: an episode's favourite is NOT the series' favourite. One map per kind is
    /// what keeps them apart, and the keys are not disjoint spaces -- nothing stops a series slug reading
    /// like an episode key -- so a single map would move a favourite from one to the other in silence.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeFavouriteIsItsOwnAndNotTheSeriesOne()
    {
        var (store, _) = Store();

        await store.SetFavoriteAsync(TitleKind.Episode, Key, 2309, true);

        Assert.True(store.IsFavorite(TitleKind.Episode, Key));
        Assert.False(store.IsFavorite(TitleKind.Series, "the-bureau"));
        Assert.False(store.IsFavorite(TitleKind.Film, Key));
    }

    [Fact]
    public async Task AnEpisodeRatingIsStoredAndRead()
    {
        var (store, _) = Store();

        await store.SetRatingAsync(TitleKind.Episode, Key, 2309, 8);

        Assert.Equal(8, store.RatingOf(TitleKind.Episode, Key));
        Assert.Null(store.RatingOf(TitleKind.Series, "the-bureau"));
    }

    /// <remarks>
    /// <b>THE CASE THAT CANNOT BE ASSUMED.</b> This document is what is in the owner's browser right now,
    /// written by a build that had no episode map at all. It must load, keep what it holds, and answer "no
    /// episode state" -- not throw, and not come back empty, which would lose every favourite he has.
    /// </remarks>
    [Fact]
    public void ADocumentWrittenBeforeEpisodesExistedStillLoads()
    {
        var (store, _) = Store(
            """
            {"v":1,"lists":[],"films":{"530915-118":{"fav":true,"rating":9,"lists":[]}},
             "series":{"the-bureau":{"fav":true,"rating":7,"lists":[]}}}
            """);

        Assert.True(store.IsFavorite(TitleKind.Film, "530915-118"));
        Assert.True(store.IsFavorite(TitleKind.Series, "the-bureau"));
        Assert.False(store.IsFavorite(TitleKind.Episode, Key));
        Assert.Null(store.RatingOf(TitleKind.Episode, Key));
    }

    /// <remarks>
    /// The export is one blob and the import reads it back, so a round trip is the only thing that proves
    /// the new map is serialized under a name the reader looks for. Asserting the property name directly as
    /// well, because a round trip through one serializer would pass with any name at all.
    /// </remarks>
    [Fact]
    public async Task AnEpisodesStateSurvivesExportAndImport()
    {
        var (first, _) = Store();
        await first.SetFavoriteAsync(TitleKind.Episode, Key, 2309, true);
        await first.SetRatingAsync(TitleKind.Episode, Key, 2309, 6);

        var exported = first.Export();
        Assert.Contains("\"episodes\"", exported, StringComparison.Ordinal);

        var (second, _) = Store();
        var report = await second.ImportAsync(exported, ImportMode.Replace);

        Assert.True(second.IsFavorite(TitleKind.Episode, Key));
        Assert.Equal(6, second.RatingOf(TitleKind.Episode, Key));

        // The report is what the import screen prints, so an episode that arrived uncounted is an import
        // the owner is told nothing about.
        Assert.Equal(ImportOutcome.Done, report.Outcome);
        Assert.Equal(1, report.Episodes);
    }

    /// <remarks>
    /// A list counts its members across every kind, so an episode in a list has to be counted there too --
    /// otherwise a list reads "2 titles" over three rows.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeInAListIsCountedInThatList()
    {
        var (store, _) = Store();
        var (result, list) = await store.CreateListAsync("Rewatch");

        Assert.Equal(ListEdit.Done, result);
        await store.SetMembershipAsync(TitleKind.Episode, Key, 2309, list!.Id, true);

        Assert.True(store.IsInList(TitleKind.Episode, Key, list.Id));
        Assert.Equal(1, store.CountIn(list.Id));
    }

    /// <remarks>
    /// <b>The walk that strips a deleted list's id from every title.</b> Without the third map in it, the
    /// episode keeps claiming a list that no longer exists. The episode is starred as well, so the entry
    /// survives and the assertion reads the id off a LIVE entry rather than off one the empty-entry rule
    /// dropped (a dropped entry would pass against a walk that never ran).
    /// </remarks>
    [Fact]
    public async Task DeletingAListTakesTheEpisodesMembershipWithIt()
    {
        var (store, storage) = Store();
        var (_, list) = await store.CreateListAsync("Rewatch");

        await store.SetMembershipAsync(TitleKind.Episode, Key, 2309, list!.Id, true);
        await store.SetFavoriteAsync(TitleKind.Episode, Key, 2309, true);
        Assert.Equal(1, store.CountIn(list.Id));

        Assert.Equal(ListEdit.Done, await store.DeleteListAsync(list.Id));

        Assert.False(store.IsInList(TitleKind.Episode, Key, list.Id));
        Assert.True(store.IsFavorite(TitleKind.Episode, Key));
        Assert.DoesNotContain(list.Id, storage.Json, StringComparison.Ordinal);
    }
    /// <remarks>
    /// <b>The import file is hand-editable, and this walk is the only thing between a typed number and the
    /// store.</b> With the episode map left out of it, a rating of 99 survived the import, was counted as an
    /// imported episode, and would then be handed to a page that trusts the range -- and the owner was told
    /// nothing, because an entry the walk never visits is an entry it never reports.
    /// </remarks>
    /// <remarks>
    /// The episode is starred too, so the entry survives the empty-entry rule and the rating is read off a
    /// LIVE entry. Without that, a walk that never ran and a walk that dropped the whole entry look the same.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeScoreOffTheScaleIsDroppedAndCounted()
    {
        var (store, _) = Store();

        var report = await store.ImportAsync(
            "{\"v\":1,\"lists\":[],\"films\":{},\"series\":{},\"episodes\":{"
            + "\"" + Key + "\":{\"i\":2309,\"fav\":true,\"rate\":99}}}", ImportMode.Merge);

        Assert.Equal(ImportOutcome.Done, report.Outcome);
        Assert.Equal(1, report.Episodes);

        // The literal 1, not report.DroppedRatings compared with itself: the number is what the import screen
        // prints, and a walk that skipped the map reports 0 while keeping the value.
        Assert.Equal(1, report.DroppedRatings);

        Assert.True(store.IsFavorite(TitleKind.Episode, Key));
        Assert.Null(store.RatingOf(TitleKind.Episode, Key));
    }

    /// <remarks>A refused write must put the episode's membership back, which only works if the walk recorded it.</remarks>
    [Fact]
    public async Task ARefusedListDeletionRestoresTheEpisodesMembership()
    {
        var (store, storage) = Store();
        var (_, list) = await store.CreateListAsync("Rewatch");
        await store.SetMembershipAsync(TitleKind.Episode, Key, 2309, list!.Id, true);

        storage.Refuse = true;

        await Assert.ThrowsAsync<PreferenceStorageException>(() => store.DeleteListAsync(list.Id));

        Assert.True(store.IsInList(TitleKind.Episode, Key, list.Id));
        Assert.Equal(1, store.CountIn(list.Id));
    }

    /// <remarks>Merge is a different path from Replace: it mutates the maps in place, one kind at a time.</remarks>
    [Fact]
    public async Task AMergeImportBringsTheFilesEpisodesAndCountsThem()
    {
        var (first, _) = Store();
        await first.SetRatingAsync(TitleKind.Episode, Key, 2309, 4);
        var exported = first.Export();

        var (second, _) = Store();
        await second.SetFavoriteAsync(TitleKind.Episode, "other-show|s1e1", 77, true);

        var report = await second.ImportAsync(exported, ImportMode.Merge);

        Assert.Equal(1, report.Episodes);
        Assert.Equal(4, second.RatingOf(TitleKind.Episode, Key));
        Assert.True(second.IsFavorite(TitleKind.Episode, "other-show|s1e1"));
        Assert.Equal(1, second.Inspect(exported).Episodes);
    }

    /// <remarks>
    /// The SAME key in two maps. The favourite test above uses different keys for the series and the
    /// episode, so it passes against an episode kind wired to the series map; only a shared key can tell
    /// two maps from one.
    /// </remarks>
    [Fact]
    public async Task TheSameKeyInTheEpisodeAndSeriesMapsIsTwoEntries()
    {
        var (store, _) = Store();

        await store.SetFavoriteAsync(TitleKind.Series, Key, 2309, true);
        await store.SetRatingAsync(TitleKind.Episode, Key, 2309, 5);

        Assert.True(store.IsFavorite(TitleKind.Series, Key));
        Assert.False(store.IsFavorite(TitleKind.Episode, Key));
        Assert.Null(store.RatingOf(TitleKind.Series, Key));
        Assert.Equal(5, store.RatingOf(TitleKind.Episode, Key));
    }

    /// <summary>One list holding exactly one episode, and the episode's series published or not.</summary>
    private static async Task<(PreferenceStore Store, string ListId)> OneEpisodeInAList(string key)
    {
        var (store, _) = Store();
        var (_, list) = await store.CreateListAsync("Christmas");

        await store.SetMembershipAsync(TitleKind.Episode, key, 2309, list!.Id, true);

        return (store, list.Id);
    }

    /// <remarks>
    /// The defect this pins: episodes were left out of the published count, so a list holding nothing but
    /// episodes read "0 titles" in its row. The series slug is asked against the series set.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeOfAPublishedSeriesIsCountedAsPublished()
    {
        var (store, listId) = await OneEpisodeInAList("the-bureau|s3e7");

        var count = store.CountInPublished(
            listId, new HashSet<string>(), new HashSet<string> { "the-bureau" });

        Assert.Equal(1, count);
        Assert.Equal(1, store.CountIn(listId));
    }

    [Fact]
    public async Task AnEpisodeOfASeriesThatIsNotPublishedIsNotCounted()
    {
        var (store, listId) = await OneEpisodeInAList("the-bureau|s3e7");

        var count = store.CountInPublished(
            listId, new HashSet<string>(), new HashSet<string> { "another-show" });

        Assert.Equal(0, count);
        Assert.Equal(1, store.CountIn(listId));
    }

    /// <remarks>
    /// A hand-edited file can put any string in the episodes map. The key is also put in the series set, so
    /// a reader that returned the whole string for a pipe-less key would match it and count 1.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeKeyWithNoPipeIsCountedForNobody()
    {
        var (store, listId) = await OneEpisodeInAList("nonsense");

        var count = store.CountInPublished(
            listId, new HashSet<string>(), new HashSet<string> { "nonsense", "" });

        Assert.Equal(0, count);
    }

    /// <remarks>
    /// An empty slug is not a slug. The empty string is in the published set, so a reader that split at a
    /// leading pipe and returned "" would match it.
    /// </remarks>
    [Fact]
    public async Task AnEpisodeKeyWithAnEmptySeriesHalfIsCountedForNobody()
    {
        var (store, listId) = await OneEpisodeInAList("|s3e7");

        var count = store.CountInPublished(
            listId, new HashSet<string>(), new HashSet<string> { "" });

        Assert.Equal(0, count);
    }
}
