using MovieLibrary.Core.Parsing;

namespace MovieLibrary.Core.Tests;

public class RuntimeParserTests
{
    [Theory]
    [InlineData("1:59:16", 119)]   // The A-Team
    [InlineData("2:51:03", 171)]   // The Abyss
    [InlineData("1:25:44", 85)]    // Ace Ventura
    public void FilmRuntimesAreStraightHoursMinutesSeconds(string raw, int minutes)
        => Assert.Equal(minutes, RuntimeParser.FilmMinutes(raw));

    [Theory]
    [InlineData("45:37:00", 45)]   // really 45m37s, coerced to 45 hours by Sheets
    [InlineData("42:09:00", 42)]
    [InlineData("44:50:59", 44)]   // Alias S1E17 — seconds is 59, NOT 0
    [InlineData("41:22:00", 41)]
    [InlineData("23:04:00", 23)]   // pins the lower edge: most real episodes live here
    [InlineData("10:00:00", 10)]   // exactly on the >= 10 boundary
    public void CoercedEpisodeRuntimesAreMinutesAndSeconds(string raw, int minutes)
        => Assert.Equal(minutes, RuntimeParser.EpisodeMinutes(raw));

    [Fact]
    public void GenuineLongEpisodeIsNotMisread()
        => Assert.Equal(66, RuntimeParser.EpisodeMinutes("1:06:19")); // Alias pilot, a real 66 minutes

    [Theory]
    [InlineData("")]
    [InlineData("n/a")]
    [InlineData("12")]
    public void RejectsUnparseableInput(string raw)
        => Assert.Throws<FormatException>(() => RuntimeParser.FilmMinutes(raw));

    [Theory]
    [InlineData("23:04", 23)]   // All Hail King Julien - never coerced, plain mm:ss
    [InlineData("21:09", 21)]
    [InlineData("0:44", 0)]     // under a minute
    public void AcceptsTwoPartMinutesSeconds(string raw, int minutes)
        => Assert.Equal(minutes, RuntimeParser.EpisodeMinutes(raw));

    [Fact]
    public void FilmRuntimesStillRequireThreeParts()
        => Assert.Throws<FormatException>(() => RuntimeParser.FilmMinutes("23:04"));

    /// <remarks>
    /// Characterization, not an endorsement. "6:10:00" is really 6m10s ("Inside Breaking
    /// Bad"), but the 1-9 hour band is ambiguous and no heuristic is applied, so it reads
    /// as 370 minutes. If someone adds a seconds-based rule this test fails, which is the
    /// point: it forces the re-audit the EpisodeMinutes remarks ask for.
    /// </remarks>
    [Fact]
    public void AmbiguousLowHourBandIsLeftUnresolvedDeliberately()
        => Assert.Equal(370, RuntimeParser.EpisodeMinutes("6:10:00"));

    [Theory]
    [InlineData("")]
    [InlineData("n/a")]
    [InlineData("12")]
    [InlineData("a:b")]
    [InlineData("1:2:3:4")]
    public void EpisodeMinutesRejectsUnparseableInput(string raw)
        => Assert.Throws<FormatException>(() => RuntimeParser.EpisodeMinutes(raw));

    [Fact]
    public void AFilmRuntimeWrittenAsMinutesAndSecondsSaysWhatAFilmNeeds()
    {
        var ex = Assert.Throws<FormatException>(() => RuntimeParser.FilmMinutes("23:04"));

        // "Unparseable" was wrong about a value that parses perfectly well. The complaint is that a
        // FILM is not mm:ss, which points at the row rather than at this parser.
        Assert.Contains("h:mm:ss", ex.Message, StringComparison.Ordinal);
        Assert.Contains("23:04", ex.Message, StringComparison.Ordinal);
        Assert.StartsWith("Movie runtimes must be h:mm:ss", ex.Message, StringComparison.Ordinal);
        Assert.Contains("A movie row carrying", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A MINUTES OR SECONDS FIELD OF 60 OR MORE IS CORRUPT, not arithmetic. "1:99:00" used to parse as 159
    /// minutes: the sum is in seconds and 99 minutes of them adds up perfectly well, over a value that is
    /// not a time. For a film that number goes into the identity key as well as the catalog, so it decides
    /// which TMDB record the row matches.
    /// </summary>
    [Theory]
    [InlineData("1:99:00")]
    [InlineData("1:60:00")]
    [InlineData("1:30:60")]
    [InlineData("0:00:99")]
    public void AMinutesOrSecondsFieldOfSixtyOrMoreIsRejected(string raw)
    {
        var thrown = Assert.Throws<FormatException>(() => RuntimeParser.FilmMinutes(raw));
        Assert.Contains("cannot be 60 or more", thrown.Message, StringComparison.Ordinal);

        // And the quiet path says no as well, rather than answering with the plausible number.
        Assert.False(RuntimeParser.TryFilmMinutes(raw, out var minutes));
        Assert.Equal(0, minutes);
    }

    /// <summary>
    /// The HOURS field is not bounded the same way, and must not be: EpisodeMinutes reads a three-part
    /// value whose hours are really minutes, because Sheets coerced "45:37" into "45:37:00".
    /// </summary>
    [Theory]
    [InlineData("45:37:00", 45)]
    [InlineData("44:50:59", 44)]
    public void AnHoursFieldOfFortyFiveIsOrdinaryForAnEpisode(string raw, int expected)
        => Assert.Equal(expected, RuntimeParser.EpisodeMinutes(raw));

    /// <summary>
    /// A value too large to be a number of minutes is rejected rather than wrapped. The arithmetic is done
    /// in long and the cast to int was unchecked, so a ten-digit hours field came back as a plausible
    /// minute count with nothing to show for it.
    /// </summary>
    [Theory]
    [InlineData("9999999999:00:00")]           // parses, multiplies, and used to wrap on the cast
    [InlineData("99999999999999999:00:00")]    // parses as a long; the product would leave long
    [InlineData("999999999999999999999:00:00")] // too big for a long at all
    public void AnHoursFieldTooLargeToBeMinutesIsRejected(string raw)
    {
        Assert.Throws<FormatException>(() => RuntimeParser.FilmMinutes(raw));
        Assert.False(RuntimeParser.TryFilmMinutes(raw, out _));
    }

    /// <summary>The library's own longest title still parses: a parser does not decide how long a film is.</summary>
    [Fact]
    public void TheLongestRuntimeInTheLibraryIsStillARuntime()
        => Assert.Equal(1353, RuntimeParser.FilmMinutes("22:33:00"));
}
