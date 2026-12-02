using MovieLibrary.Core.Models;

namespace MovieLibrary.Web.Services;

/// <summary>
/// The order episodes are read in: EPISODE NUMBER, THEN AIR DATE, THEN TITLE.
/// </summary>
/// <remarks>
/// <b>Why the page sorts at all, when the build already writes the file sorted.</b> <c>TvPipeline</c> emits
/// each season's episodes by number, so for every file this app has ever fetched this method is the identity.
/// It is here because the order a reader meets is then THIS app's ruling and not a property of a JSON file
/// served from a static host: <c>tv/{slug}.json</c> is fetched over the network, is hand-editable, and is
/// written by a pipeline whose own ordering nothing in this project forces to stay put. The owner asked on
/// 2026-12-01 for series name, season number, episode number, date; the first two are
/// <c>CatalogFilter.Order</c>'s and <c>ShowDetail.Ordered</c>'s, and these are the last two.
/// <para>
/// <b>SORTED IN C# AND NEVER IN CSS.</b> The rows are a list a screen reader reads in DOM order, so a
/// reordering rule in <c>ShowDetail.razor.css</c> would put a keyboard reader through them in one order and
/// a sighted reader in another (SC 1.3.2 Meaningful Sequence, SC 2.4.3 Focus Order). That file's own comment
/// forbids <c>order:</c>, <c>row-reverse</c> and <c>grid-template-areas</c> for the same reason.
/// </para>
/// <para>
/// <b>THE AIR DATE IS COMPARED AS A STRING, ON PURPOSE.</b> TMDB's <c>air_date</c> is <c>yyyy-MM-dd</c> and
/// the pipeline stores it verbatim, so an ordinal comparison IS a chronological one -- and it cannot throw,
/// cannot depend on the reader's culture, and cannot reorder the list between a machine in en-US and the
/// invariant culture CI runs under. <c>DateOnly.Parse</c> would buy nothing here and would have to decide
/// what to do with a malformed date; this orders it next to the dates it looks like and carries on.
/// </para>
/// <para>
/// <b>A row with no date sorts after a dated row it ties with.</b> A null <c>Air</c> marks a row the build
/// synthesised -- an owned sheet row that claimed no listed episode -- and the listed episode is the one a
/// reader is looking for. <c>OrderBy</c> would otherwise put null first, which is the opposite.
/// </para>
/// <para>
/// <b>The last two keys never fire on today's data, and are asserted directly for that reason.</b> Two
/// episodes of one season sharing a number cannot survive the page: <c>ShowDetail.razor</c> keys its rows on
/// <c>episode.E</c> and Blazor throws on duplicate sibling keys, so the duplicate would take the whole list
/// down before its order mattered. <c>EpisodeOrderTests</c> calls this method on tied input, which is the
/// only place the date and title keys are reachable -- and a sort key with no test is a sort key that can be
/// deleted without anything failing.
/// </para>
/// </remarks>
public static class EpisodeOrder
{
    /// <summary>The episodes in reading order. The input is not modified.</summary>
    public static IEnumerable<EpisodeRecord> Sorted(IEnumerable<EpisodeRecord> episodes) =>
        episodes
            .OrderBy(e => e.E)
            .ThenBy(e => e.Air is null)
            .ThenBy(e => e.Air, StringComparer.Ordinal)
            .ThenBy(e => e.T, StringComparer.Ordinal);
}
