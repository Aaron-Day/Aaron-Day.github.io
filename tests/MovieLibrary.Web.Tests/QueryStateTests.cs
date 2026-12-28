using Bunit;
using Bunit.TestDoubles;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MovieLibrary.Core.Matching;
using MovieLibrary.Web.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The address contract, both directions, with no page in the way: what an address asks for, what a choice
/// writes, and that the two agree about every state the panel can produce.
/// </summary>
public class QueryStateTests : BunitContext
{
    private static FilterState Read(string? q = null, string? conf = null, string[]? genre = null,
                                    string[]? decade = null, string[]? cert = null, string? sort = null, string? fav = null,
                                    string? list = null, FilterState? wall = null) =>
        QueryState.Read(new LocalOnlyFields(Shown: true), q, conf, genre, decade, cert, sort, fav, list,
            wall ?? FilterState.Default);

    private static readonly FilterState Films =
        FilterState.Unfiltered(SortOrder.Franchise, offersFranchiseOrder: true);

    // ================================================================ reading

    [Fact]
    public void AnEmptyAddressIsTheDefaultState()
    {
        Assert.Equal(QueryState.Canonical(FilterState.Default, 1), QueryState.Canonical(Read(), 1));
        Assert.Equal(1, QueryState.ReadPage(null));
    }

    [Fact]
    public void EveryParameterizReadIntoItsField()
    {
        var state = Read(q: "  lynch ", conf: "unmatched", genre: ["35", "18"], decade: ["1990", "unknown"], sort: "runtime");

        Assert.Equal("lynch", state.Query);
        Assert.Equal(Confidence.Unmatched, state.Band);
        Assert.Equal(new[] { 18, 35 }, state.Genres);
        Assert.Equal(new[] { 1990 }, state.Decades);
        Assert.True(state.YearUnknown);
        Assert.Equal(SortOrder.Runtime, state.Sort);
    }

    [Theory]
    [InlineData("uncertain", Confidence.Uncertain)]
    [InlineData("UNMATCHED", Confidence.Unmatched)]
    [InlineData("confident", null)]
    [InlineData("", null)]
    [InlineData("all", null)]
    [InlineData(null, null)]
    public void OnlyTheTwoBandsThePanelOffersAreReadFromTheAddress(string? conf, Confidence? expected)
    {
        Assert.Equal(expected, Read(conf: conf).Band);
    }

    /// <remarks>
    /// The router converts a typed parameter itself and THROWS on a value it cannot parse (MEASURED: "Cannot
    /// parse the value 'abc' as type 'System.Int32'"). Every parameter is therefore a string and this is the
    /// parsing, and none of these may throw or filter.
    /// </remarks>
    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("-3")]
    [InlineData("0")]
    [InlineData("+5")]
    [InlineData(" 7")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    public void AValueThatIsNotAPositiveWholeNumberIsNoFilterAndNeverThrows(string junk)
    {
        var state = Read(genre: [junk], decade: [junk]);

        Assert.Empty(state.Genres);
        Assert.Empty(state.Decades);
        Assert.Equal(1, QueryState.ReadPage(junk));
        Assert.False(state.IsFiltering);
    }

    [Theory]
    [InlineData("1", 1)]
    [InlineData("12", 12)]
    [InlineData("0", 1)]
    [InlineData("-2", 1)]
    [InlineData("x", 1)]
    [InlineData(null, 1)]
    public void APageIsAPositiveWholeNumberOrTheFirst(string? page, int expected)
    {
        Assert.Equal(expected, QueryState.ReadPage(page));
    }

    [Fact]
    public void RepeatedAndUnorderedValuesAreSortedAndDistinct()
    {
        var state = Read(genre: ["35", "18", "35", "28"], decade: ["1999", "1990", "1980", "UNKNOWN"]);

        Assert.Equal(new[] { 18, 28, 35 }, state.Genres);
        Assert.Equal(new[] { 1980, 1990 }, state.Decades);   // 1999 is the 1990s
        Assert.True(state.YearUnknown);
    }

    [Theory]
    [InlineData("year", SortOrder.Year)]
    [InlineData("YEAR", SortOrder.Year)]
    [InlineData("runtime", SortOrder.Runtime)]
    [InlineData("title", SortOrder.Title)]
    [InlineData("franchise", SortOrder.Franchise)]
    public void ASortTheWallOffersIsReadByNameWhateverItsDefaultIs(string sort, SortOrder expected)
    {
        Assert.Equal(expected, Read(sort: sort, wall: Films).Sort);
        Assert.Equal(expected, Read(sort: sort, wall: FilterState.Unfiltered(SortOrder.Title, true)).Sort);
    }

    /// <remarks>
    /// Read as the wall's default and therefore dropped by the next write, so the address stops naming an
    /// order the select has no option for.
    /// </remarks>
    [Theory]
    [InlineData("franchise", SortOrder.Title)]
    [InlineData("FRANCHISE", SortOrder.Title)]
    [InlineData("franchise", SortOrder.Year)]
    public void ASortTheWallDoesNotOfferIsReadAsThatWallsDefault(string sort, SortOrder wall)
    {
        var state = Read(sort: sort, wall: FilterState.Unfiltered(wall, offersFranchiseOrder: false));

        Assert.Equal(wall, state.Sort);
        Assert.Equal(string.Empty, QueryState.Canonical(state, 1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("random")]
    public void AnAbsentOrUnknownSortTokenFallsBackToTheWallsOwnDefault(string? sort)
    {
        Assert.Equal(SortOrder.Franchise, Read(sort: sort, wall: Films).Sort);
        Assert.Equal(SortOrder.Title, Read(sort: sort, wall: FilterState.Default).Sort);
    }

    [Theory]
    [InlineData(SortOrder.Franchise)]
    [InlineData(SortOrder.Title)]
    public void TheWallsOwnDefaultIsTheOneValueTheAddressLeavesOut(SortOrder wall)
    {
        var unfiltered = FilterState.Unfiltered(wall, offersFranchiseOrder: true);

        foreach (var sort in Enum.GetValues<SortOrder>())
        {
            var address = QueryState.Canonical(unfiltered with { Sort = sort }, 1);

            Assert.Equal(sort == wall ? string.Empty : "sort=" + QueryState.SortToken(sort), address);
        }
    }

    /// <remarks>
    /// The regression: a chosen Title that the writer omits is read back as the movies wall's default, and the
    /// select snaps away from what the reader picked.
    /// </remarks>
    [Fact]
    public void TitleSpellsItselfInTheFilmsAddressSoTheChoiceSurvivesARoundTrip()
    {
        var (query, nav) = Writer("/movies");

        query.WriteFilters(Films with { Sort = SortOrder.Title });

        var written = Relative(nav);
        Assert.Equal("movies?sort=title", written);

        // The token comes out of the address just written, so the reader is handed what the writer spelled.
        var token = written[(written.IndexOf('=') + 1)..];
        Assert.Equal(SortOrder.Title, Read(sort: token, wall: Films).Sort);
    }

    // ================================================================ the parameters a state writes

    [Fact]
    public void TheDefaultStateWritesNothingAtAll()
    {
        var written = QueryState.ParametersFor(FilterState.Default);

        Assert.Equal(string.Empty, QueryState.Canonical(FilterState.Default, 1));
        Assert.All(written, p => Assert.True(p.Value is null or Array { Length: 0 }, p.Key + " is " + p.Value));
    }

    /// <remarks>An empty search must drop the parameter. It must never write <c>?q=</c>.</remarks>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void AnEmptySearchDropsTheParameterRatherThanWritingAnEmptyOne(string query)
    {
        var written = QueryState.ParametersFor(FilterState.Default with { Query = query });

        Assert.Null(written[QueryState.QueryKey]);
    }

    [Fact]
    public void EveryChoiceIsWrittenUnderItsOwnNameAndNoOtherIs()
    {
        var state = FilterState.Default with { Query = "lynch", Band = Confidence.Uncertain, Sort = SortOrder.Year, YearUnknown = true };
        state = state.WithGenre(35, true).WithGenre(18, true).WithDecade(1990, true);

        Assert.Equal("q=lynch&conf=uncertain&genre=18,35&decade=1990,unknown&sort=year&page=3",
                     QueryState.Canonical(state, 3));
    }

    [Fact]
    public void ThePageIsWrittenOnlyFromTheSecondOnward()
    {
        Assert.Null(QueryState.ParametersFor(FilterState.Default, 1)[QueryState.PageKey]);
        Assert.Equal(2, QueryState.ParametersFor(FilterState.Default, 2)[QueryState.PageKey]);
    }

    // ================================================================ how many to a page

    /// <remarks>
    /// Read like every other value here: anything unusable means NO CHOICE, never a throw and never a
    /// number nothing offers. <c>?size=7</c> is 208 pages of the real library and a picker showing a size
    /// it cannot offer back; <c>?size=5000</c> decodes every poster at once. See <c>Paging.Sizes</c>.
    /// </remarks>
    [Theory]
    [InlineData("20", 20)]
    [InlineData("40", 40)]
    [InlineData("60", 60)]
    [InlineData("100", 100)]
    [InlineData(null, 60)]
    [InlineData("", 60)]
    [InlineData("7", 60)]
    [InlineData("50", 60)]
    [InlineData("5000", 60)]
    [InlineData("0", 60)]
    [InlineData("-20", 60)]
    [InlineData("20.0", 60)]
    [InlineData(" 20", 60)]
    [InlineData("twenty", 60)]
    [InlineData("99999999999999", 60)]
    public void TheSizeIsReadOnlyWhereThePickerOffersIt(string? asked, int expected)
    {
        Assert.Equal(expected, QueryState.ReadSize(asked, null, null));
    }

    /// <remarks>
    /// The default is DROPPED, like every other default here, so the address of an unfiltered first page
    /// at sixty to a page is still just <c>/movies</c>.
    /// </remarks>
    [Fact]
    public void TheSizeIsWrittenOnlyWhenItIsNotTheDefault()
    {
        Assert.Null(QueryState.ParametersFor(FilterState.Default, 1, Paging.DefaultSize)[QueryState.SizeKey]);
        Assert.Equal(20, QueryState.ParametersFor(FilterState.Default, 1, 20)[QueryState.SizeKey]);
        Assert.Equal(string.Empty, QueryState.Canonical(FilterState.Default, 1, Paging.DefaultSize));
        Assert.Equal("size=20", QueryState.Canonical(FilterState.Default, 1, 20));
    }

    /// <remarks>
    /// <b>The size is part of the comparable address, and that is what makes a change of it ADOPTABLE.</b>
    /// The walls tell their own echo from a link followed by comparing canonical strings: if the size were
    /// not in that string, an address differing only in its size would compare equal to what the page last
    /// wrote and be dropped as the page's own echo, leaving the grid on a size the address denies.
    /// </remarks>
    [Fact]
    public void TwoAddressesDifferingOnlyInTheirSizeAreNotTheSameAddress()
    {
        Assert.NotEqual(QueryState.Canonical(FilterState.Default, 1, 20),
                        QueryState.Canonical(FilterState.Default, 1, 40));
    }

    /// <remarks>
    /// Narrowing the list is not a change of mind about how much of it to show at once, so a filter write
    /// CARRIES the size. It still drops the page, as every filter write does.
    /// </remarks>
    [Fact]
    public void WritingFiltersCarriesTheSizeAndStillDropsThePage()
    {
        var (query, nav) = Writer("/movies?q=old&size=20&page=4");

        query.WriteFilters(FilterState.Default with { Query = "new" }, 20);

        Assert.Equal("movies?q=new&size=20", Relative(nav));
    }

    /// <summary>One navigation for the pair, and the page it lands on is the caller's answer.</summary>
    /// <remarks>
    /// Two writes would put an address on the history stack describing a state the reader never chose --
    /// the new size at the old page -- and the wall would adopt it between the two renders.
    /// </remarks>
    [Fact]
    public void WritingTheViewWritesBothNumbersAtOnceAndKeepsTheFilters()
    {
        var (query, nav) = Writer("/movies?q=lynch&page=3");
        var before = nav.History.Count;

        query.WritePaging(7, 20);
        Assert.Equal("movies?q=lynch&page=7&size=20", Relative(nav));

        // Back to the default: the parameter goes, rather than being written as size=60.
        query.WritePaging(1, Paging.DefaultSize);
        Assert.Equal("movies?q=lynch", Relative(nav));

        Assert.Equal(before, nav.History.Count);   // replaced, never pushed: two of them would be two entries
    }

    // ================================================================ the round trip

    /// <remarks>
    /// THE PROPERTY THE ECHO DETECTION RESTS ON. The page writes a state, the router hands the address back, and
    /// the page tells its own echo from a link the visitor followed by comparing the two canonical strings. If
    /// any state the panel can produce did not survive the trip, the echo would read as a foreign navigation and
    /// overwrite what the visitor had just chosen.
    /// </remarks>
    public static IEnumerable<object[]> States()
    {
        var everything = FilterState.Default with { Query = "100% & more", Band = Confidence.Unmatched, YearUnknown = true, Sort = SortOrder.Year };
        everything = everything.WithGenre(28, true).WithGenre(18, true).WithDecade(1980, true).WithDecade(2000, true);

        return new (FilterState State, int Page)[]
        {
            (FilterState.Default, 1),
            (FilterState.Default with { Query = "lynch" }, 1),
            (FilterState.Default with { Band = Confidence.Uncertain }, 1),
            (FilterState.Default with { Band = Confidence.Unmatched }, 1),
            (FilterState.Default.WithGenre(18, true).WithGenre(35, true), 1),
            (FilterState.Default.WithDecade(1990, true), 1),
            (FilterState.Default with { YearUnknown = true }, 1),
            (FilterState.Default with { Sort = SortOrder.Runtime }, 7),
            (FilterState.Default.WithRating("NC-17", true).WithRating("R", true), 1),
            (FilterState.Default.WithRatingNone(true), 1),
            (FilterState.Default.WithRating("TV-MA", true).WithRatingNone(true), 3),
            (everything, 2),
        }.Select(s => new object[] { s.State, s.Page });
    }

    [Theory]
    [MemberData(nameof(States))]
    public void WhatAStateWritesIsWhatTheAddressReadsBack(FilterState state, int page)
    {
        var written = QueryState.ParametersFor(state, page);

        string[]? Many(string key) => written[key] is Array { Length: > 0 } values
            ? [.. values.Cast<object>().Select(v => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)!)]
            : null;
        string? One(string key) => Many(key)?.Single() ?? (written[key] as string);

        var back = Read(One(QueryState.QueryKey), One(QueryState.ConfidenceKey), Many(QueryState.GenreKey),
                        Many(QueryState.DecadeKey), Many(QueryState.CertKey), One(QueryState.SortKey));
        var backPage = QueryState.ReadPage(written[QueryState.PageKey]?.ToString());

        Assert.Equal(QueryState.Canonical(state, page), QueryState.Canonical(back, backPage));
        Assert.Equal(page, backPage);
    }

    [Fact]
    public void EveryFieldChangesTheCanonicalText()
    {
        var baseline = QueryState.Canonical(FilterState.Default, 1);
        var changes = new[]
        {
            FilterState.Default with { Query = "a" },
            FilterState.Default with { Band = Confidence.Unmatched },
            FilterState.Default with { Band = Confidence.Uncertain },
            FilterState.Default.WithGenre(18, true),
            FilterState.Default.WithDecade(1990, true),
            FilterState.Default with { YearUnknown = true },
            FilterState.Default with { Sort = SortOrder.Year },
            FilterState.Default with { Sort = SortOrder.Runtime },
        };

        Assert.All(changes, c => Assert.NotEqual(baseline, QueryState.Canonical(c, 1)));
        Assert.Equal(changes.Length, changes.Select(c => QueryState.Canonical(c, 1)).Distinct().Count());
        Assert.NotEqual(baseline, QueryState.Canonical(FilterState.Default, 2));
    }

    // ================================================================ the writes

    private (QueryState Query, BunitNavigationManager Nav) Writer(string startAt)
    {
        var nav = Services.GetRequiredService<BunitNavigationManager>();
        nav.NavigateTo(startAt);

        return (new QueryState(nav), nav);
    }

    private static string Relative(NavigationManager nav) => nav.ToBaseRelativePath(nav.Uri);

    [Fact]
    public void EveryWriteReplacesTheHistoryEntryAndNeverAddsOne()
    {
        var (query, nav) = Writer("/movies");
        var before = nav.History.Count;

        query.WriteFilters(FilterState.Default with { Query = "a" });
        query.WritePaging(3, Paging.DefaultSize);

        // A replace takes the place of the entry on top, so the history is exactly as long as it was; a push
        // would have made it two longer. The top entry is the replacing one.
        Assert.Equal(before, nav.History.Count);
        Assert.True(nav.History.First().Options.ReplaceHistoryEntry);
    }

    [Fact]
    public void ClearingEverythingLeavesTheBareAddressAndNeverAnEmptyParameter()
    {
        var (query, nav) = Writer("/movies?q=old&conf=unmatched&genre=1&genre=2&decade=1990&sort=year&page=4");

        query.WriteFilters(FilterState.Default);

        Assert.Equal("movies", Relative(nav));
        Assert.DoesNotContain("q=", nav.Uri);
    }

    [Fact]
    public void WritingFiltersDropsThePageAndWritingAPageKeepsTheFilters()
    {
        var (query, nav) = Writer("/movies?q=old&page=4");

        query.WriteFilters(FilterState.Default with { Query = "new" });
        Assert.Equal("movies?q=new", Relative(nav));

        query.WritePaging(5, Paging.DefaultSize);
        Assert.Equal("movies?q=new&page=5", Relative(nav));

        query.WritePaging(1, Paging.DefaultSize);
        Assert.Equal("movies?q=new", Relative(nav));
    }

    [Fact]
    public void AParameterTheFilterDoesNotOwnIsLeftAlone()
    {
        var (query, nav) = Writer("/movies?utm_source=mail&q=old#results");

        query.WriteFilters(FilterState.Default.WithGenre(18, true));

        Assert.Contains("utm_source=mail", nav.Uri);
        Assert.Contains("genre=18", nav.Uri);
        Assert.EndsWith("#results", nav.Uri);
    }

    [Fact]
    public void RepeatedParametersAreWrittenAsRepeatedKeys()
    {
        var (query, nav) = Writer("/movies");

        query.WriteFilters(FilterState.Default.WithGenre(35, true).WithGenre(18, true).WithDecade(1990, true)
                           with { YearUnknown = true });

        Assert.Equal("movies?genre=18&genre=35&decade=1990&decade=unknown", Relative(nav));
    }

    [Fact]
    public void ASearchWithSpacesAndPunctuationIsEscaped()
    {
        var (query, nav) = Writer("/movies");

        query.WriteFilters(FilterState.Default with { Query = "a b&c=d" });

        Assert.Equal("movies?q=a%20b%26c%3Dd", Relative(nav));
    }
    // ================================================================ the owner's own two parameters

    [Fact]
    public void TheOwnersTwoParametersAreReadIntoTheirFields()
    {
        var state = Read(fav: "only", list: "  L1  ");

        Assert.True(state.FavoritesOnly);
        Assert.Equal("L1", state.ListId);
    }

    /// <remarks>
    /// A WORD and not a 1, so the address says what it filters when he sends it to himself -- and anything
    /// that is not that word is no filter, which is the rule every value in this class follows. Case does
    /// not matter, because an address bar is typed in by hand.
    /// </remarks>
    [Theory]
    [InlineData("only", true)]
    [InlineData("ONLY", true)]
    [InlineData("Only", true)]
    [InlineData("1", false)]
    [InlineData("true", false)]
    [InlineData("yes", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyTheWordOnlyTurnsTheFavoritesFacetOn(string? fav, bool expected) =>
        Assert.Equal(expected, Read(fav: fav).FavoritesOnly);

    /// <remarks>
    /// The id is taken as written, because this class cannot know which lists a browser holds -- that is
    /// <c>FilterState.Within</c>'s job, and <c>CatalogFilterTests</c> pins it. Blank is NOTHING rather than
    /// a list whose name is the empty string: <c>?list=</c> is what a cleared select would leave behind.
    /// </remarks>
    [Theory]
    [InlineData("L1", "L1")]
    [InlineData("  L1 ", "L1")]
    [InlineData("anything at all", "anything at all")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void AListParameterizTrimmedAndBlankIsNoList(string? list, string? expected) =>
        Assert.Equal(expected, Read(list: list).ListId);

    /// <remarks>
    /// <b>The series wall reads these two and NOTHING else.</b> An address that arrives at /tv carrying the
    /// movies wall's parameters -- a link copied across, or a hand-typed guess -- asks for facets that wall
    /// has no control for, and a filter the reader can neither see nor untick must not narrow the list.
    /// </remarks>
    [Fact]
    public void ReadMineTakesTheTwoFacetsAndDropsEveryCatalogOne()
    {
        var state = QueryState.ReadMine("only", "L1", FilterState.Default);

        Assert.True(state.FavoritesOnly);
        Assert.Equal("L1", state.ListId);
        Assert.Equal(string.Empty, state.Query);
        Assert.Null(state.Band);
        Assert.Empty(state.Genres);
        Assert.Empty(state.Decades);
        Assert.False(state.YearUnknown);
        Assert.Equal(SortOrder.Title, state.Sort);
    }

    [Fact]
    public void ReadMineWithNothingInTheAddressIsTheDefaultState() =>
        Assert.Equal(
            QueryState.Canonical(FilterState.Default, 1),
            QueryState.Canonical(QueryState.ReadMine(null, null, FilterState.Default), 1));

    [Theory]
    [InlineData(SortOrder.Franchise)]
    [InlineData(SortOrder.Title)]
    public void ReadMineCarriesTheAskingWallsOwnDefault(SortOrder wall)
    {
        var state = QueryState.ReadMine(null, null, FilterState.Unfiltered(wall, offersFranchiseOrder: false));

        Assert.Equal(wall, state.Sort);
        Assert.Equal(wall, state.DefaultSort);
    }

    [Fact]
    public void TheOwnersFacetsAreWrittenAndTheirDefaultsAreDropped()
    {
        var (query, nav) = Writer("/movies");

        query.WriteFilters(FilterState.Default with { FavoritesOnly = true, ListId = "L1" });
        Assert.Equal("movies?fav=only&list=L1", Relative(nav));

        query.WriteFilters(FilterState.Default);
        Assert.Equal("movies", Relative(nav));
    }

    /// <remarks>
    /// A list id is generated rather than typed, so it has no punctuation today -- and it is escaped
    /// anyway, because the id's shape is one edit away in a file this class cannot see.
    /// </remarks>
    [Fact]
    public void AListIdIsEscapedLikeEveryOtherValue()
    {
        var (query, nav) = Writer("/movies");

        query.WriteFilters(FilterState.Default with { ListId = "a b&c" });

        Assert.Equal("movies?list=a%20b%26c", Relative(nav));
    }

    /// <remarks>
    /// The round trip over the two of them, which is what makes an address the reader can reload onto: the
    /// state the panel produced, written, read back and compared by the canonical text rather than by
    /// field so that a parameter neither direction knows about would still show up.
    /// </remarks>
    [Fact]
    public void WhatTheOwnersFacetsWriteIsWhatTheyRead()
    {
        var asked = FilterState.Default with { FavoritesOnly = true, ListId = "L1", Sort = SortOrder.Rating };

        var read = Read(fav: "only", list: "L1", sort: "rating");

        Assert.Equal(QueryState.Canonical(asked, 1), QueryState.Canonical(read, 1));
    }

    /// <remarks>His own order is a sort like the others, so it is spelled by the enum's own name.</remarks>
    [Fact]
    public void HisOwnOrderIsASortTokenLikeTheOthers()
    {
        Assert.Equal("rating", QueryState.SortToken(SortOrder.Rating));
        Assert.Equal(SortOrder.Rating, QueryState.ReadSort("rating", FilterState.Default));
        Assert.Equal(SortOrder.Rating, QueryState.ReadSort("RATING", FilterState.Default));
        Assert.Equal(SortOrder.Franchise, QueryState.ReadSort("ratings", Films));
    }

    // ================================================================ content ratings

    [Fact]
    public void TheAddressCarriesRatingsAndTheBucketUnderOneKey()
    {
        var state = FilterState.Default with { Ratings = ["PG-13"], RatingNone = true };

        var parameters = QueryState.ParametersFor(state);

        Assert.Equal(["PG-13", "none"], (string[])parameters[QueryState.CertKey]!);

        var read = Read(cert: ["PG-13", "none"]);

        Assert.Equal(["PG-13"], read.Ratings);
        Assert.True(read.RatingNone);
    }

    [Fact]
    public void SeveralRatingsAreAllReadDistinctInScaleOrderAndTheBucketWordIsCaseInsensitive()
    {
        var read = Read(cert: ["R", "PG-13", "R", " ", "NONE"]);

        Assert.Equal(["PG-13", "R"], read.Ratings);
        Assert.True(read.RatingNone);
    }

    [Fact]
    public void AStateWithRatingsRoundTripsThroughItsOwnAddress()
    {
        var state = FilterState.Default with { Ratings = ["G", "NC-17"], RatingNone = true };

        var again = Read(cert: (string[])QueryState.ParametersFor(state)[QueryState.CertKey]!);

        Assert.Equal(QueryState.Canonical(state, 1), QueryState.Canonical(again, 1));
        Assert.Contains("cert=G,NC-17,none", QueryState.Canonical(state, 1));
    }

    [Fact]
    public void NoRatingsWritesNothingToTheAddress() =>
        Assert.DoesNotContain("cert", QueryState.Canonical(FilterState.Default, 1));

    // ---- one selection, one address

    /// <remarks>NC-17 is in the set: G, PG-13 and R are alphabetical AND scale order, which proves nothing.</remarks>
    [Fact]
    public void TheSameRatingsInAnyOrderAreOneAddress()
    {
        var one = Read(cert: ["R", "NC-17", "G"]);
        var other = Read(cert: ["G", "NC-17", "R"]);

        Assert.Equal(["G", "R", "NC-17"], one.Ratings);
        Assert.Equal(QueryState.Canonical(one, 1), QueryState.Canonical(other, 1));
    }

    [Fact]
    public void UnknownRatingsComeLastAndTwoOrdersOfThemAreOneAddress()
    {
        var one = Read(cert: ["Z/Odd", "R", "M/PG"]);
        var other = Read(cert: ["M/PG", "Z/Odd", "R"]);

        Assert.Equal(["R", "M/PG", "Z/Odd"], one.Ratings);
        Assert.Equal(QueryState.Canonical(one, 1), QueryState.Canonical(other, 1));
    }

    /// <remarks>
    /// THE ECHO. The page records Canonical(state) when it writes the address and compares it with
    /// Canonical(Read(address)) when the router hands it back; a difference reads as a followed link and
    /// replaces the visitor's working copy mid-interaction. A selection ticked out of scale order must
    /// therefore already be canonical in the state, not only after a read.
    /// </remarks>
    [Fact]
    public void ARatingTickedOutOfScaleOrderIsItsOwnEchoOnTheWayBack()
    {
        var held = FilterState.Default.WithRating("NC-17", true).WithRating("G", true).WithRating("R", true);

        var echoed = Read(cert: (string[])QueryState.ParametersFor(held)[QueryState.CertKey]!);

        Assert.Equal(["G", "R", "NC-17"], held.Ratings);
        Assert.Equal(QueryState.Canonical(held, 1), QueryState.Canonical(echoed, 1));
        Assert.Equal(held.Ratings, echoed.Ratings);
    }

    /// <remarks>A state built directly, not through the togglers, is still written in scale order.</remarks>
    [Fact]
    public void AStateBuiltOutOfOrderIsWrittenInScaleOrder() =>
        Assert.Equal(
            ["G", "R", "NC-17"],
            (string[])QueryState.ParametersFor(FilterState.Default with { Ratings = ["NC-17", "G", "R"] })[QueryState.CertKey]!);

    /// <summary>
    /// Where the size comes from when the address, the stored preference, or both have something to say.
    /// </summary>
    /// <remarks>
    /// <b>The row that matters is "page present, size absent".</b> ParametersFor drops a default rather
    /// than writing it, so a reader on 60 shares a link with no size token at all -- which makes an
    /// explicit 60 and an unspecified size the same five characters. If storage won whenever the token
    /// was missing, a recipient holding 100 would open a shared ?page=3 on a different hundred records
    /// than the sender was looking at, and nothing on either screen would say so.
    /// <para>
    /// An EMPTY token counts as the address having spoken, not as absence: "?size=" is a truncated
    /// address rather than a silent one, and a reader who has mangled a link is better served by the
    /// default than by a size they set on another visit.
    /// </para>
    /// </remarks>
    [Theory]
    // token, page, stored, expected
    [InlineData("100", null, null, 100)]   // the address says so
    [InlineData("100", "3", 24, 100)]      // the address wins over everything
    [InlineData("20", null, 100, 20)]      // the address wins over a stored size the wall does offer
    [InlineData(null, null, 100, 100)]     // nothing in the address: storage supplies it
    [InlineData(null, "3", 100, 60)]       // a page without a size means the DEFAULT size
    [InlineData("", null, 100, 60)]        // an empty token is the address speaking
    [InlineData("7", null, 100, 60)]       // a size the wall does not offer is the address speaking
    [InlineData(null, null, 7, 60)]        // a stored size the wall no longer offers
    [InlineData(null, null, null, 60)]     // nothing anywhere
    public void TheStoredSizeAppliesOnlyWhenTheAddressNamesNeitherSizeNorPage(
        string? size, string? page, int? stored, int expected)
    {
        Assert.Equal(expected, QueryState.ReadSize(size, page, stored));
    }
}
