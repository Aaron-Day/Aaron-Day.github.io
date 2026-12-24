using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Web.Pages;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The series page: its four states, what it renders about a series, and the one condition that changes
/// nearly all of it.
/// <para>
/// <b>THE TRUST CONDITION IS WHAT THIS CLASS IS MOSTLY ABOUT.</b> A series whose match scored below the
/// accept threshold may carry a different series' episode list, so the page drops every denominator and
/// every "Missing" mark and lists only the episodes the owner has. That is one boolean -- <c>Trusted</c> --
/// read in five places, and a regression in any one of them puts a claim about the owner's library on screen
/// on the authority of a match nobody trusts. Both sides of it are rendered here, from two fixture series
/// that differ in nothing else that matters.
/// </para>
/// <para>
/// Rendered through <c>App</c>, like the rest of this suite: the live regions, the landmarks and the drawer
/// live in MainLayout, so a page rendered on its own would be missing most of what it is judged against.
/// </para>
/// <para>
/// The focus moves and the announcements are NOT re-litigated here. <c>FilmDetailTests</c> pins the same
/// four-state machinery -- the interop call on a failure, the outright move after a successful retry, the
/// polite region armed once and cleared on arrival -- and this page runs the same code through the same
/// helper. What is here is what is different about a SERIES: seasons, episodes, and the trust condition.
/// </para>
/// </summary>
public class ShowDetailTests : BunitContext
{
    public ShowDetailTests() => JSInterop.Mode = JSRuntimeMode.Loose;

    private IRenderedComponent<MovieLibrary.Web.App> Render(
        string slug = AnnouncerTestExtensions.ShowSlug, CatalogOutcome outcome = CatalogOutcome.Ready)
    {
        this.AddAnnouncer(outcome);
        return this.RenderAppAt("/tv/" + slug);
    }

    private static IReadOnlyList<string> Text(IRenderedComponent<MovieLibrary.Web.App> cut, string selector)
        => cut.FindAll(selector).Select(e => e.TextContent.Trim()).ToList();

    /// <summary>The seasons in the order the page renders them, each with its episode rows.</summary>
    private static IReadOnlyList<IElement> Seasons(IRenderedComponent<MovieLibrary.Web.App> cut)
        => cut.FindAll("details.season").ToList();

    /// <summary>
    /// One string per episode row, each the row's spans in DOM order joined by a space -- so an assertion
    /// reads as the row reads, and WHERE a mark sits in the row is part of what is asserted. The whole
    /// TextContent cannot be used: Razor's own indentation lands between the spans.
    /// </summary>
    private static IReadOnlyList<string> Rows(IElement season)
        => season.QuerySelectorAll("li")
            .Select(li => string.Join(" ", li.QuerySelectorAll("span").Select(s => s.TextContent.Trim())))
            .ToList();

    /// <summary>
    /// A series' page with the given members added to its own file. Its file is the record the page reads,
    /// so this is where the certification has to be put; the fixtures carry none. The replacement is checked
    /// so that one which matched nothing cannot leave a test asserting about the unscripted record.
    /// </summary>
    private IRenderedComponent<MovieLibrary.Web.App> RenderWith(string slug, string members)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.SeriesFiles.First(f => f.Slug == slug).Json;
        var scripted = json.Replace("\"ownedEpisodes\":", members + ",\"ownedEpisodes\":", StringComparison.Ordinal);

        Assert.NotEqual(json, scripted);

        stub.Serves(StubCatalog.Series(slug), StubCatalog.Json(scripted));

        return this.RenderAppAt("/tv/" + slug);
    }

    private static List<string> ContentRatingTerms(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        [.. cut.FindAll("dl.facts dt").Select(t => t.TextContent.Trim()).Where(t => t == "Content rating")];

    private static string ContentRatingValue(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        cut.FindAll("dl.facts dt").Single(t => t.TextContent.Trim() == "Content rating")
            .NextElementSibling!.TextContent.Trim();

    private static IReadOnlyList<string> Dds(IRenderedComponent<MovieLibrary.Web.App> cut) =>
        Text(cut, "dl.facts dd");

    /// <remarks>
    /// The dt carries the category so the dd is the bare token, and it is "Content rating" for the same
    /// reason the film page says so: one noun phrase for one quantity. Verbatim, so lower case and an
    /// off-scale token come out as TMDB spelled them.
    /// </remarks>
    [Theory]
    [InlineData("TV-MA")]
    [InlineData("TV-Y7")]
    [InlineData("NR")]
    [InlineData("tv-14")]
    public void ARatedSeriesStatesItsContentRatingAsTheBareToken(string token)
    {
        var cut = RenderWith(AnnouncerTestExtensions.ShowSlug, $"\"cert\":\"{token}\",\"certChecked\":true");

        Assert.Equal(token, ContentRatingValue(cut));
    }

    /// <remarks>
    /// The one row in this list present with no value: absence would claim a completed lookup about a
    /// series nobody looked up. The Bureau is matched and carries neither member.
    /// </remarks>
    [Fact]
    public void AMatchedSeriesNothingHasLookedAtSaysSo()
    {
        var cut = Render();

        Assert.Equal("Not checked yet", ContentRatingValue(cut));
    }

    /// <remarks>
    /// A stored false is not a completed lookup: <c>is null</c> would send it to no row.
    /// </remarks>
    [Fact]
    public void AStoredFalseIsStillNeverChecked()
    {
        var cut = RenderWith(AnnouncerTestExtensions.ShowSlug, "\"certChecked\":false");

        Assert.Equal("Not checked yet", ContentRatingValue(cut));
    }

    [Fact]
    public void ASeriesTmdbCarriesNoCertificationForGetsNoRowAtAll()
    {
        var cut = RenderWith(AnnouncerTestExtensions.ShowSlug, "\"certChecked\":true");

        Assert.Empty(ContentRatingTerms(cut));
        Assert.DoesNotContain("Not checked yet", Dds(cut));
    }

    /// <remarks>
    /// An unmatched series has no id, so it can never be checked and "Not checked yet" would promise a
    /// lookup that will never happen. THIS PAGE HAS NO MATCH ROW: what explains the series is the byline's
    /// badge, which is still on the page.
    /// </remarks>
    [Fact]
    public void AnUnmatchedSeriesGetsNoRatingRowAndItsBylineStillExplainsIt()
    {
        var cut = Render(AnnouncerTestExtensions.UnmatchedShowSlug);

        Assert.Empty(ContentRatingTerms(cut));
        Assert.DoesNotContain("Not checked yet", Dds(cut));
        Assert.Equal("Not matched", cut.Find(".show-byline .show-match").TextContent.Trim());
    }

    /// <remarks>
    /// A whitespace token is no token: never an empty dd, and never two states for one input.
    /// </remarks>
    [Theory]
    [InlineData("\"cert\":\" \"", true)]
    [InlineData("\"cert\":\" \",\"certChecked\":false", true)]
    [InlineData("\"cert\":\" \",\"certChecked\":true", false)]
    public void AWhitespaceTokenIsNoTokenAndNeverAnEmptyValue(string members, bool saysNotCheckedYet)
    {
        var cut = RenderWith(AnnouncerTestExtensions.ShowSlug, members);

        if (saysNotCheckedYet)
        {
            Assert.Equal("Not checked yet", ContentRatingValue(cut));
        }
        else
        {
            Assert.Empty(ContentRatingTerms(cut));
        }

        Assert.DoesNotContain("", Dds(cut));
    }

    /// <remarks>
    /// One wrapper div holding the dt and the dd after it, a child of the dl: the grid lives on the wrapper.
    /// No class, no live region and nothing but words, so a state is never carried by styling alone and the
    /// row is not announced.
    /// </remarks>
    [Theory]
    [InlineData("\"cert\":\"TV-MA\",\"certChecked\":true")]
    [InlineData("\"certChecked\":false")]
    public void TheRowIsOneWrapperHoldingItsTermAndValueWithNothingStyledOrAnnounced(string members)
    {
        var cut = RenderWith(AnnouncerTestExtensions.ShowSlug, members);

        var dt = cut.FindAll("dl.facts dt").Single(t => t.TextContent.Trim() == "Content rating");
        var row = dt.ParentElement!;

        Assert.Equal("DIV", row.TagName);
        Assert.Equal("facts", row.ParentElement!.ClassName);
        Assert.Equal("DD", dt.NextElementSibling!.TagName);
        Assert.Equal(2, row.Children.Length);
        Assert.Null(row.GetAttribute("class"));
        Assert.Null(dt.NextElementSibling.GetAttribute("class"));
        // A query rooted at an element does not inspect that element, so the wrapper is matched itself.
        const string Forbidden = "[aria-live],[aria-atomic],[aria-relevant],[role=status],[role=alert],[role=log],[aria-label],abbr,[title]";
        Assert.False(row.Matches(Forbidden), "the wrapper div carries a live region, a label or a title");
        Assert.Empty(row.QuerySelectorAll(Forbidden));
    }

    /// <remarks>
    /// Directly after Genre and before First aired: the same relative slot as on the film page, and not
    /// last just because this page has no Match row.
    /// </remarks>
    [Fact]
    public void TheRowSitsAfterGenreAndBeforeFirstAired()
    {
        var cut = Render();

        Assert.Equal(["Genre", "Content rating", "First aired", "Seasons", "Episodes"], Text(cut, ".facts dt").Take(5));
    }

    /// <remarks>
    /// The byline's three facts and the ABSENCE of a fourth. A confident match renders no match span at all
    /// -- <c>ConfidenceBand.BadgeFor</c> returns null for it -- and a page that printed "Matched" there
    /// would be telling the reader something the other two bands' own words make unnecessary.
    /// </remarks>
    [Fact]
    public void TheBylineNamesTheYearTheSeasonsAndTheEpisodesWithTheirTotal()
    {
        var cut = Render();

        Assert.Equal("The Bureau", cut.Find("h1").TextContent);
        Assert.Equal(["2015", "2 seasons", "8 of 10 episodes"], Text(cut, ".show-byline span"));
        Assert.Empty(cut.FindAll(".show-match"));
    }

    /// <remarks>
    /// <b>The defect this exists for was on screen.</b> The page counted <c>Seasons.Length</c> and the tile
    /// that linked to it counted numbered seasons only, so the owner's copy of 24 was "10 seasons" on one
    /// page and "9 seasons" one click away, with nothing on either to say which was right. The fixture
    /// carries THREE season records of which two are numbered, so a page that counts records fails here.
    /// </remarks>
    [Fact]
    public void TheSeasonCountLeavesOutTheUnplacedBucketEverywhereItIsStated()
    {
        var cut = Render();

        Assert.Equal(3, Seasons(cut).Count);
        Assert.Contains("2 seasons", Text(cut, ".show-byline span"));
        Assert.Contains("2 seasons", Text(cut, ".facts dd"));
    }

    /// <remarks>
    /// The build writes season 0 FIRST and this page renders it last, so the order is changed in C# where
    /// the DOM order and the reading order stay the same thing. Changing it in CSS instead would put a
    /// keyboard reader through the disclosures in one order and a sighted reader in another.
    /// </remarks>
    [Fact]
    public void TheUnplacedBucketIsCalledSeasonUnknownAndComesAfterTheNumberedSeasons()
    {
        var cut = Render();

        Assert.Equal(
            ["Season 1, 3 of 4 episodes", "Season 2, 2 of 2 episodes", "Season unknown, 3 of 3 episodes"],
            Text(cut, "details.season > summary"));
    }

    /// <remarks>
    /// "Missing" is VISIBLE TEXT at the end of the row. Not a color (SC 1.4.1 Use of Color), not an icon
    /// with no text (SC 1.1.1) and not an attribute a sighted reader cannot see. The assertion is on the
    /// row's whole text in order, because where the mark sits is the part a reader scanning numbers and
    /// titles depends on.
    /// <para>
    /// The Pilot's air date and runtime are in that string because the fixture gives it both and the row
    /// prints both since 2026-12-22. They sit BEFORE the mark, which is what keeps "Missing" the qualifier
    /// on the row rather than a fact among facts; the per-cell assertion is
    /// <see cref="TheRowsFactsAreTheirOwnCellsBetweenTheLinkAndTheMissingMark"/>.
    /// </para>
    /// </remarks>
    [Fact]
    public void AnEpisodeTheOwnerDoesNotHaveIsMarkedMissingAtTheEndOfItsRow()
    {
        var cut = Render();
        var season1 = Seasons(cut)[0];

        Assert.Equal(
            ["1 Pilot 2015-04-27 52m", "2 The Second", "3 The Missing One Missing", "4 The Fourth"],
            Rows(season1));

        // One, from the one unowned episode in the fixture: a page that marked every row, or none, passes
        // the row assertion above on a different fixture and fails here.
        Assert.Single(cut.FindAll(".episode-missing"));
        Assert.Equal("Missing", cut.Find(".episode-missing").TextContent);
    }

    /// <summary>
    /// The shared fixture with an air date and a runtime scripted onto the one row that is MISSING, so a
    /// single row carries all five cells. No fixture row does: the Pilot has both facts and is owned, and
    /// "The Missing One" is unowned and has neither.
    /// </summary>
    /// <remarks>
    /// Scripted here rather than added to the shared fixture, which six suites read: giving the unowned row
    /// an air date there would put the facts on the one row whose assertions are about the MARK.
    /// </remarks>
    private IRenderedComponent<MovieLibrary.Web.App> RenderWithAFullMissingRow()
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.SeriesFiles
            .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;
        var scripted = json.Replace(
            """{"e":3,"t":"The Missing One","o":false}""",
            """{"e":3,"t":"The Missing One","o":false,"air":"2015-05-11","rt":48}""",
            StringComparison.Ordinal);

        // A replacement that matched nothing would leave the row bare and every assertion below would be
        // about the absence case instead -- green for the wrong reason, and invisible.
        Assert.NotEqual(json, scripted);

        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(scripted));

        return this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug);
    }

    /// <remarks>
    /// <b>THE ORDER AND THE CELL EACH FACT LANDS IN, WHICH NOTHING ELSE HERE CAN FAIL ON.</b> Every other
    /// assertion in this class selects by one specific class, so two spans swapped, or either of them put
    /// INSIDE <c>span.episode-title</c> beside the link, changes nothing anywhere else. Both would be
    /// defects: the order is the episode page byline's own (<c>EpisodeDetailTests</c>), so a reader who
    /// learns the row has learned the page it links to, and the title cell holding nothing but the link is
    /// what keeps axe's <c>link-in-text-block</c> rule without a subject -- measured, in
    /// <c>DomStateTests.TheSeriesPageWithItsSeasonsOpenIsClean</c>.
    /// <para>
    /// The direct-child query is the load-bearing half. <c>li > span</c> would still match the number, the
    /// title and the mark if the two facts were nested in the title cell, and the row's TEXT would read
    /// correctly either way.
    /// </para>
    /// <para>
    /// <b>"Missing" IS LAST, after both facts.</b> It is the qualifier on the row, which this page settles
    /// in its own words; a fact printed after it would read as something the mark applies to.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheRowsFactsAreTheirOwnCellsBetweenTheLinkAndTheMissingMark()
    {
        var row = Seasons(RenderWithAFullMissingRow())[0].QuerySelectorAll("li")[2];

        Assert.Equal(
            ["episode-number", "episode-title", "episode-air", "episode-runtime", "episode-missing"],
            row.Children.Where(c => c.TagName == "SPAN").Select(c => c.GetAttribute("class")));

        Assert.Equal(["3", "The Missing One", "2015-05-11", "48m", "Missing"],
                     row.Children.Select(c => c.TextContent.Trim()));

        // The facts are NOT in the link, which is the owner's decision, and the link's name is the
        // episode's name alone.
        Assert.Equal("The Missing One", row.QuerySelector("span.episode-title > a")!.TextContent.Trim());
        Assert.Empty(row.QuerySelectorAll("span.episode-title .episode-air, span.episode-title .episode-runtime"));
        Assert.Empty(row.QuerySelectorAll("a .episode-air, a .episode-runtime, time"));
    }

    /// <remarks>
    /// <b>NEITHER FACT IS PADDED, which is about 3,000 of the catalogue's 18,213 rows.</b> "The Second"
    /// carries no air date and no runtime, so its row holds the number and the title and nothing else --
    /// not "Unknown", not an empty span, and not a cell with a gap beside it. The fixture's own remark
    /// used to say the page printed none of an episode's optional fields; two of them are printed now, and
    /// this is the row that says the other state still renders nothing.
    /// </remarks>
    [Fact]
    public void AnEpisodeTheFileHoldsNoAirDateOrRuntimeForPrintsNeither()
    {
        var row = Seasons(Render())[0].QuerySelectorAll("li")[1];

        Assert.Equal(["episode-number", "episode-title"],
                     row.Children.Where(c => c.TagName == "SPAN").Select(c => c.GetAttribute("class")));
        Assert.Equal("2 The Second", string.Join(" ", row.QuerySelectorAll("span").Select(s => s.TextContent.Trim())));
    }

    /// <remarks>
    /// <b>A ZERO RUNTIME IS AN ABSENT ONE AND "0m" WOULD BE A FALSE FACT.</b> <c>EpisodeRecord.Rt</c> is
    /// <c>int?</c> AND can be zero -- TMDB really does answer 0 for an episode that has not aired -- so a
    /// guard written on null alone renders "0m", which states that the episode runs for no time rather
    /// than that nothing is known about how long it runs. It is the error class the film page's Vote guard
    /// prevents ("0.0/10" on a film nobody looked up), and the episode page's byline guards it in the same
    /// words. The air date is scripted away with it so that a row left with neither still renders neither.
    /// </remarks>
    [Fact]
    public void AnEpisodeWhoseRuntimeIsZeroPrintsNoRuntimeRatherThanZeroMinutes()
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.SeriesFiles
            .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;
        var scripted = json.Replace(
            "\"air\":\"2015-04-27\",\"rt\":52", "\"air\":\"\",\"rt\":0", StringComparison.Ordinal);

        Assert.NotEqual(json, scripted);

        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(scripted));

        var row = Seasons(this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug))[0]
            .QuerySelectorAll("li")[0];

        Assert.Equal(["episode-number", "episode-title"],
                     row.Children.Where(c => c.TagName == "SPAN").Select(c => c.GetAttribute("class")));
        Assert.DoesNotContain("0m", row.TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// Where the match IS trusted the list is the whole season, owned or not, because the page's subject is
    /// then the series and the gap in the library is the thing worth seeing.
    /// </remarks>
    [Fact]
    public void EveryEpisodeOfASeasonIsListedWhereTheMatchIsTrusted()
    {
        var cut = Render();

        Assert.Equal([4, 2, 3], Seasons(cut).Select(s => Rows(s).Count));
    }

    /// <remarks>
    /// <b>The untrusted side of the one condition.</b> Both of these are the same defect seen twice: a
    /// denominator states a gap in the owner's library, and a "Missing" mark names an episode he may never
    /// have had, each on the authority of a match that scored below the accept threshold. The fixture's
    /// season 1 holds owned and unowned episodes together, so a page that merely dropped the MARK would
    /// still leave the unowned rows here with nothing to tell them apart.
    /// </remarks>
    [Fact]
    public void AnUncertainMatchListsOnlyWhatTheOwnerHasAndMarksNothingMissing()
    {
        var cut = Render(AnnouncerTestExtensions.UncertainShowSlug);

        Assert.Equal(["1 Owned One", "3 Owned Two"], Rows(Seasons(cut)[0]));
        Assert.Empty(Rows(Seasons(cut)[1]));
        Assert.Empty(cut.FindAll(".episode-missing"));

        // THE Rows ASSERTION ABOVE CANNOT TELL THE TWO STATES APART AND THESE TWO CAN. Rows is
        // QuerySelectorAll("li"), which comes back empty whether the season's list is empty or absent, so
        // on its own it would pass a page that rendered a ul with no listitem in it -- a structure contract
        // the page would not keep. The season the owner holds nothing of renders no list at all, and the
        // Single is what stops that Empty from passing on a page which rendered no list anywhere.
        Assert.Single(Seasons(cut)[0].QuerySelectorAll(".episode-list"));
        Assert.Empty(Seasons(cut)[1].QuerySelectorAll(".episode-list"));
    }

    /// <remarks>
    /// The counts an untrusted page MAY state: how many episodes the owner has, with no total beside them,
    /// in the byline, in the season names and in the Details list -- the three places the trusted form
    /// appears -- and the band's own words in the same breath so the shorter form has a reason.
    /// </remarks>
    [Theory]
    [InlineData(AnnouncerTestExtensions.UncertainShowSlug, "Needs review", "2 episodes", "Season 1, 2 episodes")]
    [InlineData(AnnouncerTestExtensions.UnmatchedShowSlug, "Not matched", "3 episodes", "Season unknown, 3 episodes")]
    public void AnUntrustedMatchDropsEveryTotalAndSaysWhyInTheBandsOwnWords(
        string slug, string badge, string episodes, string firstSeason)
    {
        var cut = Render(slug);

        Assert.Equal(badge, cut.Find(".show-match").TextContent);
        Assert.Contains(episodes, Text(cut, ".show-byline span"));
        Assert.Contains(episodes, Text(cut, ".facts dd"));
        Assert.Equal(firstSeason, Text(cut, "details.season > summary")[0]);
        Assert.DoesNotContain(" of ", string.Join(" | ", Text(cut, ".show-byline span")));
    }

    /// <remarks>
    /// The unmatched shape the real library has: no year and no poster, and every episode the owner holds
    /// in the unplaced bucket, so there is no numbered season to report and no Seasons row in the facts.
    /// </remarks>
    [Fact]
    public void AnUnmatchedSeriesRendersWhatItHasAndClaimsNothingItDoesNot()
    {
        var cut = Render(AnnouncerTestExtensions.UnmatchedShowSlug);

        Assert.Equal("An Unlisted Series", cut.Find("h1").TextContent);
        Assert.Equal(["3 episodes", "Not matched"], Text(cut, ".show-byline span"));
        Assert.Empty(cut.FindAll("img.show-poster"));
        Assert.Equal(["Genre", "Episodes"], Text(cut, ".facts dt"));
        Assert.Single(Seasons(cut));
    }

    /// <remarks>
    /// <b>The fourth state</b>, which no series in the owner's library is in today. Without it the page
    /// would render a heading, a byline and the Details list with a silent gap where the seasons belong. No
    /// "Seasons" heading either: a heading over nothing is a section that is not there.
    /// </remarks>
    [Fact]
    public void ASeriesWithNoSeasonsSaysSoAndRendersNoSeasonsHeading()
    {
        var cut = Render(AnnouncerTestExtensions.BareShowSlug);

        Assert.Equal(ShowDetail.NoEpisodeList, cut.Find(".no-episodes").TextContent);
        Assert.Empty(Seasons(cut));
        // "Your library" is the poster frame's hidden heading, first in the document and present whatever the
        // record holds, so it is named here rather than filtered out.
        Assert.Equal(["Your library", "Details"], Text(cut, "h2"));
        Assert.Equal(["Genre", "Content rating", "First aired"], Text(cut, ".facts dt"));
    }

    /// <remarks>
    /// A slug no series answers is a wrong ADDRESS and not a fetch that failed, so it offers no Try again:
    /// no number of retries will resolve it, and a button that cannot help is worse than none. The heading
    /// is the claim the page can stand behind -- this address, not the library.
    /// </remarks>
    [Fact]
    public void AnAddressNoSeriesAnswersSaysSoAndOffersNoTryAgain()
    {
        var cut = Render("a-slug-no-series-has");

        Assert.Equal(ShowDetail.NotFoundHeading, cut.Find("h1").TextContent);
        Assert.Equal(ShowDetail.NoSuchShow, cut.Find(".show-state p").TextContent);
        Assert.Empty(cut.FindAll(".try-again"));
        Assert.Empty(Seasons(cut));
    }

    /// <remarks>
    /// And the failure, which is the one that DOES offer the button. "Series unavailable" deliberately does
    /// not say the series does not exist: a failed fetch knows nothing at all about that.
    /// </remarks>
    [Fact]
    public void AFailedFetchSaysSoAndOffersTryAgain()
    {
        var cut = Render(outcome: CatalogOutcome.Failed);

        Assert.Equal(ShowDetail.UnavailableHeading, cut.Find("h1").TextContent);
        Assert.Equal(ShowDetail.CouldNotLoad, cut.Find(".show-state p").TextContent);
        Assert.NotNull(cut.Find("button.try-again"));
    }

    /// <remarks>
    /// <b>A RETRY THAT LANDS AFTER THE READER HAS REACHED ANOTHER SERIES MUST NOT WRITE ITS SERIES OVER
    /// HIS.</b> The fetch fails, he presses Try again, and before it resolves he goes BACK to another series
    /// -- Back is the route, since the failed state renders no links of its own. CatalogService caches
    /// tv/{slug}.json per slug, so the new address's fetch finishes while the retry is still held, and the
    /// retry's continuation then had nothing stopping it from assigning the OLD series: one series' page
    /// under another's address.
    /// <para>
    /// The guard cannot be on the page's own fetch bookkeeping, which is why this is worth a test:
    /// OnParametersSetAsync keeps that level with the address, so by the time the stale retry lands the two
    /// agree. The retry compares against the slug IT was issued for. The episode page carries the same
    /// guard and <c>EpisodeDetailTests</c> pins it there; the films page needs none, because its retry
    /// re-fetches the whole catalog and finds its record from the current route parameter afterwards.
    /// </para>
    /// </remarks>
    [Fact]
    public async Task ARetryThatLandsAfterTheReaderHasReachedAnotherSeriesIsDiscarded()
    {
        var gate = new StubCatalog.Gate();
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Shows, AnnouncerTestExtensions.ShowsResponder(CatalogOutcome.Ready));
        stub.Serves(
            StubCatalog.Series(AnnouncerTestExtensions.UncertainShowSlug),
            AnnouncerTestExtensions.SeriesResponder(
                AnnouncerTestExtensions.UncertainShowSlug, CatalogOutcome.Ready));
        stub.Serves(
            StubCatalog.Series(AnnouncerTestExtensions.ShowSlug),
            AnnouncerTestExtensions.SeriesResponder(AnnouncerTestExtensions.ShowSlug, CatalogOutcome.Failed),
            gate.Holding(
                AnnouncerTestExtensions.SeriesResponder(
                    AnnouncerTestExtensions.ShowSlug, CatalogOutcome.Ready)));

        var cut = this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug);

        // NOT AWAITED: the retry's fetch is held open, so the handler's task does not complete here.
        var retry = cut.Find("button.try-again").ClickAsync(new());

        cut.Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.UncertainShowSlug);

        Assert.Equal("A Doubtful Series", cut.Find("h1").TextContent);

        gate.Open();
        await retry;

        Assert.Equal("A Doubtful Series", cut.Find("h1").TextContent);
    }

    /// <remarks>
    /// SC 3.2.3 Consistent Navigation and SC 3.2.4 Consistent Identification: "Details" and
    /// "Additional information" say the same thing about a series as about a film, at the same
    /// level and in the same order, so a reader who has learned one page has learned the other. "Seasons" is
    /// the only heading with no counterpart, because a film has no seasons -- and the owner's own two
    /// sections come first on both, which is the half of this that he notices.
    /// </remarks>
    [Fact]
    public void TheHeadingsAreTheFilmPagesHeadingsAtTheSameLevel()
    {
        var series = Render();

        using var film = new BunitContext();
        film.JSInterop.Mode = JSRuntimeMode.Loose;
        film.AddAnnouncer();

        var filmHeadings = film.RenderAppAt(AnnouncerTestExtensions.FilmAddress)
            .FindAll("h2").Select(h => h.TextContent.Trim()).ToList();

        Assert.Equal(
            ["Your library", "Seasons", "Details", "Additional information"], Text(series, "h2"));

        Assert.Equal("Your library", filmHeadings.FirstOrDefault());
        Assert.Contains("Details", filmHeadings);
        Assert.Contains("Additional information", filmHeadings);

        // No h3 anywhere: a heading per season would put every season in the rotor's heading list with its
        // contents hidden whenever the disclosure is closed, which reads as an empty section to anyone
        // navigating by heading. The seasons are siblings under one heading instead.
        Assert.Empty(series.FindAll("h3"));
    }

    /// <remarks>
    /// <b>The ruling this replaces, and why it changed.</b> This test asserted that NOTHING in a row was
    /// focusable, because the page can meet 559 rows and a tab stop apiece would make the keyboard route
    /// past the page longer than the page itself. The owner asked on 2026-12-01 to reach one episode's
    /// details, and the measurement behind the old ruling was of a page with every season open at once:
    /// seasons are closed <c>details</c> and the inside of a closed disclosure is not a tab stop
    /// (<c>TabStops.cs:52</c>), so the reachable cost is ONE OPEN SEASON. That is measured in
    /// <c>OneOpenSeasonCostsOneTabStopPerEpisodeAndAClosedOneCostsNone</c> rather than argued here.
    /// <para>
    /// What has NOT changed: the link is the episode TITLE alone. The number and the "Missing" mark stay as
    /// plain text outside it, so the link's accessible name is the episode's name and not
    /// "3 The Missing One Missing", and nothing in a row carries a label, a role or a tabindex of its own.
    /// </para>
    /// <para>
    /// THESE LINKS ARE AXE-MEASURED, which this paragraph used to deny. The ARRIVAL scan of /tv/{slug} does
    /// land with every season closed, so axe sees no anchor in any row there -- that half was true -- but
    /// <c>DomStateTests.TheSeriesPageWithItsSeasonsOpenIsClean</c> opens every season and scans the state
    /// the links are in. It asserts the links are there before it scans, so a page that stopped rendering
    /// them fails rather than passing with nothing to check. A detailed run of that row reported
    /// <c>link-name</c>, <c>listitem</c> and <c>target-size</c> among the APPLICABLE rules and
    /// <c>link-in-text-block</c> among the inapplicable -- the row is a grid, so the link's nearest block
    /// ancestor is the title cell holding nothing but the link, and a link alone in its block is not a link
    /// in a block of text. The scan went in with the episode page and the measurement was recorded a commit
    /// later; this paragraph was written before either and was never revisited.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOnlyFocusableThingInARowIsTheEpisodeTitleLink()
    {
        var cut = Render();

        foreach (var season in Seasons(cut))
        {
            Assert.Empty(season.QuerySelectorAll("li button, li input, li select, li [tabindex]"));

            // aria-describedby AND title ARE IN THIS LIST FOR THE FACTS' SAKE. The owner put the air date
            // and the runtime OUTSIDE the link so the link's name stays the episode's name; a describedby
            // from the link to those spans, or the facts in an aria-label, puts them straight back into its
            // announcement and makes a linear reader hear each twice -- and an aria-label carrying visible
            // words is SC 2.5.3 Label in Name as well. A title attribute is already banned on the tile.
            Assert.Empty(season.QuerySelectorAll(
                "li [aria-label], li [aria-labelledby], li [aria-describedby], li [title], li [role]"));

            foreach (var li in season.QuerySelectorAll("li"))
            {
                // Two structural facts, then the one that is about WORDS. The anchor is INSIDE the title span
                // and is the only one in the row, so the number and the mark are the spans either side of it.
                // That says nothing about what the anchor CONTAINS: an empty anchor with the title rendered
                // beside it passes both lines below, and so does a link that swallowed the number, because
                // the row-text test reads the span and not the anchor. The anchors' own text is pinned by the
                // literal list after the loop.
                Assert.Single(li.QuerySelectorAll("a"));
                Assert.NotNull(li.QuerySelector("span.episode-title > a"));
            }
        }

        // THE LINK'S ACCESSIBLE NAME, AS LITERALS (SC 2.4.4, SC 4.1.2). Every anchor's text in DOM order,
        // against the TheBureau fixture's own episode titles written out: season 1, season 2, then the
        // unplaced bucket last, each sorted by episode number. Nothing here is computed by the page, so an
        // empty anchor, or one carrying the number or the mark, fails with the text it actually held.
        Assert.Equal(
            ["Pilot", "The Second", "The Missing One", "The Fourth",
             "Return", "Cover",
             "A Row That Matched Nothing", "Another Stray Row", "Another Stray Row!"],
            Seasons(cut).SelectMany(s => s.QuerySelectorAll("li a")).Select(a => a.TextContent));

        // The disclosures themselves, so the loop above is not reading an empty section.
        Assert.Equal(3, cut.FindAll("details.season > summary").Count);
    }

    /// <remarks>
    /// THE ROUTE'S SLUG, NOT THE RECORD'S. The doubtful series' file spells its own slug differently from
    /// the index and the route, which is the one fixture on which the two can be told apart; the rows'
    /// addresses must carry the route's.
    /// </remarks>
    [Fact]
    public void ARowIsAddressedByTheRoutesSlugAndNotTheRecordsOwn()
    {
        var cut = Render(AnnouncerTestExtensions.UncertainShowSlug);

        var hrefs = Seasons(cut)
            .SelectMany(s => s.QuerySelectorAll("li a"))
            .Select(a => a.GetAttribute("href"))
            .ToList();

        Assert.Equal(["tv/a-doubtful-series/s1e1", "tv/a-doubtful-series/s1e3"], hrefs);
    }

    /// <remarks>
    /// The same ruling for the UNPLACED BUCKET, which builds its address in the other arm of
    /// <c>Address</c>. The unlisted series' file spells its own slug differently from the route's, and it
    /// holds nothing but the bucket.
    /// </remarks>
    [Fact]
    public void ABucketRowIsAddressedByTheRoutesSlugAndNotTheRecordsOwn()
    {
        var cut = Render(AnnouncerTestExtensions.UnmatchedShowSlug);

        Assert.Equal(
            ["tv/an-unlisted-series/unknown/tape-1", "tv/an-unlisted-series/unknown/tape-2",
             "tv/an-unlisted-series/unknown/tape-3"],
            Seasons(cut).SelectMany(s => s.QuerySelectorAll("li a")).Select(a => a.GetAttribute("href")));
    }

    /// <remarks>
    /// MEASURED AND NOT ASSERTED AS A NUMBER, because a season of a different length would make a literal
    /// count a lie: the claim is "one stop per episode in an OPEN season, and none for a closed one", which
    /// is what makes the links affordable at 24 seasons.
    /// </remarks>
    [Fact]
    public void OneOpenSeasonCostsOneTabStopPerEpisodeAndAClosedOneCostsNone()
    {
        var cut = Render();
        var seasons = cut.FindAll("details.season");
        var closed = TabStops.Count(cut.Find("#main-content"));

        // THE CLOSED CLAIM, MEASURED: the whole Seasons region costs one stop per SEASON and not one per
        // episode. A link that leaked out of a closed disclosure is a count larger than this.
        Assert.Equal(seasons.Count, TabStops.Count(cut.Find(".show-seasons")));

        seasons[0].SetAttribute("open", "");
        Assert.True(cut.Find("details.season").HasAttribute("open"));

        var opened = TabStops.Count(cut.Find("#main-content"));

        Assert.Equal(closed + seasons[0].QuerySelectorAll("li").Length, opened);
    }

    /// <remarks>
    /// <b>EVERY ROW'S LINK RESOLVES, which is the half of this change no markup assertion can see.</b> The
    /// address is built in <c>Address</c> and read by <c>EpisodeDetail</c>, through <c>EpisodeCode.Format</c>
    /// and <c>EpisodeCode.RowSlug</c>; a drift at either end renders a page of links to the not-found state
    /// and fails nothing. Driven through the router so that it is the two grammars meeting rather than this
    /// page's own string read back to itself.
    /// <para>
    /// THE TWO COLLIDING BUCKET ROWS ARE NAMED HERE RATHER THAN FILTERED OUT. "Another Stray Row!" and
    /// "Another Stray Row" differ in name and fold to one slug, so the first row's link reaches the SECOND
    /// row's page -- the one the episode page resolves first in reading order. That is a known limitation,
    /// and the episode page says so on arrival in its shared-name sentence. A test that skipped the row
    /// would leave the series page's side of it unrecorded.
    /// <para>
    /// The same class is reachable another way: <c>EpisodeCode.RowSlug</c> falls back to "episode" for a
    /// nameless row, so two nameless stray rows in one series would share an address too. No fixture covers
    /// it and it is not asserted; it is recorded here beside the collision it resembles.
    /// </para>
    /// </para>
    /// </remarks>
    [Fact]
    public void EveryEpisodeLinkReachesAnEpisodePageAndNotTheNotFoundState()
    {
        var cut = Render();
        var nav = Services.GetRequiredService<NavigationManager>();

        // Collected BEFORE the first navigation: the rows are gone from the DOM once the router renders the
        // episode page over them.
        var rows = Seasons(cut)
            .SelectMany(s => s.QuerySelectorAll("li"))
            .Select(li => (Title: li.QuerySelector(".episode-title")!.TextContent.Trim(),
                           Href: li.QuerySelector("a")!.GetAttribute("href")!))
            .ToList();

        // 3 in the unplaced bucket + 4 in season 1 + 2 in season 2, counted from the TheBureau fixture in
        // AnnouncerTestExtensions.cs, so a row silently dropped from the page fails here before the loop.
        Assert.Equal(9, rows.Count);

        // THE COLLISION, ON RECORD AT THE SERIES PAGE: the two rows are given the same address, spelled out.
        Assert.Equal(
            ["tv/the-bureau/unknown/another-stray-row", "tv/the-bureau/unknown/another-stray-row"],
            rows.Where(r => r.Title.StartsWith("Another Stray Row", StringComparison.Ordinal))
                .Select(r => r.Href));

        foreach (var (title, href) in rows)
        {
            nav.NavigateTo(href);

            var heading = cut.Find("h1").TextContent;

            Assert.NotEqual(EpisodeDetail.NotFoundHeading, heading);
            Assert.Equal(title == "Another Stray Row!" ? "Another Stray Row" : title, heading);
        }
    }

    /// <remarks>
    /// <c>@key</c> is on the episode NUMBER, so two rows in one season sharing a number would make Blazor's
    /// diff ambiguous -- and the unplaced bucket is where that nearly happened: a fixture that numbered
    /// every unplaced episode 0 looked exactly right on screen. <c>TvPipeline</c> numbers them from 1.
    /// </remarks>
    [Fact]
    public void NoTwoEpisodeRowsInOneSeasonShareTheirNumber()
    {
        var cut = Render();

        foreach (var season in Seasons(cut))
        {
            var numbers = season.QuerySelectorAll(".episode-number").Select(n => n.TextContent).ToList();

            Assert.NotEmpty(numbers);
            Assert.Equal(numbers.Count, numbers.Distinct(StringComparer.Ordinal).Count());
        }
    }

    /// <remarks>
    /// The poster is DECORATIVE: the title is the h1 immediately above it, so alt text here would be the
    /// series named twice. The dimensions are the intrinsic size of a w342 rendition, which is what lets the
    /// browser reserve the box before the TMDB CDN answers -- it matters most under magnification.
    /// </remarks>
    [Fact]
    public void TheSeriesPosterIsDecorativeAndNamesNothing()
    {
        var poster = Render().Find("img.show-poster");

        Assert.Equal("", poster.GetAttribute("alt"));
        Assert.Equal("342", poster.GetAttribute("width"));
        Assert.Equal("513", poster.GetAttribute("height"));
        Assert.Equal("lazy", poster.GetAttribute("loading"));
    }

    /// <remarks>
    /// The owner's own columns from the record store: the part of the page no code here interprets. A series
    /// with none of them renders no section at all rather than an empty list under a heading.
    /// <para>
    /// <b>SORTED, AND A BLANK VALUE DROPPED, WHICH THIS PAGE DID NOT DO BEFORE IT CALLED ExtraFields.</b>
    /// The fixture's series carries <c>Shelf</c>, an empty-valued <c>Disc</c>, a space-valued <c>Spine</c>
    /// and <c>Box</c>, in that order. <c>Disc</c> rendered an empty <c>dd</c> here -- a reader heard the
    /// term and then silence, and nothing automated reported it -- and <c>Box</c> came after <c>Shelf</c>
    /// because the page printed the dictionary's own order. Both are this assertion now. <c>Spine</c> is
    /// the half a LENGTH cannot see: one space is a Length of 1, so it renders the same empty-sounding
    /// <c>dd</c> under a filter that only drops the empty string.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheOwnersOwnColumnsAreTheAdditionalInformationSectionAndNothingElseIs()
    {
        var withExtra = Render();

        Assert.Contains("Additional information", Text(withExtra, "h2"));
        Assert.Equal(["Genre", "Content rating", "First aired", "Seasons", "Episodes", "Box", "Shelf"],
                     Text(withExtra, ".facts dt"));
        Assert.Contains("C1", Text(withExtra, ".facts dd"));
        Assert.DoesNotContain("Disc", Text(withExtra, ".facts dt"));
        Assert.DoesNotContain("Spine", Text(withExtra, ".facts dt"));

        using var bare = new BunitContext();
        bare.JSInterop.Mode = JSRuntimeMode.Loose;
        bare.AddAnnouncer();

        var noExtra = bare.RenderAppAt("/tv/" + AnnouncerTestExtensions.UncertainShowSlug);

        Assert.DoesNotContain(
            "Additional information", noExtra.FindAll("h2").Select(h => h.TextContent.Trim()));
    }

    /// <remarks>
    /// <b>Why the page fetches in OnParametersSetAsync and not OnInitializedAsync.</b> Blazor reuses this
    /// component when the router moves between two addresses on the same template, so initializing once
    /// would leave the second series rendering the FIRST one's episodes under its own title -- a page that
    /// is wrong about the owner's library and looks entirely healthy. The link out of a series' own page
    /// does not exist yet; the browser's address bar is enough to reach this.
    /// </remarks>
    [Fact]
    public void MovingFromOneSeriesToAnotherRendersTheSecondSeriesEpisodes()
    {
        var cut = Render();
        Assert.Equal("The Bureau", cut.Find("h1").TextContent);

        Services.GetRequiredService<NavigationManager>()
            .NavigateTo("/tv/" + AnnouncerTestExtensions.UncertainShowSlug);

        Assert.Equal("A Doubtful Series", cut.Find("h1").TextContent);
        Assert.Equal(["1 Owned One", "3 Owned Two"], Rows(Seasons(cut)[0]));
    }

    /// <remarks>
    /// <b>THE OWNER'S FALLBACK OF 2026-12-22: A ROW WITH A BLANK TITLE STILL NAMES ITS LINK.</b> The title is
    /// the one link in a row, so a blank one rendered a link with NO ACCESSIBLE NAME AT ALL -- SC 2.4.4 Link
    /// Purpose and SC 4.1.2 Name, Role, Value together, and a target a keyboard reader reaches and cannot
    /// identify. Nothing prevents a blank: TMDB returns an empty name for an episode that has not aired,
    /// <c>TvPipeline</c> writes the name straight through, and <c>RecordStoreReader</c> refuses a blank row
    /// name and a blank extra key while having no rule against a blank title. No episode in the owner's
    /// catalogue is blank today.
    /// <para>
    /// A NUMBERED row takes its number -- which is beside it in the row as plain text, so the two agree --
    /// and a BUCKET row takes "Unplaced episode" with no number in it at all, because the bucket's numbers
    /// are assigned in name order among the strays and renumber whenever any of them is placed.
    /// </para>
    /// <para>
    /// Scripted onto this one test rather than into the shared fixture, which six suites read: a blank title
    /// in it would make the row assertions above read a fallback where they mean to read a record's own text.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("The Fourth", 0, "4 Episode 4")]
    [InlineData("A Row That Matched Nothing", 2, "1 Unplaced episode")]
    public void AnEpisodeWithNoTitleStillGivesItsLinkAName(string was, int season, string expected)
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.SeriesFiles
            .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;
        var blanked = json.Replace($"\"t\":\"{was}\"", "\"t\":\"\"", StringComparison.Ordinal);

        // A replacement that matched nothing would leave the title in place and this would assert a fallback
        // against a record that still has a name -- green for the wrong reason, and invisible.
        Assert.NotEqual(json, blanked);

        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(blanked));

        var cut = this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug);

        // Ordered puts the numbered seasons first and the bucket last, so index 0 is season 1 and index 2
        // is the bucket.
        Assert.Contains(expected, Rows(Seasons(cut)[season]));

        // AND THE NAME IS THE LINK'S, not text beside it: the fallback has to be inside the anchor or the
        // row reads right and the link is still nameless.
        var named = Seasons(cut)[season]
            .QuerySelectorAll("span.episode-title > a")
            .Select(a => a.TextContent.Trim())
            .ToList();

        Assert.Contains(expected[(expected.IndexOf(' ') + 1)..], named);
        Assert.DoesNotContain("", named);
    }

    /// <remarks>
    /// <b>OWNER DECISION, 2026-12-22: A SEASON EMPTY IN THE PUBLISHED FILE SAYS SO INSIDE ITS DISCLOSURE.</b>
    /// A trusted match announces the season, nobody has filled it in, and opening it gave a blank panel. The
    /// summary already counts -- "Season 3, 0 of 0 episodes" -- so nobody was misled; what was missing was
    /// anything telling a reader who opened it that there was nothing to open. This is live on one series
    /// whose season 3 is empty at source.
    /// <para>
    /// <b>SCRIPTED HERE AND DELIBERATELY NOT IN THE SHARED FIXTURE.</b> The remark on
    /// <c>AnnouncerTestExtensions.TheBureau</c> measured the cost of adding this season to it: eight
    /// assertions across six tests, two of which are not numbers to bump -- one counts the disclosures "so
    /// the loop above is not reading an empty section" and one asserts a season's episode numbers are not
    /// empty, and an empty season makes each vacuous for that season. That remark names this branch as the
    /// one left uncovered; it is covered here instead.
    /// </para>
    /// </remarks>
    [Fact]
    public void ASeasonTheFileListsWithNothingInItSaysSoInsideItsDisclosure()
    {
        var (_, stub) = this.AddAnnouncerAndCatalog(
            AnnouncerTestExtensions.Responder(CatalogOutcome.Ready));
        stub.Serves(StubCatalog.Meta, AnnouncerTestExtensions.MetaResponder(CatalogOutcome.Ready));

        var json = AnnouncerTestExtensions.SeriesFiles
            .First(f => f.Slug == AnnouncerTestExtensions.ShowSlug).Json;
        var withEmpty = json.Replace(
            "\"seasons\":[", "\"seasons\":[{\"n\":3,\"owned\":0,\"total\":0,\"eps\":[]},",
            StringComparison.Ordinal);

        // A replacement that matched nothing would leave the fixture alone and every assertion below would
        // then be about a season that is not there.
        Assert.NotEqual(json, withEmpty);

        stub.Serves(StubCatalog.Series(AnnouncerTestExtensions.ShowSlug), StubCatalog.Json(withEmpty));

        var cut = this.RenderAppAt("/tv/" + AnnouncerTestExtensions.ShowSlug);
        var seasons = Seasons(cut);

        // Ordered sorts the numbered seasons by number and puts the bucket last, so season 3 is the third of
        // four -- the file writes it FIRST, which is what makes that failable.
        var third = seasons[2];

        Assert.Equal("Season 3, 0 of 0 episodes", third.QuerySelector("summary")!.TextContent.Trim());
        Assert.Empty(third.QuerySelectorAll("li"));
        Assert.Empty(third.QuerySelectorAll("ul"));

        var said = third.QuerySelector("p.no-episodes")!.TextContent.Trim();

        Assert.Equal(ShowDetail.EmptySeasonInList(3), said);
        Assert.Contains("Season 3 lists no episode", said, StringComparison.Ordinal);
        Assert.Contains("published series file", said, StringComparison.Ordinal);

        // IT ASKS FOR NOTHING: there is no control in this disclosure, so an instruction would be the defect
        // SC 3.3.3 is about. The editor's own sentence for this shape settles it in the same words.
        Assert.DoesNotContain("Choose", said, StringComparison.Ordinal);
        Assert.Empty(third.QuerySelectorAll("button, a, input, select"));

        // AND THE SEASONS THAT DO LIST EPISODES ARE UNTOUCHED, which is the half a sentence rendered
        // unconditionally would break.
        Assert.Equal(["1 Pilot 2015-04-27 52m", "2 The Second", "3 The Missing One Missing", "4 The Fourth"],
                     Rows(seasons[0]));
        Assert.Empty(seasons[0].QuerySelectorAll("p.no-episodes"));
    }

    /// <remarks>
    /// <b>THE OTHER CAUSE OF AN EMPTY SEASON KEEPS THE ANSWER IT WAS GIVEN ON 2026-12-21: SILENCE HERE.</b>
    /// Below the accept threshold the episode list may belong to a different series, so the page lists only
    /// what the owner HAS -- and a season he holds nothing of lists nothing however many episodes the source
    /// claims. The owner was asked and chose to state that once, in the byline, rather than on every empty
    /// season; the byline's own paragraph records the argument on both sides. The sentence added for the
    /// source-empty cause must not leak into this one, and the Trusted test in the markup is the whole
    /// mechanism that keeps it out.
    /// <para>
    /// "a-doubtful-series" is mc 0.55 with season 2 holding two episodes the owner has never had, which is
    /// this shape in the shared fixture: the page renders the disclosure, the summary counts "0 episodes",
    /// and the panel is empty by the FILTER rather than by the file.
    /// </para>
    /// </remarks>
    [Fact]
    public void ASeasonEmptiedByTheTrustConditionStillSaysNothingInsideItsDisclosure()
    {
        var cut = Render(AnnouncerTestExtensions.UncertainShowSlug);
        var second = Seasons(cut)[1];

        Assert.Equal("Season 2, 0 episodes", second.QuerySelector("summary")!.TextContent.Trim());
        Assert.Empty(second.QuerySelectorAll("li"));

        // No sentence at all, and specifically not the source-empty one: this season is NOT empty in the
        // file -- it lists two episodes -- so that sentence would be a false claim about the published data.
        Assert.Empty(second.QuerySelectorAll("p.no-episodes"));
        Assert.DoesNotContain("lists no episode", cut.Markup, StringComparison.Ordinal);

        // The reason IS on the page, once, where the owner put it.
        Assert.Contains("Needs review", Text(cut, ".show-byline span"));
    }
}
