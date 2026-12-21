namespace MovieLibrary.Web.Services;

/// <summary>
/// The owner's own fields as a page lists them: BLANK ENTRIES DROPPED, THEN ORDERED BY
/// <see cref="StringComparer.Ordinal"/>.
/// </summary>
/// <remarks>
/// <b>They are a CONTRACT, which is why nothing here reads a value.</b> A key the owner adds by hand to the
/// record store survives every build in between with no code change, and nothing in this project interprets
/// the contents. This decides the ORDER and WHICH ROWS EXIST and touches nothing else.
/// <para>
/// <b>IT TAKES THE MAP AND NOT A RECORD, AND THAT IS THE WHOLE REASON ONE HELPER SERVES THREE PAGES.</b>
/// A film, a series and an episode carry the same <c>Dictionary&lt;string, string&gt;?</c> under three
/// unrelated record types; a helper that took <c>MovieRecord</c> would have forced the episode page to
/// write a third copy of this, which is how the film page and the series page came to disagree in the
/// first place -- one filtered and sorted, the other did neither, and nothing failed.
/// </para>
/// <para>
/// <b>ORDERED BY Ordinal AND NOT BY THE DICTIONARY'S OWN ORDER.</b> <c>Dictionary&lt;,&gt;</c> enumerates
/// in an order no documentation promises, and a page whose rows moved between two loads of the same record
/// would be SC 3.2.3 Consistent Navigation's problem in miniature -- a reader who learned where a row was
/// would find it somewhere else. Ordinal and not culture-aware, so the order cannot depend on the browser's
/// locale, and for the reason <c>EpisodeOrder</c> gives at length about the episode rows of the very file
/// an episode's map travels in: the order a reader meets is THIS app's ruling and not a property of a JSON
/// file that is fetched over the network, is hand-editable, and is written by a pipeline whose own ordering
/// nothing in this project forces to stay put.
/// </para>
/// <para>
/// <b>It is not a live reordering bug today, and the claim is not made.</b> The whole chain is
/// insertion-only -- the store's reader deserializes, the pipeline copies the map, the writer serializes,
/// the page deserializes, and no key is ever removed -- so two loads of one file enumerate alike. What this
/// is against is a runtime change, a serializer change, or a future path that removes a key.
/// </para>
/// <para>
/// <b>A BLANK KEY OR A BLANK VALUE IS SKIPPED, AND BLANK MEANS WHITESPACE AND NOT ONLY EMPTY.</b> A
/// <c>dt</c> with no text is a term a reader is told exists and cannot read, and a <c>dd</c> with no text is
/// the same from the other side; both are the shape that passes every automated check and says nothing. A
/// single space has a <c>Length</c> of 1 and renders exactly that shape, which is why the test is
/// <see cref="string.IsNullOrWhiteSpace"/> and not a length -- and it is the same test
/// <c>RecordStoreReader</c> applies to a key, so the two cannot disagree about what the word means.
/// </para>
/// <para>
/// <b>THE VALUE HALF IS THE LIVE ONE AND THE KEY HALF IS A SECOND LINE OF DEFENCE.</b>
/// <c>RecordStoreReader</c> refuses a blank extra KEY on a film record, on a series record and on an episode
/// correction, so a blank key reaches a page only through a hand-edited catalog file or a reader path that
/// stops checking. It checks no VALUE anywhere, and that asymmetry is the decision rather than an omission:
/// <c>"Shelf": ""</c> published and the series page rendered an empty <c>dd</c>, with a reader hearing the
/// term and then silence and nothing automated reporting it, and dropping the pair HERE is the designed
/// answer -- a reader that refused it would reject the owner's whole store over one empty cell.
/// </para>
/// </remarks>
public static class ExtraFields
{
    /// <summary>
    /// The rows one definition list should hold for this map, in reading order. Empty for null, so a caller
    /// tests the COUNT and never the map.
    /// </summary>
    public static List<KeyValuePair<string, string>> Rows(Dictionary<string, string>? extra) => extra is null
        ? []
        : [.. extra
            .Where(p => !string.IsNullOrWhiteSpace(p.Key) && !string.IsNullOrWhiteSpace(p.Value))
            .OrderBy(p => p.Key, StringComparer.Ordinal)];
}
