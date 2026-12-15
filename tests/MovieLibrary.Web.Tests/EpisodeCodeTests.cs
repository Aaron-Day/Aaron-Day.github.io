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
    /// page has to be reachable. Two such rows collide, which the spec records as a known limitation with
    /// the review queue as its outlet.
    /// </remarks>
    [Theory]
    [InlineData("...")]
    [InlineData("")]
    [InlineData("!!!")]
    public void ARowWithNoSluggableNameFallsBackToOneWord(string name)
    {
        Assert.Equal("episode", EpisodeCode.RowSlug(name));
    }

    /// <remarks>
    /// The pipe cannot occur in a slug or in a code -- <c>Slug.From</c> emits lower-case letters, digits and
    /// hyphens -- so the two halves cannot be confused however the key is read, which is what keeps a rating
    /// on one episode from reading as a rating on another.
    /// </remarks>
    [Fact]
    public void ThePreferenceKeyIsTheSlugAndTheCodeJoinedByAPipe()
    {
        Assert.Equal("the-bureau|s3e7", EpisodeCode.PreferenceKey("the-bureau", 3, 7));
    }
}
