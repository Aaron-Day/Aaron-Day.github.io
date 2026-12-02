using MovieLibrary.Core.Models;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The order episodes are read in, asserted where every key of it is reachable.
/// </summary>
/// <remarks>
/// <b>Why this class exists at all, when <c>ShowDetailTests</c> renders the list.</b> That suite's fixtures
/// are out of order on purpose and its row assertions fail if the page stops sorting, so the FIRST key --
/// the episode number -- is pinned through the page. The other two are not reachable from there: a season
/// whose rows tie on their number cannot render, because <c>ShowDetail.razor</c> keys each row on
/// <c>episode.E</c> and Blazor throws on duplicate sibling keys, and a second suite asserts that no two
/// rows in one season share a number. So the date and the title are asserted by calling the method, which
/// is the only place a tie exists -- and without these, both <c>ThenBy</c> clauses could be deleted and
/// nothing in the project would fail.
/// </remarks>
public class EpisodeOrderTests
{
    private static EpisodeRecord Ep(int number, string title, string? air = null) =>
        new(number, title, true, air, null, null, null);

    private static string[] Titles(params EpisodeRecord[] episodes) =>
        [.. EpisodeOrder.Sorted(episodes).Select(e => e.T)];

    /// <remarks>
    /// The owner's own words for this order on 2026-12-01 were "series name, season number, episode number,
    /// date". The first two are the wall's sort and the page's season order; this method is the last two,
    /// and the number outranks the date -- a series whose broadcast order differs from its numbering is
    /// listed in numbering order, which is the order its own episodes announce themselves in.
    /// </remarks>
    [Fact]
    public void TheEpisodeNumberDecidesTheOrderBeforeAnythingElseDoes()
    {
        Assert.Equal(
            ["First", "Second", "Third"],
            Titles(Ep(3, "Third", "2001-01-01"), Ep(1, "First", "2009-09-09"), Ep(2, "Second")));
    }

    /// <remarks>
    /// <c>air</c> is TMDB's <c>yyyy-MM-dd</c> and is compared as a string, so this is also the assertion
    /// that an ordinal comparison of that format IS a chronological one: 2015-02-01 before 2015-10-01
    /// orders right, where any month-first or day-first reading of the same strings would not.
    /// </remarks>
    [Fact]
    public void TwoEpisodesWithOneNumberAreOrderedByTheirAirDate()
    {
        Assert.Equal(
            ["Earliest", "Middle", "Latest"],
            Titles(Ep(1, "Latest", "2015-10-01"), Ep(1, "Earliest", "2015-02-01"), Ep(1, "Middle", "2015-09-30")));
    }

    /// <remarks>
    /// A null <c>Air</c> is a row the build synthesised -- an owned sheet row that claimed no listed episode
    /// -- and the listed episode is the one a reader is looking for, so it comes first. This is the clause
    /// <c>OrderBy</c>'s own treatment of null gets backwards: null sorts BEFORE any string by default.
    /// </remarks>
    [Fact]
    public void AnEpisodeWithNoAirDateSortsAfterOneThatHasADate()
    {
        Assert.Equal(["Dated", "Undated"], Titles(Ep(5, "Undated"), Ep(5, "Dated", "1999-01-01")));
    }

    /// <remarks>
    /// The last key, so the method is a TOTAL order: two rows alike in every key it reads would otherwise
    /// come out in input order, which for a page fed by a fetched file means in file order.
    /// </remarks>
    [Fact]
    public void TwoEpisodesAlikeInNumberAndDateAreOrderedByTitle()
    {
        Assert.Equal(
            ["Alpha", "Beta"],
            Titles(Ep(2, "Beta", "2020-05-05"), Ep(2, "Alpha", "2020-05-05")));
    }

    /// <remarks>
    /// A malformed date must not throw and must not stop the list rendering: the file is fetched over the
    /// network from a static host and this app cannot assume anything about what is in it. An ordinal
    /// comparison has no parse to fail, so a short string orders next to the dates it looks like.
    /// </remarks>
    [Fact]
    public void AMalformedAirDateIsOrderedRatherThanRejected()
    {
        Assert.Equal(
            ["2015", "2015-06-01", "not a date"],
            Titles(Ep(1, "not a date", "rubbish"), Ep(1, "2015-06-01", "2015-06-01"), Ep(1, "2015", "2015")));
    }

    /// <remarks>
    /// The page calls this on <c>season.Eps</c>, which is the record's own array: a method that sorted in
    /// place would reorder the cached catalog as a side effect of rendering a page.
    /// </remarks>
    [Fact]
    public void TheInputArrayIsLeftAsItWas()
    {
        var episodes = new[] { Ep(2, "Second"), Ep(1, "First") };

        Assert.Equal(["First", "Second"], EpisodeOrder.Sorted(episodes).Select(e => e.T));
        Assert.Equal(["Second", "First"], episodes.Select(e => e.T));
    }
}
