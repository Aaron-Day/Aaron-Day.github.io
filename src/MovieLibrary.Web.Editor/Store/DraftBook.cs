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
/// outliving a read of the file. The Movies page empties this on each explicit re-read, and on a return it
/// drops any draft whose record the file now states differently.</para>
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
}
