using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The transform that turns a scraped game description into markup this app is willing to render.
/// <para>
/// WHY THERE IS A TRANSFORM AT ALL, in one line, because <c>GameProse</c> itself carries the long version:
/// 281 of the 308 published descriptions hold HTML, so rendering the field as TEXT shows a reader literal
/// <c>&lt;p&gt;</c> tags, and rendering it as raw markup ships a table with no header cells, two headings at
/// a level no page outline has, and anchors whose purpose cannot be determined. Neither is available, so a
/// narrow transform over a measured vocabulary is what is left.
/// </para>
/// <para>
/// <b>THESE TESTS PIN THE VOCABULARY AND NOT THE DATA.</b> Every subject below is a literal in this file.
/// <c>RepositoryFileTests.NoTestReadsTheOwnersOwnCatalog</c> forbids any test in this repository from
/// reading <c>wwwroot/data/</c>, so the collection cannot be walked here; the counts quoted in the comments
/// were measured against it at authoring time and are prose, not assertions. What IS asserted is that each
/// shape the scrape was measured to contain maps to the one thing it is supposed to map to, and that the
/// output's own tag set is closed.
/// </para>
/// </summary>
public class GameProseTests
{
    /// <summary>Every tag name that appears in the OUTPUT of the whole published collection.</summary>
    /// <remarks>
    /// MEASURED on 2026-12-28 by running this transform over all 308 published descriptions: the output held
    /// exactly these eleven names and no others, with 0 stray attributes and 0 unbalanced records. The
    /// measurement is not shipped, for the reason the class summary gives; what ships is this list and the
    /// per-shape assertions that keep the transform inside it.
    /// </remarks>
    private static readonly string[] Produced =
        ["br", "em", "li", "p", "strong", "table", "tbody", "td", "th", "tr", "ul"];

    /// <remarks>
    /// <b>THE CLOSED SET IS THE WHOLE POINT OF THE TRANSFORM, so it is asserted directly.</b> A reader who
    /// widens <c>Emit</c>'s switch by one case -- an <c>h4</c> passed through as an <c>h4</c>, say -- breaks
    /// the page's heading outline, and nothing in a markup contract would see it, because the markup
    /// contracts render this app from a fixture whose descriptions are a sentence and a paragraph.
    /// </remarks>
    [Fact]
    public void TheOutputHoldsNoTagOutsideTheSetThisTransformProduces()
    {
        // A <td> IS DRIVEN INSIDE A ROW, with a second cell beside it, and that is not a convenience: the
        // first cell of a row becomes a <th scope="row"> and the rest stay cells, so a bare <td> with no
        // <tr> round it would exercise one of the two arms and leave "th" out of the produced set --
        // which would make this test pass over a transform that had stopped promoting anything.
        var everyInputTag = string.Concat(GameProse.Vocabulary.Select(tag =>
            tag == "td" ? "<tr><td>text</td><td>text</td></tr>" : "<" + tag + ">text</" + tag + ">"));

        var produced = System.Text.RegularExpressions.Regex
            .Matches(GameProse.ToHtml(everyInputTag), @"</?\s*([A-Za-z][A-Za-z0-9]*)")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(Produced.OrderBy(t => t, StringComparer.Ordinal), produced);
    }

    /// <remarks>
    /// <b>THE VOCABULARY IS THE MEASURED INPUT SET and the test above drives every member of it</b>, so a
    /// name quietly dropped from it would leave that test asserting over a smaller alphabet and still
    /// passing. Sixteen names, measured over the published 308 on 2026-12-28.
    /// </remarks>
    [Fact]
    public void TheMeasuredInputVocabularyIsTheSixteenTagsTheScrapeCarries()
    {
        Assert.Equal(
            ["a", "b", "br", "div", "em", "h4", "i", "li", "p", "strike", "strong", "table", "tbody", "td",
             "tr", "ul"],
            GameProse.Vocabulary);
    }

    /// <remarks>
    /// <b>ONE CASE PER RULED SHAPE.</b> Each row is a decision rather than an example: the five kept tags
    /// survive, <c>b</c> and <c>i</c> become the semantic pair, <c>div</c> and <c>strike</c> and <c>a</c>
    /// lose their tag and keep their text, and <c>h4</c> becomes a bolded paragraph because the page's
    /// outline has no level for it -- an <c>h4</c> under the page's one <c>h2</c> would skip <c>h3</c>, and
    /// a heading inside a description that reads "Artists:" is a label rather than a section of the page.
    /// </remarks>
    [Theory]
    // KEPT, unchanged.
    [InlineData("<p>One.</p><p>Two.</p>", "<p>One.</p><p>Two.</p>")]
    [InlineData("<em>stress</em>", "<em>stress</em>")]
    [InlineData("<strong>weight</strong>", "<strong>weight</strong>")]
    [InlineData("<ul><li>A</li><li>B</li></ul>", "<ul><li>A</li><li>B</li></ul>")]
    // NORMALIZED to the semantic element, both spellings of the break included.
    [InlineData("<b>bold</b>", "<strong>bold</strong>")]
    [InlineData("<i>italic</i>", "<em>italic</em>")]
    [InlineData("one<br>two<br />three", "one<br />two<br />three")]
    // TAG DROPPED, TEXT KEPT. A div is a layout wrapper in a block the page already lays out; a strike is a
    // presentational element with no replacement in HTML5 that says what the scrape meant by it; an anchor
    // whose text reads "17+" has no determinable purpose, and three of the five in the collection are that
    // shape.
    [InlineData("<div>plain</div>", "plain")]
    [InlineData("<strike>gone</strike>", "gone")]
    [InlineData("""<a href="https://e.test/x">17+</a>""", "17+")]
    // PROMOTED to a paragraph whose text is bold, which says "label" without claiming an outline level.
    [InlineData("<h4>Artists:</h4>", "<p><strong>Artists:</strong></p>")]
    public void EachShapeTheScrapeCarriesBecomesTheOneThingItWasRuledTo(string scraped, string expected) =>
        Assert.Equal(expected, GameProse.ToHtml(scraped));

    /// <remarks>
    /// <b>THE ONE TABLE IN THE COLLECTION HAS TEN <c>td</c> AND ZERO <c>th</c></b>, which is SC 1.3.1 Info
    /// and Relationships failing at Level A: a data table with no header cells tells a screen reader nothing
    /// about which column or row a cell belongs to. It is a two-column contents list -- a label and a count
    /// -- so the first cell of each row is its ROW header, and <c>scope="row"</c> is what says so.
    /// <para>
    /// <b>Only the FIRST cell of each row, and the state resets per row.</b> A transform that promoted every
    /// cell would produce a table of nothing but headers, which is the same failure wearing the fix's
    /// clothes.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheFirstCellOfEveryRowBecomesARowHeaderAndTheRestStayCells()
    {
        const string scraped =
            "<table><tbody>"
            + "<tr><td>Cards</td><td>110</td></tr>"
            + "<tr><td>Dice</td><td>6</td></tr>"
            + "</tbody></table>";

        Assert.Equal(
            "<table><tbody>"
            + "<tr><th scope=\"row\">Cards</th><td>110</td></tr>"
            + "<tr><th scope=\"row\">Dice</th><td>6</td></tr>"
            + "</tbody></table>",
            GameProse.ToHtml(scraped));
    }

    /// <remarks>
    /// <b>NO ATTRIBUTE REACHES THE PAGE, FROM ANY TAG, KEPT OR DROPPED.</b> This is the property that makes
    /// rendering the field as markup defensible at all: the transform writes its own tags from a switch and
    /// never copies the scrape's, so there is no path by which an <c>href</c>, a <c>style</c>, an
    /// <c>onclick</c> or a <c>src</c> can travel from a 2023 scrape into this app's DOM. Measured over the
    /// published collection, the only attributes present are <c>href</c> and <c>target</c>; the test does not
    /// rest on that measurement, because the mechanism does not.
    /// </remarks>
    [Theory]
    [InlineData("""<p class="intro" onclick="steal()">text</p>""", "<p>text</p>")]
    [InlineData("""<em style="color:red">text</em>""", "<em>text</em>")]
    [InlineData("""<a href="javascript:steal()" target="_blank">text</a>""", "text")]
    [InlineData("""<img src="x" onerror="steal()">""", "")]
    [InlineData("<script>steal()</script>", "steal()")]
    public void NoAttributeAndNoUnknownTagSurvives(string scraped, string expected) =>
        Assert.Equal(expected, GameProse.ToHtml(scraped));

    /// <remarks>
    /// An absent description renders NOTHING, which is what lets the page guard the whole Description
    /// section on this method's output rather than on the raw field: 27 of the published 308 carry no
    /// description, and a heading over an empty box is the placeholder this project does not print.
    /// Whitespace is the same case -- a field holding a newline is an absent description with a character in
    /// it.
    /// </remarks>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \n ")]
    public void AnAbsentDescriptionProducesNothingAtAll(string? scraped) =>
        Assert.Equal(string.Empty, GameProse.ToHtml(scraped));

    /// <remarks>
    /// <b>TEXT IS CARRIED THROUGH UNTOUCHED, entities included</b>, because it is already HTML: the
    /// collection holds 115 non-breaking spaces written as entities, and a transform that escaped the
    /// ampersand would put "&amp;nbsp;" on the screen in place of a space. The corollary is the second case:
    /// a bare "&lt;" that starts no tag survives as itself, which is a browser's own parsing rule and is why
    /// the scanner keeps the character rather than discarding to the next "&gt;".
    /// </remarks>
    [Theory]
    [InlineData("Two&nbsp;players &amp; a deck.", "Two&nbsp;players &amp; a deck.")]
    [InlineData("A score < 3 is bad.", "A score < 3 is bad.")]
    [InlineData("No markup at all.", "No markup at all.")]
    public void TextBetweenTheTagsIsCarriedThroughAsItWasWritten(string scraped, string expected) =>
        Assert.Equal(expected, GameProse.ToHtml(scraped));
}
