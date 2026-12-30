using System.Diagnostics.CodeAnalysis;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>
/// The film drafts, one per published key, held for the session rather than by the page that shows them.
/// </summary>
/// <remarks>
/// <para><b>So that typing survives a change of page.</b> Each editor tab is a route of its own, and a route
/// change destroys the page. Registered scoped, which in WebAssembly is the whole app session -- see
/// <see cref="EditorServices"/>.</para>
/// <para><b>A draft is good only for the entry it was built against</b>, so outliving the page does not mean
/// outliving a read of the file. The Movies page empties this on Try again. On a return to the page, and on a
/// folder grant that reads the file, it drops only the drafts whose record the file now states differently.</para>
/// <para><b>Films' typing only.</b> <see cref="StoreDraft"/> wraps the whole parsed file and is read again on
/// each load; holding one here would keep a stale copy of the file for the session.</para>
/// </remarks>
public sealed class DraftBook
{
    private readonly Dictionary<string, RecordDraft> held = new(StringComparer.Ordinal);

    public RecordDraft this[string key]
    {
        get => held[key];
        set => held[key] = value;
    }

    public IReadOnlyCollection<RecordDraft> Values => held.Values;

    public bool TryGetValue(string key, [MaybeNullWhen(false)] out RecordDraft draft) =>
        held.TryGetValue(key, out draft);

    public void Remove(string key) => held.Remove(key);

    public void Clear() => held.Clear();

    private readonly List<LeftSave> left = [];

    /// <summary>
    /// Keeps the report of a save for a later visit: one whose page was gone before it finished, or one whose
    /// store is written while its payload is still out, which the page withdraws if it is still there after.
    /// </summary>
    public void Leave(LeftSave save) => left.Add(save);

    /// <summary>Takes back a report nobody has collected.</summary>
    public void Withdraw(LeftSave save)
    {
        var at = left.FindIndex(one => ReferenceEquals(one, save));
        if (at >= 0) left.RemoveAt(at);
    }

    /// <summary>Restates a report nobody has collected. One already collected stays as it was said.</summary>
    public void Amend(LeftSave save, string sentence)
    {
        var at = left.FindIndex(one => ReferenceEquals(one, save));
        if (at >= 0) left[at] = save with { Sentence = sentence };
    }

    /// <summary>Hands over, once, the reports <paramref name="ready"/> accepts. The rest stay.</summary>
    public IReadOnlyList<LeftSave> Take(Func<LeftSave, bool> ready)
    {
        var taken = left.Where(ready).ToList();

        // By identity, as Withdraw and Amend find theirs: two reports that read alike are still two.
        left.RemoveAll(one => taken.Exists(other => ReferenceEquals(one, other)));
        return taken;
    }
}

/// <summary>What a save has to report to a later visit.</summary>
/// <param name="Key">The published key of the record saved.</param>
/// <param name="Sentence">The report, as the page would have made it.</param>
/// <param name="Pressed">What the draft held when Save was pressed. Null as <paramref name="Written"/> is.</param>
/// <param name="Written">
/// An untyped draft of the record as the save wrote it, to hold a later read of the file against. Null where the
/// report is said whatever the file then holds: a failed write, or a failed payload.
/// </param>
/// <param name="Before">
/// An untyped draft of the record as it was before the save, for telling a read made before the write landed.
/// Null as <paramref name="Written"/> is.
/// </param>
/// <param name="IfDetailsGone">
/// The report to make instead where <paramref name="Sentence"/> offers a retry and the visit collecting it no
/// longer holds the details.
/// </param>
public sealed record LeftSave(
    string Key, string Sentence, string? Pressed = null, RecordDraft? Written = null, RecordDraft? Before = null,
    string? IfDetailsGone = null);
