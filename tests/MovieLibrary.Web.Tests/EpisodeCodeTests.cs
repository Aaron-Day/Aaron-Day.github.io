using System.Globalization;
using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The grammar of an episode's address, which is the one place that decides what a malformed code means.
/// </summary>
/// <remarks>
/// <b>The grammar is in C# and not in the route template because Blazor's router cannot express it.</b> A
/// route parameter matches a whole segment, so <c>s{Season:int}e{Episode:int}</c> is not a legal template --
/// which means every address this app serves for an episode is parsed here, and a page that got a code it
/// could not read has exactly one behaviour to show.
/// </remarks>
public class EpisodeCodeTests
{
    [Theory]
    [InlineData("s3e7", 3, 7)]
    [InlineData("s1e1", 1, 1)]
    [InlineData("s24e494", 24, 494)]
    public void AWellFormedCodeIsTheSeasonAndTheEpisode(string code, int season, int episode)
    {
        Assert.Equal(new EpisodeSlot(season, episode), EpisodeCode.Parse(code));
    }

    /// <remarks>
    /// Every one of these is an address a visitor can type or a link can rot into, and the answer to all of
    /// them is the page's not-found state -- never an exception, and never a slot holding a zero that would
    /// then be looked up against season 0, which is the pipeline's bucket and not a season.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("s3")]
    [InlineData("e7")]
    [InlineData("3e7")]
    [InlineData("s3e")]
    [InlineData("sxey")]
    [InlineData("s0e7")]
    [InlineData("s3e0")]
    [InlineData("s-1e7")]
    [InlineData("S3E7")]
    [InlineData("s3e7extra")]
    [InlineData(" s3e7")]
    [InlineData("s03e07")]
    [InlineData("s3e7\n")]
    [InlineData("s99999999999e1")]
    [InlineData("s1e99999999999")]
    public void AnythingElseIsNotACode(string? code)
    {
        Assert.Null(EpisodeCode.Parse(code));
    }

    [Fact]
    public void FormatIsWhatParseReads()
    {
        var code = EpisodeCode.Format(3, 7);

        Assert.Equal("s3e7", code);
        Assert.Equal(new EpisodeSlot(3, 7), EpisodeCode.Parse(code));
    }

    /// <remarks>
    /// A two-digit season next to a two-digit episode is where "s1e10" could be read as an s11e0 shape, and
    /// int.MaxValue is the largest number the round trip must survive. The literal is the check; Parse
    /// reading it back is the second.
    /// </remarks>
    [Theory]
    [InlineData(1, 10, "s1e10")]
    [InlineData(11, 1, "s11e1")]
    [InlineData(10, 10, "s10e10")]
    [InlineData(int.MaxValue, int.MaxValue, "s2147483647e2147483647")]
    public void FormatRoundTripsAcrossTheRange(int season, int episode, string expected)
    {
        var code = EpisodeCode.Format(season, episode);

        Assert.Equal(expected, code);
        Assert.Equal(new EpisodeSlot(season, episode), EpisodeCode.Parse(code));
    }

    /// <remarks>
    /// CI runs invariant culture and this machine runs en-US, so the text of an identity is pinned under
    /// several. HONEST LIMIT: .NET formats ASCII digits for a non-negative int in every culture, so this
    /// passes even if <c>Format</c> drops its invariant culture; it guards against a future change that
    /// introduces a culture-sensitive format (a grouping separator, a negative sign), not against that one.
    /// </remarks>
    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("ar-SA")]
    [InlineData("fa-IR")]
    public void TheCodeAndTheKeyDoNotDependOnTheCulture(string culture)
    {
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);

            Assert.Equal("s1234e5678", EpisodeCode.Format(1234, 5678));
            Assert.Equal("the-bureau|s1234e5678", EpisodeCode.PreferenceKey("the-bureau", 1234, 5678));
            Assert.Equal(new EpisodeSlot(1234, 5678), EpisodeCode.Parse("s1234e5678"));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    /// <remarks>
    /// The slug is the address of a row the build could not place, and it has to survive the bucket being
    /// renumbered -- which placing any other stray row does.
    /// </remarks>
    [Theory]
    [InlineData("Cold Open", "cold-open")]
    [InlineData("The Pilot", "the-pilot")]
    [InlineData("Episode 1: Arrival!", "episode-1-arrival")]
    [InlineData("  Spaces   Everywhere  ", "spaces-everywhere")]
    public void ARowSlugIsLowerCaseAndHyphenated(string name, string expected)
    {
        Assert.Equal(expected, EpisodeCode.RowSlug(name));
    }

    /// <remarks>
    /// A name with nothing a slug can keep still has to produce SOMETHING, because the row exists and its
    /// page has to be reachable. Two such rows collide, and that is a known limitation whose outlet is the
    /// build's review queue: the queue names the row it could not place, so the one left unreachable is
    /// reported rather than merely lost. Stated here rather than cited, because the ruling behind it lives
    /// under a directory this repository does not publish, so a pointer to it resolves to nothing on a
    /// clone. "(2015)" and "[1999]" are the sharp cases: Slug.From peels the year and
    /// re-appends it, so an empty name part still yields "-2015", which is not empty and has a leading hyphen
    /// no slug rule produces.
    /// </remarks>
    [Theory]
    [InlineData("...")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("!!!")]
    [InlineData("(2015)")]
    [InlineData("[1999]")]
    public void ARowWithNoSluggableNameFallsBackToOneWord(string name)
    {
        Assert.Equal("episode", EpisodeCode.RowSlug(name));
    }

    [Fact]
    public void TwoNamelessRowsShareTheFallbackAddress()
    {
        Assert.Equal(EpisodeCode.RowSlug("..."), EpisodeCode.RowSlug("(2015)"));
        Assert.Equal("episode", EpisodeCode.RowSlug("!!!"));
    }

    /// <remarks>
    /// The slug is LOSSY: case, punctuation, accents and a year's brackets all fold away, so DISTINCT names
    /// share an address, and slug equality does not imply name equality. Anything keyed by a row's name must
    /// not assume the slug tells two rows apart. Each pair is asserted equal to the other and to one literal,
    /// so a change that moved both sides together would still fail on the literal.
    /// </remarks>
    [Fact]
    public void DistinctNamesCanShareOneRowSlug()
    {
        Assert.Equal(EpisodeCode.RowSlug("Pilot"), EpisodeCode.RowSlug("Pilot!"));
        Assert.Equal("pilot", EpisodeCode.RowSlug("Pilot!"));

        Assert.Equal(EpisodeCode.RowSlug("Pilot (2015)"), EpisodeCode.RowSlug("Pilot 2015"));
        Assert.Equal("pilot-2015", EpisodeCode.RowSlug("Pilot 2015"));

        Assert.Equal(EpisodeCode.RowSlug("Cafe"), EpisodeCode.RowSlug("Caf\u00E9"));
        Assert.Equal("cafe", EpisodeCode.RowSlug("Caf\u00E9"));
    }

    /// <remarks>
    /// The fold keeps every Unicode letter, not just ASCII ones, so a name in another script gives a
    /// non-ASCII slug (Cyrillic is lower-cased, a CJK name is kept as is). Recorded here so it is a known
    /// behaviour; the pipe still cannot occur in it. Kana is a case the fold alters: it strips marks, so a
    /// voiced kana loses its mark, which <see cref="TwoKanaNamesThatDifferOnlyByAVoicingMarkCollide"/>
    /// pins rather than leaving to this prose.
    /// </remarks>
    [Theory]
    [InlineData("\u041F\u0440\u0438\u0432\u0435\u0442", "\u043F\u0440\u0438\u0432\u0435\u0442")]
    [InlineData("\u6620\u753B", "\u6620\u753B")]
    public void ANameInAnotherScriptKeepsItsLetters(string name, string expected)
    {
        var slug = EpisodeCode.RowSlug(name);

        Assert.Equal(expected, slug);
        Assert.DoesNotContain('|', slug);
    }
    /// <summary>
    /// The sharpest case of the slug being lossy, and the reason a later task may not treat one address as
    /// one name. The fold decomposes a voiced kana and strips the combining mark, so PU becomes HU: two names
    /// a reader would never confuse arrive at one address. Measured, not reasoned -- the first non-ASCII case
    /// written here failed because of exactly this.
    /// </summary>
    [Fact]
    public void TwoKanaNamesThatDifferOnlyByAVoicingMarkCollide()
    {
        // "\u30D7\u30ED\u30ED\u30FC\u30B0" and "\u30D5\u30ED\u30ED\u30FC\u30B0": the first begins with the
        // voiced kana, the second with its unvoiced form. They are different words.
        var voiced = EpisodeCode.RowSlug("\u30D7\u30ED\u30ED\u30FC\u30B0");
        var plain = EpisodeCode.RowSlug("\u30D5\u30ED\u30ED\u30FC\u30B0");

        // The literal, so this cannot pass by both sides returning the same wrong thing: the voicing mark is
        // gone from the first kana AND from the last.
        Assert.Equal("\u30D5\u30ED\u30ED\u30FC\u30AF", voiced);
        Assert.Equal(voiced, plain);
    }

    /// <remarks>
    /// The pipe cannot occur in a <c>Slug.From</c> result or in a code -- the slug keeps lower-case letters
    /// (of any script), digits and hyphens -- so, for every caller that passes one, the two halves cannot be
    /// confused however the key is read, which is what keeps a rating on one episode from reading as a
    /// rating on another. PreferenceKey itself does not check its slug argument.
    /// </remarks>
    [Fact]
    public void ThePreferenceKeyIsTheSlugAndTheCodeJoinedByAPipe()
    {
        Assert.Equal("the-bureau|s3e7", EpisodeCode.PreferenceKey("the-bureau", 3, 7));
    }
}
