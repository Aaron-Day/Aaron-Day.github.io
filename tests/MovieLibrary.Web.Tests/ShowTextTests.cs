using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// What a series' numbers turn into on screen, under the cultures this site actually renders in.
/// </summary>
/// <remarks>
/// <b>THE SEPARATOR IS THE SUBJECT.</b> A WebAssembly app formats on the visitor's own machine, so every
/// count here is rendered under whatever culture the browser reports -- and the published site's own gate
/// runs under the INVARIANT culture while this box is en-US, which is how a stray space before a percent
/// sign once failed a deploy that passed locally. The counts are quantities and follow the culture; a season
/// NUMBER is an identifier and must not, because "Season 1.001" is nonsense in any language.
/// <para>
/// The numbers are the library's real extremes, measured on 2026-11-24 rather than invented: 122 series,
/// 18,208 episodes between them, and 24 seasons on the longest-running one. The grouped cases are the ones
/// that exist to fail -- below a thousand, every culture agrees and the test would prove nothing.
/// </para>
/// </remarks>
public class ShowTextTests
{
    /// <remarks>
    /// Three cultures, in the three shapes that matter: a comma group, a full-stop group, and the invariant
    /// culture the gate and the build summary run under.
    /// </remarks>
    [Theory]
    [InlineData("en-US", "18,208 episodes", "17,901 of 18,208 episodes")]
    [InlineData("de-DE", "18.208 episodes", "17.901 of 18.208 episodes")]
    [InlineData("", "18,208 episodes", "17,901 of 18,208 episodes")]
    public void AnEpisodeCountIsGroupedTheWayTheVisitorsOwnCultureGroupsIt(
        string culture, string owned, string withTotal)
    {
        using var scope = new CultureScope(culture);

        Assert.Equal(owned, ShowText.Owned(18_208));
        Assert.Equal(withTotal, ShowText.Episodes(17_901, 18_208));
    }

    /// <remarks>
    /// A season COUNT is a quantity like any other, and no published series comes near a separator -- 24 is
    /// the longest run in the library. The grouped case is here so the rule is visible rather than
    /// accidental: if a future library ever did hold a thousand seasons, the count would group and the
    /// season NUMBER below still would not.
    /// </remarks>
    [Theory]
    [InlineData("en-US", "24 seasons", "1,024 seasons")]
    [InlineData("de-DE", "24 seasons", "1.024 seasons")]
    [InlineData("", "24 seasons", "1,024 seasons")]
    public void ASeasonCountIsGroupedAndASingleSeasonIsSingular(string culture, string real, string grouped)
    {
        using var scope = new CultureScope(culture);

        Assert.Equal(real, ShowText.Seasons(24));
        Assert.Equal(grouped, ShowText.Seasons(1_024));
        Assert.Equal("1 season", ShowText.Seasons(1));
    }

    /// <remarks>
    /// <b>The one that would be nonsense.</b> A season number is an identifier: "Season 1.024" names no
    /// season in any culture, and the same mistake is "Season 1,024" in en-US. No library will hold a
    /// four-figure season, which is exactly why a test is the only thing standing between this format and a
    /// well-meant change to N0 for consistency with the counts beside it.
    /// </remarks>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("")]
    public void ASeasonNumberIsAnIdentifierAndIsNeverGrouped(string culture)
    {
        using var scope = new CultureScope(culture);

        Assert.StartsWith("Season 1024,", ShowText.Season(1_024, 1, 1, withTotal: true), StringComparison.Ordinal);
        Assert.StartsWith("Season 7,", ShowText.Season(7, 1, 1, withTotal: true), StringComparison.Ordinal);
    }

    /// <remarks>
    /// The whole name a reader meets on a collapsed disclosure, in both halves of the trust condition: the
    /// totals where the match is trusted and the owner's own count where it is not.
    /// </remarks>
    [Theory]
    [InlineData(true, "Season 3, 9 of 12 episodes")]
    [InlineData(false, "Season 3, 9 episodes")]
    public void ASeasonsNameCarriesItsCountsAndDropsTheTotalWhereTheMatchIsNotTrusted(
        bool trusted, string expected)
    {
        Assert.Equal(expected, ShowText.Season(3, 9, 12, trusted));
    }

    /// <remarks>
    /// <b>Season 0 is not a season and not the specials.</b> It is TvPipeline's bucket for episodes it could
    /// not place, so it is named rather than numbered -- and the name is the one place a reader learns that
    /// those episodes are in the library but nowhere in particular.
    /// </remarks>
    [Theory]
    [InlineData(true, "Season unknown, 5 of 5 episodes")]
    [InlineData(false, "Season unknown, 5 episodes")]
    public void TheUnplacedBucketIsNamedAndNotNumbered(bool trusted, string expected)
    {
        Assert.Equal(expected, ShowText.Season(0, 5, 5, trusted));
        Assert.Equal("Season unknown", ShowText.Unplaced);
    }

    /// <remarks>
    /// The singulars, which a count of one reaches in three different helpers. "1 of 1 episode" and not
    /// "1 of 1 episodes": the noun agrees with the TOTAL, because that is the quantity it names.
    /// </remarks>
    [Fact]
    public void OneEpisodeIsSingularWhereverItIsCounted()
    {
        Assert.Equal("1 episode", ShowText.Owned(1));
        Assert.Equal("1 of 1 episode", ShowText.Episodes(1, 1));
        Assert.Equal("0 of 1 episode", ShowText.Episodes(0, 1));
        Assert.Equal("1 of 2 episodes", ShowText.Episodes(1, 2));
    }

    /// <remarks>
    /// <b>An episode with a title keeps it, and the helper must not touch it.</b> Every episode in the live
    /// catalogue is in this case, so this is the half that would break something.
    /// </remarks>
    [Theory]
    [InlineData(3, 7, "The Bureau")]
    [InlineData(0, 2, "A Stray Row")]
    public void AnEpisodeWithATitleIsCalledByIt(int season, int episode, string title)
    {
        Assert.Equal(title, ShowText.EpisodeName(season, episode, title));
    }

    /// <remarks>
    /// <b>The owner's fallback of 2026-12-22, and the two halves differ on purpose.</b> This string becomes
    /// the series page's link name, the episode page's h1, its browser-tab title and its arrival
    /// announcement, so a blank title emptied all four. A NUMBERED episode's number identifies it for good
    /// and goes in; a BUCKET row's number is assigned in name order among the strays and renumbers whenever
    /// any of them is placed, so a number there would be a different episode's name at the next build.
    /// Reachable today: TMDB returns an empty name for an episode that has not aired.
    /// </remarks>
    [Theory]
    [InlineData(3, 7, "", "Episode 7")]
    [InlineData(1, 1, "   ", "Episode 1")]
    [InlineData(0, 2, "", "Unplaced episode")]
    [InlineData(0, 2, " ", "Unplaced episode")]
    public void AnEpisodeWithNoTitleIsNamedByItsSlotAndABucketRowByItsState(
        int season, int episode, string title, string expected)
    {
        Assert.Equal(expected, ShowText.EpisodeName(season, episode, title));
    }

    /// <remarks>
    /// <b>No number in the bucket's fallback, in any culture, and nothing of the series in either.</b> The
    /// first is the renumbering trap; the second is the one wrong answer a reader would believe, because the
    /// series name on an episode's heading reads as a fact rather than as a gap.
    /// </remarks>
    [Fact]
    public void TheBucketsFallbackCarriesNoNumberAndNeitherFallbackNamesTheSeries()
    {
        var bucket = ShowText.EpisodeName(0, 2, "");

        Assert.DoesNotContain("2", bucket, StringComparison.Ordinal);
        Assert.DoesNotContain("0", bucket, StringComparison.Ordinal);
        Assert.Equal(ShowText.UnplacedEpisode, bucket);

        // And it is not the bucket's own name either: "Season unknown" names the DISCLOSURE, and an episode
        // called that would read as a season.
        Assert.NotEqual(ShowText.Unplaced, bucket);
    }

    /// <remarks>
    /// <b>The number in a numbered fallback is an IDENTIFIER and is never grouped</b>, which is this file's
    /// subject. 1,001 episodes in one season is not reachable on the owner's catalogue -- the longest season
    /// is far short of it -- but the format string is the thing being pinned, and under de-DE a grouped
    /// number would read "Episode 1.001" for episode 1001.
    /// </remarks>
    [Theory]
    [InlineData("de-DE")]
    [InlineData("en-US")]
    [InlineData("")]
    public void ANumberedFallbackIsNeverGrouped(string culture)
    {
        using var _ = new CultureScope(culture);

        Assert.Equal("Episode 1001", ShowText.EpisodeName(1, 1001, ""));
    }

    /// <remarks>
    /// <b>THE STORED CHARACTERS COME BACK, WHICH IS THE OWNER'S 2026-12-22 FORMAT DECISION IN ONE LINE.</b>
    /// This rendered "27 April 2015" until then. The last two rows are the ones that would otherwise have
    /// been dropped: <c>RecordStoreReader</c> validates no date format anywhere and an episode correction
    /// OVERWRITES <c>air</c> itself, so a hand-typed value is reachable and is the one most certain to be
    /// the owner's -- which is why a value this cannot parse is printed rather than withheld, and why there
    /// is no parse left to fail.
    /// <para>
    /// WHITESPACE IS BLANK AND THE VALUE IS TRIMMED, which this file's blank-title rule settles in the same
    /// words: a date of one space passes a length test and renders an empty span, and in a series row an
    /// empty grid cell with a gap beside it.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData("2015-04-27", "2015-04-27")]
    [InlineData(" 2015-04-27 ", "2015-04-27")]
    [InlineData("1999", "1999")]
    [InlineData("circa 1988", "circa 1988")]
    public void AnAirDateIsPrintedAsTheRecordStoresIt(string air, string expected)
    {
        Assert.Equal(expected, ShowText.AirDate(air));
    }

    /// <remarks>
    /// The absent case, which is about 3,000 of the catalogue's 18,213 episodes: the row and the byline both
    /// render nothing rather than a placeholder, and null is how this says so.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("	")]
    public void AnEpisodeWithNoAirDateGetsNullAndNotAnEmptyString(string? air)
    {
        Assert.Null(ShowText.AirDate(air));
    }

    /// <remarks>
    /// <b>th-TH is the case that can actually fail</b>, and it is here for the reason
    /// <c>EpisodeDetailTests.TheAirDateReadsTheSameWhateverCultureTheBrowserIsIn</c> spells out: "yyyy-MM-dd"
    /// has LITERAL dashes rather than the culture's date separator, so a reintroduced parse-and-format reads
    /// identically under French and German and differs only where the CALENDAR does. Thai's default calendar
    /// is the Buddhist one, which renders 2015 as 2558.
    /// </remarks>
    [Theory]
    [InlineData("th-TH")]
    [InlineData("fr-FR")]
    [InlineData("")]
    public void AnAirDateIsTheSameStringInEveryCulture(string culture)
    {
        using var _ = new CultureScope(culture);

        Assert.Equal("2015-04-27", ShowText.AirDate("2015-04-27"));
    }
}
