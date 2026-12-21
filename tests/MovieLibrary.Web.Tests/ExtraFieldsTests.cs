using MovieLibrary.Web.Services;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The rows a page lists for the owner's own fields: blanks dropped, then Ordinal order.
/// </summary>
/// <remarks>
/// <b>Why this class exists at all, when three page suites render the list.</b> Each of those asserts the
/// rule through ONE fixture, which is one arrangement of keys; this calls the method, so the cases a
/// fixture cannot reasonably hold -- a null map, a map whose every pair is blank, keys whose Ordinal order
/// differs from a culture-aware one -- are reachable. The pages keep their own assertions too: a page that
/// stopped calling this and went back to reading the map would leave every test here green.
/// </remarks>
public class ExtraFieldsTests
{
    private static string[] Terms(Dictionary<string, string>? extra) =>
        [.. ExtraFields.Rows(extra).Select(p => p.Key)];

    /// <remarks>
    /// Empty and not null, so a caller tests the COUNT and never the map. All three pages are written
    /// <c>is { Count: > 0 }</c>, which on a null would be the no-section branch by accident rather than by
    /// rule, and the day one of them stopped guarding first it would throw instead.
    /// </remarks>
    [Fact]
    public void ARecordWithNoFieldsOfItsOwnHasNoRows()
    {
        Assert.Empty(ExtraFields.Rows(null));
        Assert.Empty(ExtraFields.Rows([]));
    }

    /// <remarks>
    /// <c>Dictionary&lt;,&gt;</c> enumerates in an order no documentation promises, and rows that moved
    /// between two loads of one record would be SC 3.2.3 Consistent Navigation's problem in miniature.
    /// </remarks>
    [Fact]
    public void TheRowsAreOrderedByTheirNameAndNotByTheMapsOwnOrder()
    {
        Assert.Equal(["Box", "Case", "Shelf"],
                     Terms(new() { ["Shelf"] = "C1", ["Case"] = "keep case", ["Box"] = "4" }));
    }

    /// <remarks>
    /// ORDINAL AND NOT CULTURE-AWARE, so the order cannot depend on the browser's locale -- and CI runs
    /// under the invariant culture where the owner's machine does not. Ordinal sorts every upper-case
    /// letter before every lower-case one, which a culture-aware comparison interleaves; these three keys
    /// come back in one order under <c>StringComparer.Ordinal</c> and in another under any of the
    /// linguistic comparers, so a comparer swapped for a "nicer" one fails here rather than shipping.
    /// </remarks>
    [Fact]
    public void TheOrderIsOrdinalAndNotTheReadersLocales()
    {
        Assert.Equal(["Shelf", "box", "case"],
                     Terms(new() { ["case"] = "a", ["Shelf"] = "b", ["box"] = "c" }));
    }

    /// <remarks>
    /// A <c>dt</c> with no text is a term a reader is told exists and cannot read, and a <c>dd</c> with no
    /// text is the same from the other side; both are the shape that passes every automated check and says
    /// nothing. BOTH HALVES ARE LOAD-BEARING: the VALUE half is live on all three pages, because
    /// <c>RecordStoreReader</c> checks no extra value anywhere, and the KEY half is the second line of
    /// defence behind the blank-key refusal every record and every episode correction gets there.
    /// <para>
    /// <b>WHITESPACE AS WELL AS EMPTY, and that is the half a length cannot see.</b> A single space has a
    /// <c>Length</c> of 1, so a filter written on the length passes it through and the page renders the
    /// very shape this is against; the pair spelled with spaces here is the one that fails such a filter.
    /// "Blank" already means whitespace everywhere else in this project -- it is what the reader tests for
    /// a key -- so a narrower rule here would be two meanings for one word.
    /// </para>
    /// </remarks>
    [Fact]
    public void APairWithABlankNameOrABlankValueIsDroppedAndNotPadded()
    {
        Assert.Equal(["Keep"],
                     Terms(new()
                     {
                         ["Keep"] = "this", ["Blank value"] = "", [""] = "nameless",
                         ["Spaced value"] = " ", ["   "] = "spaced name",
                     }));
    }

    /// <remarks>
    /// Every pair blank is the case the pages' <c>Count: > 0</c> guard needs to be about the ROWS and not
    /// about the map: a map with entries in it that all drop leaves a heading over an empty list unless
    /// the guard reads what comes back from here.
    /// </remarks>
    [Fact]
    public void AMapWhoseEveryPairIsBlankLeavesNoRowsForASectionToHold()
    {
        Assert.Empty(ExtraFields.Rows(new()
        {
            ["Blank value"] = "", [""] = "nameless", ["Tabbed value"] = "\t", [" "] = "spaced name",
        }));
    }

    /// <summary>The value travels with its name, unchanged: nothing here interprets the contents.</summary>
    [Fact]
    public void EachRowKeepsItsOwnValue()
    {
        Assert.Equal([new KeyValuePair<string, string>("Cut", "Extended"),
                      new KeyValuePair<string, string>("Reel", "2")],
                     ExtraFields.Rows(new() { ["Reel"] = "2", ["Cut"] = "Extended" }));
    }
}
