using Bunit;
using Microsoft.AspNetCore.Components.Web;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Editor.Components;
using MovieLibrary.Web.Editor.Pages;
using MovieLibrary.Web.Editor.Store;

namespace MovieLibrary.Web.Tests;

/// <summary>The record editor's words, the sibling of <see cref="ReaderFacingWordingTests"/>.</summary>
/// <remarks>
/// <b>Literals on purpose.</b> The other editor tests compare what is rendered with the editor's own
/// constants, so they pass whatever the constants say. The words that say "movie" are asserted here, apart
/// from those another test already spells out: the hidden count, both held-details sentences and the two
/// sentences for details that could not be written.
/// </remarks>
public sealed class ReaderFacingEditorWordingTests
{
    [Fact]
    public void TheLookupAsksForAndReportsOnAMovie()
    {
        Assert.Equal("Movie title to look up on TMDB", RecordLookup.QueryLabel);
        Assert.Equal("Type a movie title first, then search.", RecordLookup.NoQuery);
        Assert.Equal(
            "1 result for “Se7en”. Choose one to put its TMDB id in the field below and fetch that movie's full "
                + "details from TMDB, which spends one request.",
            RecordLookup.Found(1, "Se7en"));
        Assert.Equal(
            "2 results for “Se7en”. Choose one to put its TMDB id in the field below and fetch that movie's full "
                + "details from TMDB, which spends one request.",
            RecordLookup.Found(2, "Se7en"));
        Assert.Equal("Fetching this movie's details from TMDB.", RecordLookup.Fetching);
        Assert.Equal(
            "Another movie's details were still being fetched, so the details for id 550 were not fetched and "
                + "the next build will ask TMDB for them. Your choice stands and the correction can still be saved.",
            RecordLookup.NotFetchedBusy(550));
    }

    [Fact]
    public void TheHelpAboutMoviesAndSeriesSaysMovie()
    {
        Assert.Equal("Why there is no movie or series control", MovieEditor.HelpSummary);
        Assert.Equal(
            "Whether a title is a movie or a series is decided by which tab of the sheet its row is on: Movies "
                + "or Shows. The list of published records on this page holds movies only, because it reads the "
                + "published movies.json, so a series whose row is on that Movies tab appears in that list as a "
                + "movie, and no editor page can move it. The TV editor reads the published series files rather "
                + "than movies.json.",
            MovieEditor.FilmOrSeriesIsTheSheetsTab);
        Assert.Equal(
            "Move the row itself: cut it from the sheet's Movies tab, paste it onto Shows, or the other way, and run "
                + "the build. A correction is filed under a key built from different fields on each tab (a "
                + "movie's title, runtime and directors; a series' title alone), so an existing correction stops "
                + "matching the moment the row moves. Moved from Shows to Movies, the row comes back as a movie, "
                + "whose own fields can be corrected again on this page. Moved from Movies to Shows, it comes back "
                + "as a series, and the correction cannot be made again, because no editor page has a form for a "
                + "series' own fields; this page lists the old one by key as a correction that matches no "
                + "published record.",
            MovieEditor.MovingARowBetweenTabs);
    }

    [Fact]
    public void TheSaveVerdictsAboutTmdbDetailsSayMovie()
    {
        Assert.Equal(
            " The movie's TMDB details were saved in enrich-cache/movies/550.json, so the next build reads them "
                + "from there instead of spending a request on them.",
            MovieEditor.DetailsWritten(550));
        Assert.Equal(
            " The movie's TMDB details were not saved either, and were not attempted: that needs a folder to "
                + "write into, and this browser cannot write to one. The next build will ask TMDB for them.",
            MovieEditor.DetailsNotAttempted());
        Assert.Equal(
            " The details fetched for id 550 were not saved: this record no longer names that id, and one "
                + "movie's details are never written under another movie's number. The next build will ask TMDB "
                + "for whatever this record does name.",
            MovieEditor.DetailsForAnotherFilm(550));
    }

    [Fact]
    public void TheReportsHeHasToActOnNameTheMovie()
    {
        Assert.Equal(
            "The correction to Se7en (1995) was not saved. Why. Open that movie's record to save it again.",
            MovieEditor.LeftNotSaved("Se7en (1995)", "Why."));
        Assert.Equal(
            "The TMDB details for Se7en (1995) were not saved. enrich-cache/movies/550.json could not be "
                + "written, so the next build will ask TMDB for them and spend one request doing it. The details "
                + "are still held: open that movie's record and press \"Save to folder\", which tries that one "
                + "file and nothing else.",
            MovieEditor.LeftRetry("Se7en (1995)", 550));
        Assert.Equal(
            "The TMDB details for Se7en (1995) were not saved. enrich-cache/movies/550.json could not be "
                + "written, so the next build will ask TMDB for them and spend one request doing it.",
            MovieEditor.LeftDetailsLost("Se7en (1995)", 550));
        Assert.Equal(
            "Se7en (1995) still needs a match decision, made in that movie's own record. Report.",
            MovieEditor.LeftUndecided("Se7en (1995)", "Report."));
    }

    [Fact]
    public void TheReportOfTypingThatCouldNotBeKeptClaimsNoEarlierRead() =>
        Assert.Equal(
            "Your typing for at least one movie was not kept, because the record store now says something "
                + "different for it. Check that movie's record and type the change again.",
            MovieEditor.TypingDroppedSentence);

    [Theory]
    [InlineData("Pilot", "Season 2 episode 4, \"Pilot\", is already filled by a purchase. ")]
    [InlineData(" ", "Season 2 episode 4 is already filled by a purchase. ")]
    public void TheWarningAboutAFilledEpisodeNamesItAndSaysWhatBecomesOfIt(string title, string opening) =>
        Assert.Equal(
            opening + "Placing \"Cold Open\" into it sends that purchase back to the unplaced purchases at "
                + "the next build.",
            EpisodeDraft.DisplacementSentence(
                "Cold Open", 2, new EpisodeRecord(4, title, true, null, null, null, null)));

    [Fact]
    public void TheEpisodeScreenAsksForASlotAndSaysWhyThereIsNone()
    {
        Assert.Equal("Choose a season", EpisodeScreen.SeasonPrompt);
        Assert.Equal("Choose an episode", EpisodeScreen.EpisodePrompt);
        Assert.Equal("Choose a season and an episode before placing this purchase.", EpisodeScreen.UnchosenSentence);
        Assert.Equal("Choose an episode before placing this purchase.", EpisodeScreen.UnchosenEpisodeSentence);
        Assert.Equal(
            "Every episode in season 9 already carries a correction, so there is nothing in it to place this "
                + "purchase into. Choose another season.",
            EpisodeScreen.CorrectedSeasonSentence(9));
        Assert.Equal(
            "Every episode this series lists already carries a correction, and the record store keeps one "
                + "correction per episode, so there is none left to place this purchase into. The only "
                + "correction this screen can undo is the placement of a purchase it still lists as unplaced.",
            EpisodeScreen.EveryEpisodeCorrectedSentence);
        Assert.Equal(
            "1 episode of season 9 is left out of the Episode list because it already carries a correction, so "
                + "it cannot take a purchase.",
            EpisodeScreen.LeftOutSentence(9, 1));
        Assert.Equal(
            "13 episodes of season 1 are left out of the Episode list because each already carries a "
                + "correction, so none of them can take a purchase.",
            EpisodeScreen.LeftOutSentence(1, 13));
    }

    [Fact]
    public void TheEpisodeScreenSaysWhereAPurchaseWasPlacedAndWhatAnUndoDid()
    {
        Assert.Equal(
            "Corrected: record-store.json places this purchase at season 8 episode 21. The published list still "
                + "shows it as unplaced until a build applies the correction.",
            EpisodeScreen.PlacedSentence("Gag Reel", "season 8 episode 21", 1));
        Assert.Equal(
            "Corrected: record-store.json places one purchase called \"Gag Reel\" at season 8 episode 21. The "
                + "published list holds 2 unplaced purchases by that name, and the correction takes only one of "
                + "them.",
            EpisodeScreen.PlacedSentence("Gag Reel", "season 8 episode 21", 2));
        Assert.Equal(
            "Removed from record-store.json the placement of \"Gag Reel\" at season 8 episode 21. Nothing on "
                + "the published site changes until a build runs.",
            EpisodeScreen.UndoneSentence("Gag Reel", 8, 21, keptOtherCorrections: false));
        Assert.Equal(
            "Removed from record-store.json the placement of \"Gag Reel\" at season 8 episode 21. Nothing on "
                + "the published site changes until a build runs. The other corrections to that episode are "
                + "kept, so it still cannot take a purchase.",
            EpisodeScreen.UndoneSentence("Gag Reel", 8, 21, keptOtherCorrections: true));
        Assert.Equal(
            "Nothing was removed. record-store.json no longer places \"Gag Reel\" at season 8 episode 21.",
            EpisodeScreen.NothingToUndoSentence("Gag Reel", 8, 21));
        Assert.Equal(
            "Nothing was removed. record-store.json could not be read.", EpisodeScreen.UndoNotReadSentence);
    }

    [Fact]
    public void TheRefusalToSaveOverAChangedEpisodeSaysWhatHappenedAndWhatToDo() =>
        Assert.Equal(
            "Nothing was saved, because record-store.json now says something different for this episode. The "
                + "fields have been filled again from the file, replacing what was in them. Check them and make "
                + "your change again.",
            EpisodeScreen.ChangedUnderFieldsSentence);

    [Fact]
    public void TheEpisodeScreenSaysWhereASaveWillGo()
    {
        Assert.Equal(
            "No folder chosen yet, so there is nowhere to write a save. Press \"Choose the repository folder\" "
                + "and choose the folder that holds MovieLibrary.slnx. The save buttons are unavailable until then.",
            EpisodeScreen.NoFolderSentence);
        Assert.Equal(
            "Films is remembered in this browser, but the permission is not: a browser keeps the folder and not "
                + "the permission. Press \"Allow saving to Films again\" before saving.",
            EpisodeScreen.RenewableFolderSentence("Films"));
        Assert.Equal(
            "This browser cannot be given a folder, so a save downloads record-store.json for you to put back "
                + "in the repository yourself.",
            EpisodeScreen.NoApiSentence);
        Assert.Equal("Saving. The save buttons are unavailable until it answers.", EpisodeScreen.SavingSentence);
    }

    [Fact]
    public void TheRefusalToOverwriteAnEntrySaysMovie()
    {
        const string opening =
            "Nothing was written. The record store already holds the entry abc123, which is the key this record "
            + "computes for itself, and nothing in the published catalog says which of that entry's records "
            + "this one is -- so saving here would write over a correction that belongs to another movie. ";

        Assert.Equal(
            opening + "Open record-store.json and give that entry's records runtimes that tell them apart, or "
                + "rebuild the catalog so this correction can be found again.",
            MovieEditor.NotRepresentableSentence("abc123", expanded: true));
        Assert.Equal(
            opening + "That entry holds one record and another published record already holds it: as far as the "
                + "sheet's title, runtime and directors can tell, this is the same movie twice, so a rebuild "
                + "makes the same collision again. Give the two rows something that tells them apart -- the "
                + "edition in the title, or the runtime each copy really has -- and rebuild.",
            MovieEditor.NotRepresentableSentence("abc123", expanded: false));
    }

    /// <remarks>
    /// The route table tests take the site name from <c>MarkupRules.TitleSuffix</c>, but they find their
    /// routes by reflecting over the web assembly, and the editor is another one. So its title is pinned here.
    /// </remarks>
    [Fact]
    public async Task TheDocumentTitleIsTheEditorsHeadingAndTheSiteName()
    {
        await using var context = new BunitContext();
        EditorPage.ScriptFolder(context, folder: null, storeText: null);
        EditorPage.Register(
            context, EditorPage.Environment(), new NoMovies(), new EditorShellTests.SilentRegion(), TimeProvider.System);

        // After the registrations and before the page: bUnit seals its provider on the first resolve.
        var head = context.Render<HeadOutlet>();
        EditorPage.Render(context);

        head.WaitForAssertion(() => Assert.Equal("Movie editor - Aaron's library", head.Find("title").TextContent));
    }

    private sealed class NoMovies : ICatalogSource
    {
        public Task<(CatalogState State, IReadOnlyList<MovieRecord> Movies)> MoviesAsync() =>
            Task.FromResult<(CatalogState, IReadOnlyList<MovieRecord>)>((CatalogState.Ready, []));

        public Task<(CatalogState State, CatalogMeta? Meta)> MetaAsync() =>
            Task.FromResult((CatalogState.Ready, (CatalogMeta?)null));

        public Task<(CatalogState State, IReadOnlyList<ShowSummary> Shows)> ShowsAsync() =>
            throw new NotSupportedException("This test source serves movies only.");

        public Task<(CatalogState State, ShowRecord? Show)> ShowAsync(string slug) =>
            throw new NotSupportedException("This test source serves movies only.");

        public Task<(CatalogState State, IReadOnlyList<GameRecord> Games)> GamesAsync() =>
            throw new NotSupportedException("This test source serves movies only.");
    }
}
