using System.Text;

namespace MovieLibrary.Web.Models;

/// <summary>
/// A game's description, which arrives as raw HTML from the scrape, turned into the markup a game's own page
/// renders.
/// </summary>
/// <remarks>
/// <para>
/// <b>THE DECISION, AND IT IS NEITHER "render it as text" NOR "hand it to MarkupString".</b> It is rendered as
/// MARKUP, through the narrow transform below, over a vocabulary that was measured and is closed. Both of the
/// obvious answers were weighed and both are wrong here:
/// </para>
/// <para>
/// <b>"As text" is the worst outcome available, not the conservative one.</b> Razor HTML-encodes an
/// interpolated string, so rendering the value as text puts the literal characters <c>&lt;p&gt;</c>,
/// <c>&lt;br /&gt;</c>, <c>&amp;amp;</c> and <c>&amp;quot;</c> on screen -- MEASURED on 2026-12-28: 257 of the
/// 281 descriptions in the collection carry markup, and one of them, <c>pandemic</c>, carries all four of those
/// shapes. "Strip the tags and rebuild the paragraphs" would be a transform too, so the only real question was
/// ever WHICH transform.
/// </para>
/// <para>
/// <b>Raw markup is wrong for three measured reasons, none of them about injection.</b> (1) The collection's
/// ONE table, in <c>cards-against-humanity-2012-holiday-pack</c>, is five rows of label/value pairs with ten
/// <c>td</c> and no <c>th</c> and no caption: SC 1.3.1 Info and Relationships, and no axe rule fires on a small
/// two-column table with no header cell, so a scan would never report it. (2) Two records carry an
/// <c>h4</c> -- <c>pandemic</c> ("Artists:") and <c>sequence-game</c> ("Contents") -- which skips a level on a
/// page whose outline is h1 then h2, and puts a bare "Artists:" into the heading list a screen reader
/// navigates by. (3) Three of the five anchors have no determinable link purpose: the texts are
/// <c>Best With 5</c>, <c>Filler - Under 30 Minutes</c> and <c>17+</c>, and "17+" reads in context as the
/// suggested age rather than as a link to a retailer (SC 2.4.4).
/// </para>
/// <para>
/// <b>The injection argument is deliberately NOT inflated, because it is the weakest one.</b> MEASURED across
/// all 281 descriptions: no <c>script</c>, no <c>iframe</c>, no <c>img</c>, no <c>style</c> element, no
/// <c>style</c> attribute, no <c>on*</c> handler and no <c>javascript:</c> URL. The only attributes present
/// anywhere are <c>href</c> (5) and <c>target</c> (3), both on anchors this drops. The catalogue is a frozen
/// snapshot that nothing re-fetches, and its only remaining writer is the owner editing his own committed
/// file -- the same trust level as this source code. A sanitiser dependency would be a payload cost for a
/// threat model of one. What keeps that honest is the shape of <see cref="ToHtml"/>: it emits ONLY the tags in
/// <see cref="Vocabulary"/>, with every attribute stripped, and drops any other tag it meets. A
/// <c>script</c> that ever appeared in the data could not reach the document as an element.
/// </para>
/// <para>
/// <b>What a tag outside the vocabulary costs, stated plainly because it is the one thing this cannot
/// catch.</b> An unknown tag is dropped and its TEXT survives, silently. The ruling this implements asked for
/// a test over the published file that would go red if the data ever grew a <c>script</c>, a second
/// <c>table</c> or an <c>h2</c>; that test cannot be written, because
/// <c>RepositoryFileTests.NoTestReadsTheOwnersOwnCatalog</c> forbids a test from reading the owner's own
/// catalogue at all. So the vocabulary is pinned against FIXTURES instead
/// (<c>GameProseTests</c>): every tag in it is pinned to its ruled outcome, and the drop is pinned on five
/// tags outside it. The data can only grow a seventeenth tag through a hand edit to the owner's own file, and
/// what that costs is a dropped element rather than an injected one.
/// </para>
/// <para>
/// <b>Do not "fix" the data.</b> The transform runs at render time. games.json is the one catalogue file the
/// owner reads as a git diff, and rewriting it would destroy that.
/// </para>
/// </remarks>
internal static class GameProse
{
    /// <summary>
    /// Every tag the collection's descriptions contain, and the only tags <see cref="ToHtml"/> will emit.
    /// </summary>
    /// <remarks>
    /// MEASURED over all 281 descriptions on 2026-12-28, with occurrences as ELEMENTS: <c>p</c> 569,
    /// <c>br</c> 645, <c>em</c> 143, <c>strong</c> 136, <c>li</c> 70, <c>div</c> 25, <c>b</c> 14,
    /// <c>ul</c> 13, <c>td</c> 10, <c>i</c> 7, <c>tr</c> 5, <c>a</c> 5, <c>h4</c> 2, <c>table</c> 1,
    /// <c>tbody</c> 1, <c>strike</c> 1. Nothing else appears. The list is alphabetical so it can be read
    /// against that tally.
    /// </remarks>
    public static readonly string[] Vocabulary =
        ["a", "b", "br", "div", "em", "h4", "i", "li", "p", "strike", "strong", "table", "tbody", "td", "tr", "ul"];

    /// <summary>
    /// The description as markup for <c>MarkupString</c>. Null or blank in, empty out, so the page's guard is
    /// a presence test and not a second copy of this rule.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The seven cases, each ruled and each with its reason:</b>
    /// <list type="bullet">
    /// <item><c>p br em strong ul li table tbody tr</c> -- kept, attributes stripped.</item>
    /// <item><c>b</c> to <c>strong</c> and <c>i</c> to <c>em</c> -- presentational to semantic, no visual
    /// change.</item>
    /// <item><c>div</c> -- the tag is dropped and its contents kept. All 25 are bare block wrappers.</item>
    /// <item><c>strike</c> -- dropped. Struck-through text carries meaning by presentation alone with no
    /// accessible equivalent (SC 1.3.1), and a visually-hidden qualifier for one occurrence is not worth
    /// it. The one is in <c>the-red-dragon-inn-7-the-tavern-crew</c>, where the joke reads perfectly well
    /// without it.</item>
    /// <item><c>h4</c> to <c>&lt;p&gt;&lt;strong&gt;</c> -- keeps the visual subheading and keeps it out of
    /// the page's outline and the rotor's heading list. The same trade the series page makes for its season
    /// summaries.</item>
    /// <item><c>a</c> -- the anchor is dropped and its inner text kept. See the type remarks for the SC 2.4.4
    /// reading; also, the destinations are a retailer and a 2023 file share on a page that states in its own
    /// words that the data is a 2023 snapshot, so the page cannot vouch for either, and they would add five
    /// tab stops inside running prose. The page renders the game's own rulebook and official links as named
    /// rows, so nothing a reader can act on is lost: "1 core rulebook with appendix" still reads correctly as
    /// prose.</item>
    /// <item><c>td</c> -- the FIRST cell of each row becomes <c>&lt;th scope="row"&gt;</c> and the rest stay
    /// <c>td</c>. That fixes SC 1.3.1 deterministically on the one table's shape, which is a label in the
    /// first cell of every row. The table is kept rather than dropped because it is the only place that
    /// record's designer and publisher names appear: its own <c>PlayerCounts</c> is empty and its
    /// <c>MaxPlaytime</c>, <c>MinAge</c> and <c>YearPublished</c> are all absent, so the page draws no rows
    /// of its own for any of it.</item>
    /// </list>
    /// </para>
    /// <para>
    /// <b>A <c>&lt;</c> that starts no tag stays a <c>&lt;</c>.</b> No description holds one today -- MEASURED,
    /// every angle bracket in the collection belongs to a tag -- and the browser's own parser treats
    /// <c>&lt;</c> before a non-letter as text, so matching that is what keeps the transform from deleting
    /// text a raw render would have shown.
    /// </para>
    /// <para>
    /// A hand-rolled scanner and not a regular expression: the <c>td</c> rule needs to know which cell of the
    /// row it is in, which is a state machine either way, and one pass that carries that state is easier to
    /// read than a pattern plus a match evaluator holding the same two flags.
    /// </para>
    /// </remarks>
    public static string ToHtml(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return string.Empty;

        var html = new StringBuilder(description.Length);
        var firstCellPending = false;
        var inFirstCell = false;
        var at = 0;

        while (at < description.Length)
        {
            var open = description.IndexOf('<', at);
            if (open < 0) break;

            var shut = description.IndexOf('>', open);
            if (shut < 0) break;

            if (Named(description, open, out var closing, out var name))
            {
                html.Append(description, at, open - at);
                Emit(html, name, closing, ref firstCellPending, ref inFirstCell);
                at = shut + 1;
            }
            else
            {
                // Not a tag at all: keep the "<" and carry on from just after it, so a "<" in prose survives.
                html.Append(description, at, open - at + 1);
                at = open + 1;
            }
        }

        html.Append(description, at, description.Length - at);

        return html.ToString();
    }

    /// <summary>
    /// Reads the tag name at <paramref name="open"/>, or answers false where what follows the <c>&lt;</c> is
    /// not a tag name at all. Leading whitespace is allowed, as a browser's parser allows it.
    /// </summary>
    private static bool Named(string text, int open, out bool closing, out string name)
    {
        closing = false;
        name = string.Empty;

        var at = open + 1;
        while (at < text.Length && char.IsWhiteSpace(text[at])) at++;

        if (at < text.Length && text[at] == '/')
        {
            closing = true;
            at++;
            while (at < text.Length && char.IsWhiteSpace(text[at])) at++;
        }

        var start = at;
        while (at < text.Length && char.IsAsciiLetterOrDigit(text[at])) at++;

        if (at == start || !char.IsAsciiLetter(text[start])) return false;

        name = text[start..at].ToLowerInvariant();

        return true;
    }

    /// <summary>Appends what one tag becomes. A name outside the vocabulary appends nothing.</summary>
    private static void Emit(
        StringBuilder html, string name, bool closing, ref bool firstCellPending, ref bool inFirstCell)
    {
        switch (name)
        {
            case "p" or "em" or "strong" or "ul" or "li" or "table" or "tbody":
                html.Append(closing ? "</" : "<").Append(name).Append('>');
                break;

            case "br":
                if (!closing) html.Append("<br />");
                break;

            case "b":
                html.Append(closing ? "</strong>" : "<strong>");
                break;

            case "i":
                html.Append(closing ? "</em>" : "<em>");
                break;

            case "h4":
                html.Append(closing ? "</strong></p>" : "<p><strong>");
                break;

            case "tr":
                html.Append(closing ? "</tr>" : "<tr>");
                firstCellPending = !closing;
                inFirstCell = false;
                break;

            case "td" when closing:
                html.Append(inFirstCell ? "</th>" : "</td>");
                inFirstCell = false;
                break;

            case "td":
                html.Append(firstCellPending ? "<th scope=\"row\">" : "<td>");
                inFirstCell = firstCellPending;
                firstCellPending = false;
                break;

            // "div", "strike" and "a" keep their contents and lose their tag, and so does anything the
            // vocabulary does not name. See the remarks above for what that costs.
            default:
                break;
        }
    }
}
