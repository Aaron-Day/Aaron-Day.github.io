using MovieLibrary.Core.Text;

namespace MovieLibrary.Core.Tests;

public class TitleNormalizerTests
{
    [Theory]
    [InlineData("The A-Team", "the a team")]
    [InlineData("Airplane!", "airplane")]
    [InlineData("Angels & Demons", "angels and demons")]
    [InlineData("Façade", "facade")]
    [InlineData("American Pie 2 (Unrated)", "american pie 2")]
    [InlineData("The Abyss (Special Edition)", "the abyss")]
    [InlineData("American Psycho (Uncut Version)", "american psycho")]
    [InlineData("Anchorman 2: The Legend Continues (Unrated)", "anchorman 2 the legend continues")]
    [InlineData("Foo (Extended-Cut)", "foo")]     // hyphen-joined: pins Fold() inside IsEdition
    [InlineData("Foo (Unrated, Uncut)", "foo")]   // comma-joined
    [InlineData("I Am Legend (Alternate Ending)", "i am legend")]
    [InlineData("Clerks (Uncensored)", "clerks")]
    public void StripsEditionsAndFoldsPunctuation(string raw, string expected)
        => Assert.Equal(expected, TitleNormalizer.Normalize(raw).Value);

    /// <remarks>
    /// Apple writes an edition after a colon as readily as in brackets, and the query and the identity key
    /// carried the whole of it: "Scary Movie 5: Unrated Version" was searched for verbatim, found nothing, and
    /// was cached as a film TMDB does not have. All five of these are the owner's own rows.
    /// </remarks>
    [Theory]
    [InlineData("Scary Movie 5: Unrated Version", "scary movie 5")]
    [InlineData("Donnie Darko: Anniversary Special Edition", "donnie darko")]
    [InlineData("The Exorcist: Extended Director's Cut", "the exorcist")]
    [InlineData("How the Grinch Stole Christmas: The Ultimate Edition", "how the grinch stole christmas")]
    [InlineData("National Lampoon's Van Wilder: The Unrated Version", "national lampoon s van wilder")]
    public void StripsAnEditionWrittenAfterAColon(string raw, string expected)
        => Assert.Equal(expected, TitleNormalizer.Normalize(raw).Value);

    /// <remarks>
    /// The suffix peel is the loose one - a parenthetical is already marked off by its brackets, a subtitle is
    /// not - so it needs EVERY word to be an edition word or filler. One ordinary word keeps the subtitle.
    /// Blade Runner is the case that matters: "The Final Cut" reads like an edition and is how TMDB titles the
    /// film, so stripping it would lose the match it looks like it would win.
    /// </remarks>
    [Theory]
    [InlineData("Star Wars: A New Hope", "star wars a new hope")]
    [InlineData("Captain America: The First Avenger", "captain america the first avenger")]
    [InlineData("Blade Runner: The Final Cut", "blade runner the final cut")]
    [InlineData("Dracula II: Ascension", "dracula ii ascension")]
    [InlineData("Halo 4: Forward Unto Dawn", "halo 4 forward unto dawn")]
    public void KeepsASubtitleThatIsNotAnEditionPhrase(string raw, string expected)
        => Assert.Equal(expected, TitleNormalizer.Normalize(raw).Value);

    /// <remarks>
    /// Apple's export brackets a re-release year with square brackets and the edition with round ones, in that
    /// order. Reading only the round pair left "friday the 13th uncut version 1980" as the search query and as
    /// the identity key, so the film could not be found and the miss was cached.
    /// </remarks>
    [Theory]
    [InlineData("Friday the 13th (Uncut Version) [1980]", "friday the 13th", 1980)]
    [InlineData("Dawn of the Dead (Unrated) [2004]", "dawn of the dead", 2004)]
    [InlineData("Total Recall (Director's Cut) [2012]", "total recall", 2012)]
    [InlineData("Foo [2016]", "foo", 2016)]
    [InlineData("Foo [Unrated]", "foo", null)]
    public void PeelsSquareBracketsAsWellAsRoundOnes(string raw, string value, int? year)
    {
        var r = TitleNormalizer.Normalize(raw);
        Assert.Equal(value, r.Value);
        Assert.Equal(year, r.YearHint);
    }

    [Fact]
    public void KeepsASquareBracketThatIsNeitherYearNorEdition()
        => Assert.Equal("foo sequel", TitleNormalizer.Normalize("Foo [Sequel]").Value);

    [Fact]
    public void CleanedDropsTheEditionSuffixSoTheSearchQueryDoesToo()
    {
        var r = TitleNormalizer.Normalize("Scary Movie 5: Unrated Version");
        Assert.Equal("Scary Movie 5", r.Cleaned);
    }

    [Fact]
    public void NamePartsKeepTheOrderTheNameWasWrittenIn()
    {
        Assert.Equal(["juan", "antonio", "bayona"], TitleNormalizer.NameParts("Juan Antonio Bayona"));
        Assert.Equal(["j", "a", "bayona"], TitleNormalizer.NameParts("J. A. Bayona"));
    }

    [Theory]
    [InlineData("The Accountant (2016)", "the accountant", 2016)]
    [InlineData("Anastasia (1997)", "anastasia", 1997)]
    [InlineData("Apollo 11 (2019)", "apollo 11", 2019)]
    public void ExtractsYearHint(string raw, string value, int year)
    {
        var r = TitleNormalizer.Normalize(raw);
        Assert.Equal(value, r.Value);
        Assert.Equal(year, r.YearHint);
    }

    [Fact]
    public void NoYearHintWhenAbsent()
        => Assert.Null(TitleNormalizer.Normalize("Alien").YearHint);

    [Fact]
    public void DirectorsAreOrderIndependentAndCommaTolerant()
    {
        // Real row: "Kevin Allen & Allen, Kevin" is one person written twice.
        Assert.Equal("allen kevin", TitleNormalizer.NormalizeDirectors("Kevin Allen & Allen, Kevin"));
        Assert.Equal(
            TitleNormalizer.NormalizeDirectors("Joel Coen & Ethan Coen"),
            TitleNormalizer.NormalizeDirectors("Ethan Coen & Joel Coen"));
    }

    [Fact]
    public void NameTokensSupportSubsetMatching()
    {
        var bag = TitleNormalizer.NameTokens("David Zucker, Jerry Zucker & Jim Abrahams");
        Assert.True(TitleNormalizer.NameTokens("Jim Abrahams").IsSubsetOf(bag));
        Assert.False(TitleNormalizer.NameTokens("Ridley Scott").IsSubsetOf(bag));
    }

    [Theory]
    [InlineData("Foo (2016) (Unrated)", "foo", 2016)]   // peel loop runs more than once
    [InlineData("Foo (Unrated) (2016)", "foo", 2016)]   // either order
    public void PeelsMultipleTrailingParentheticals(string raw, string value, int year)
    {
        var r = TitleNormalizer.Normalize(raw);
        Assert.Equal(value, r.Value);
        Assert.Equal(year, r.YearHint);
    }

    [Fact]
    public void KeepsAParentheticalThatIsNeitherYearNorEdition()
    {
        var r = TitleNormalizer.Normalize("Pi (Sequel)");
        Assert.Equal("pi sequel", r.Value);
        Assert.Equal("Pi (Sequel)", r.Cleaned);
        Assert.Null(r.YearHint);
    }

    [Fact]
    public void CleanedKeepsPunctuationAndCaseForSearching()
    {
        var r = TitleNormalizer.Normalize("Ocean's Eleven (Unrated)");
        Assert.Equal("Ocean's Eleven", r.Cleaned);
        Assert.Equal("ocean s eleven", r.Value);
    }

    [Theory]
    [InlineData("Foo (1869)", "foo 1869", null)]   // below the 1870 bound: not a year
    [InlineData("Foo (1870)", "foo", 1870)]        // on the bound: is a year
    [InlineData("Foo (2200)", "foo", 2200)]        // upper bound: is a year
    [InlineData("Foo (2201)", "foo 2201", null)]   // above it: not a year
    [InlineData("Foo (02016)", "foo 02016", null)] // 5 chars: pins the Length == 4 guard
    public void YearBoundsArePinned(string raw, string value, int? year)
    {
        var r = TitleNormalizer.Normalize(raw);
        Assert.Equal(value, r.Value);
        Assert.Equal(year, r.YearHint);
    }

    [Theory]
    [InlineData("Foo (Shortcut)", "foo shortcut")]   // "cut" is a substring, not a word
    [InlineData("Foo (Calcutta)", "foo calcutta")]   // likewise
    [InlineData("Foo (Subversion)", "foo subversion")] // "version" is a substring, not a word
    public void DoesNotStripParentheticalsThatMerelyContainAnEditionWord(string raw, string expected)
        => Assert.Equal(expected, TitleNormalizer.Normalize(raw).Value);

    /// <summary>
    /// THE BARE-YEAR RULE, pinned by the titles that turn on it. A year is a year only inside a bracket; a
    /// bare one is part of the title. Stripping bare years publishes "1917" permanently unmatched -- its
    /// whole value is the year -- and re-searches the others truncated, two of which land on a different
    /// film. TitleNormalizer's own remarks carry the full argument and the decision.
    /// </summary>
    [Theory]
    [InlineData("1917", "1917")]
    [InlineData("Blade Runner 2049", "blade runner 2049")]
    [InlineData("Wonder Woman 1984", "wonder woman 1984")]
    [InlineData("Wes Craven Presents: Dracula 2000", "wes craven presents dracula 2000")]
    [InlineData("Teenage Mutant Ninja Turtles 1987", "teenage mutant ninja turtles 1987")]
    public void ABareTrailingYearIsPartOfTheTitle(string raw, string expected)
    {
        var normalized = TitleNormalizer.Normalize(raw);

        Assert.Equal(expected, normalized.Value);
        Assert.Null(normalized.YearHint);          // not a hint either: it was never read as a year
    }

    /// <summary>The same year INSIDE a bracket is still read, which is what makes the rule a rule.</summary>
    [Theory]
    [InlineData("Teenage Mutant Ninja Turtles (1987)", "teenage mutant ninja turtles", 1987)]
    [InlineData("Friday the 13th [1980]", "friday the 13th", 1980)]
    public void ABracketedYearIsStillAYear(string raw, string value, int year)
    {
        var normalized = TitleNormalizer.Normalize(raw);

        Assert.Equal(value, normalized.Value);
        Assert.Equal(year, normalized.YearHint);
    }

    /// <summary>
    /// An empty bracket carries nothing, so it is peeled. Fold drops "()" anyway, so this moves no
    /// identity key -- what changes is Cleaned, which is the text TMDB is searched with.
    /// </summary>
    [Theory]
    [InlineData("Foo ()", "Foo", "foo")]
    [InlineData("Foo []", "Foo", "foo")]
    [InlineData("Foo (  )", "Foo", "foo")]
    public void AnEmptyBracketIsPeeledFromTheCleanedTitleToo(string raw, string cleaned, string value)
    {
        var normalized = TitleNormalizer.Normalize(raw);

        Assert.Equal(cleaned, normalized.Cleaned);
        Assert.Equal(value, normalized.Value);
    }

    /// <summary>
    /// An unpaired surrogate does not take the run down. string.Normalize throws ArgumentException on one,
    /// and Fold is on the path of every title, every director and every cache key -- so one malformed cell
    /// would end a run that has already spent its requests, naming neither the title nor the column.
    /// </summary>
    [Fact]
    public void AnUnpairedSurrogateIsDroppedRatherThanThrown()
    {
        var high = "Foo \ud83d Bar";     // a high surrogate with nothing after it
        var low = "Foo \udc00 Bar";      // a low surrogate with nothing before it

        Assert.Equal("foo bar", TitleNormalizer.Normalize(high).Value);
        Assert.Equal("foo bar", TitleNormalizer.Normalize(low).Value);
        Assert.Equal("bar foo", TitleNormalizer.NormalizeDirectors("Foo \udc00 Bar"));
    }

    /// <summary>
    /// And a REAL pair comes through whole. What this CANNOT see is the scan stepping over a valid pair:
    /// a scan that mistook the low half of a legal emoji for a lone surrogate would take the rebuild path
    /// and still copy the pair correctly, so the output is identical either way. That one is a cost, not a
    /// behaviour, and no assertion over the result can pin it.
    /// </summary>
    [Fact]
    public void AValidSurrogatePairIsLeftAlone()
    {
        // U+1F600, which is a pair, and not a letter or a digit -- so Fold spaces it like any other
        // symbol rather than dropping it and joining the words either side.
        Assert.Equal("foo bar", TitleNormalizer.Normalize("Foo \ud83d\ude00 Bar").Value);
        Assert.Equal("foo bar", TitleNormalizer.Normalize("Foo Bar \ud83d\ude00").Value);

        // The identity of an ordinary title is untouched by the surrogate path existing at all.
        Assert.Equal("the a team", TitleNormalizer.Normalize("The A-Team").Value);
    }
}
