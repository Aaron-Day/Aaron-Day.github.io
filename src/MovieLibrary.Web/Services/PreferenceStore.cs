using System.Text.Json;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Services;

/// <summary>Which of the four key spaces a title lives in. See <see cref="PreferenceDocument"/>.</summary>
public enum TitleKind
{
    Film,
    Series,

    /// <summary>
    /// One episode of one series, keyed by <c>EpisodeCode.PreferenceKey</c>: the series slug, a pipe, and
    /// the episode's code. A THIRD MAP AND NOT A PREFIX IN THE SERIES MAP, for the reason
    /// <c>PreferenceDocument</c> gives for keeping films and series apart: the key spaces are not disjoint,
    /// and one map would let a collision move a favourite from one title to another in silence.
    /// </summary>
    Episode,

    /// <summary>
    /// One board game, keyed by its <c>Handle</c>: a fourth map for the same reason, since a handle reads
    /// like a series slug and the two may collide.
    /// </summary>
    Game,
}

/// <summary>Whether an import happened at all, and if not, why -- in the terms the page has to say.</summary>
public enum ImportOutcome
{
    Done,

    /// <summary>Not a document this app wrote, or not readable as one. Nothing was changed.</summary>
    NotOurFile,

    /// <summary>Written by a later version of the site than this one. Nothing was changed.</summary>
    NewerVersion,
}

/// <summary>What an import did, for the sentence the page puts on screen afterwards.</summary>
/// <remarks>
/// Counts and not a bare success, because "imported" on its own tells the owner nothing he can check: the
/// file he picked may have been the empty one from the device he never uses, and the only way he finds out
/// is the page saying how many titles and lists it read. <see cref="DroppedRatings"/> is separate because it
/// is the one number that means something went wrong in a file he may want to look at.
/// </remarks>
public readonly record struct ImportReport(
    ImportOutcome Outcome, int Films = 0, int Series = 0, int Episodes = 0, int Games = 0, int Lists = 0,
    int DroppedRatings = 0);

/// <summary>How a list edit went, in the terms a page has to tell the owner about.</summary>
/// <remarks>
/// A result and not an exception: an empty name and a name he already used are both things a person does,
/// not defects, and each one needs a sentence on screen beside the control he typed into (SC 3.3.1 Error
/// Identification). <c>NoSuchList</c> is the one that should never happen from the UI, and it is here rather
/// than as a throw because a stale list id in a second tab is a real sequence.
/// </remarks>
public enum ListEdit
{
    Done,
    EmptyName,
    DuplicateName,
    NoSuchList,
}

/// <summary>What an import does to what is already here.</summary>
public enum ImportMode
{
    /// <summary>
    /// Keep both sides. A star on either device stays starred, a score in the FILE wins over one here, a
    /// score only here is kept, and list memberships are unioned.
    /// </summary>
    /// <remarks>
    /// <b>A null score in the file does not erase one here, and that asymmetry is deliberate.</b> "I have
    /// not scored this" is what every untouched title in the file says, so letting it win would make
    /// importing a file from a device he barely used wipe the scores on the device he actually uses -- and
    /// the merge is the mode offered precisely to the owner who does not want to lose anything.
    /// <see cref="Replace"/> is there for when he does.
    /// </remarks>
    Merge,

    /// <summary>
    /// Discard the library this browser holds and keep only the file's. The page size and the games view
    /// are not part of the library and stay: see <c>PreferenceStore.ImportAsync</c>.
    /// </summary>
    Replace,
}

/// <summary>
/// The owner's own state over the catalog -- starred titles, his scores, his lists -- held in memory and
/// written through to the browser behind it.
/// </summary>
/// <remarks>
/// <para>
/// <b>READS ARE SYNCHRONOUS AND THAT IS THE WHOLE SHAPE OF THIS CLASS.</b> A star has to flip in the frame
/// the owner clicks it: a toggle whose <c>aria-pressed</c> waited on a round trip through interop would
/// announce the OLD state to a screen reader, because the attribute is read when focus and state settle and
/// not when the write lands. So every query here answers from the document already in memory, and the write
/// is what is awaited afterwards -- which is also why a failed write is an exception the caller reports
/// rather than a return value it may ignore.
/// </para>
/// <para>
/// <b>An entry that says nothing is REMOVED.</b> Unstarring a title does not leave <c>{"fav":false}</c>
/// behind: the document is what gets exported to another device and read back by a build that may be years
/// newer, and a file that remembers every title the owner ever touched is both larger and a worse record of
/// what he meant than one holding only what he said.
/// </para>
/// <para>
/// <b>PUBLIC, and only because a component injects it.</b> <c>@inject</c> generates a public property on
/// the generated component class, so an internal service type is CS0053 Inconsistent accessibility -- not a
/// warning this project could waive -- and the Razor SDK offers no way to make the component internal
/// instead. <c>TileFact</c> carries the same note for the same reason, one layer out. The interface and the
/// exception follow: a public class cannot take an internal constructor parameter (CS0051) and cannot throw
/// a type a caller is unable to name.
/// </para>
/// </remarks>
public sealed class PreferenceStore(IPreferenceStorage storage)
{
    /// <summary>
    /// How the document is written, and it is NOT the web defaults.
    /// </summary>
    /// <remarks>
    /// Every property name is spelled by a <c>JsonPropertyName</c> on the model, so a naming policy here
    /// would be a second answer to the same question -- and the one that lost would be invisible until a
    /// document written by one build failed to read in another. Nothing is indented: this is a machine
    /// document in a 5 MB budget, and the export is the same bytes.
    /// </remarks>
    internal static readonly JsonSerializerOptions Format = new() { WriteIndented = false };

    private PreferenceDocument document = new();
    private bool loaded;

    /// <summary>Whether <see cref="LoadAsync"/> has run. False means every query is answering from a blank document.</summary>
    public bool Loaded => loaded;

    /// <summary>The owner's lists, in the order he made them.</summary>
    public IReadOnlyList<TitleList> Lists => document.Lists;

    /// <summary>The reader's chosen page size, or null if they have never chosen one.</summary>
    public int? PageSize => document.PageSize;

    /// <summary>The reader's chosen view of the games wall, or null if they have never chosen one.</summary>
    public GameView? GamesView => QueryState.ViewNamed(document.GamesView);

    /// <summary>
    /// Reads what this browser holds. Once: a second call is a no-op, so a page that loads on navigation
    /// cannot throw away an edit made since.
    /// </summary>
    /// <remarks>
    /// A document this build cannot read is REPLACED rather than repaired, and that is a deliberate loss:
    /// the alternative is guessing at a shape some other build wrote, and a wrong guess puts a favorite on
    /// the wrong film. A version NEWER than this build's is the case that will really happen -- the owner
    /// opens an older tab. It is read as far as it parses, and nothing protects what is stored: the version is
    /// checked by <see cref="Inspect"/> alone, for an import, so the next edit here writes the document back
    /// with whatever this build could not hold left out.
    /// </remarks>
    public async Task LoadAsync()
    {
        if (loaded) return;

        loaded = true;
        document = Parse(await storage.ReadAsync()) ?? new PreferenceDocument();
    }

    /// <summary>
    /// Reads what this browser holds WITHOUT awaiting, and says whether it managed to. Call it from
    /// <c>OnInitialized</c>, before the first await, and fall back to <see cref="LoadAsync"/>.
    /// </summary>
    /// <remarks>
    /// <see cref="IPreferenceStorage.ReadNow"/> carries the argument for why this exists at all: sixty
    /// toggles may not flip after the first paint. False means this runtime cannot read synchronously, not
    /// that the browser holds nothing -- so a caller that treated false as "nothing saved" would show every
    /// title unstarred for ever in exactly the hosts where the fallback was supposed to cover it.
    /// </remarks>
    public bool LoadNow()
    {
        if (loaded) return true;

        if (storage.ReadNow() is not { } json) return false;

        loaded = true;
        document = Parse(json) ?? new PreferenceDocument();

        return true;
    }

    /// <summary>What the owner has saved about one title, which is an empty entry where he has saved nothing.</summary>
    public TitlePreference For(TitleKind kind, string key) =>
        Map(kind).TryGetValue(key, out var found) ? found : new TitlePreference();

    public bool IsFavorite(TitleKind kind, string key) => For(kind, key).Favorite;

    public int? RatingOf(TitleKind kind, string key) => For(kind, key).Rating;

    public bool IsInList(TitleKind kind, string key, string listId) =>
        For(kind, key).ListIds.Contains(listId, StringComparer.Ordinal);

    /// <summary>How many titles are in one list, of every kind together.</summary>
    /// <remarks>
    /// <b>For the deleting confirmation, and that is why it counts every map.</b> SC 3.3.4 Error
    /// Prevention asks that an action which destroys data be reversible, checked, or CONFIRMED -- and a
    /// confirmation that says "delete this list?" without saying what is in it is not information the owner
    /// can act on: the whole question is whether this is the list with forty films in it or the empty one he
    /// made by mistake. Deleting a list takes every title out of it (<see cref="DeleteListAsync"/>), so the
    /// count is the size of what he is about to lose.
    /// <para>
    /// A WALK of every map rather than a counter kept on the list. Membership is stored on the title, which
    /// is what makes "which lists is this in" cheap on a record page; the reverse question is asked once,
    /// on one page, about a document of a few thousand entries at most, so it is counted when it is asked.
    /// A cached count would be a second answer that could disagree with the first.
    /// </para>
    /// <para>
    /// <b>This is the STORED total, and the number a list row shows is deliberately a different one.</b> A
    /// membership stays stored when its record stops being published, which is what makes hiding a record
    /// lossless; the delete question counts those too because they all go when the list does, while the row
    /// counts what the reader can open, as closely as a page that has not read every series file can tell
    /// (<see cref="CountInPublished"/>). Do not unify the two: either
    /// the row promises titles he cannot open, or the confirmation understates what he is about to lose.
    /// </para>
    /// </remarks>
    public int CountIn(string listId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);

        return document.Films.Values.Count(e => e.ListIds.Contains(listId, StringComparer.Ordinal))
             + document.Series.Values.Count(e => e.ListIds.Contains(listId, StringComparer.Ordinal))
             + document.Episodes.Values.Count(e => e.ListIds.Contains(listId, StringComparer.Ordinal))
             + document.Games.Values.Count(e => e.ListIds.Contains(listId, StringComparer.Ordinal));
    }

    /// <summary>
    /// How many of one list's titles the catalog still publishes - the number a row shows, because it is the
    /// number the reader can act on.
    /// </summary>
    /// <remarks>
    /// <b>Not the same as <see cref="CountIn"/>, and the difference is deliberate.</b> A membership is kept
    /// when its record stops being published, which is what makes hiding a record reversible with nothing
    /// lost; a row counting those would promise titles the reader cannot open. The DELETE question keeps the
    /// stored total: what he is about to lose includes the memberships he cannot currently see.
    /// <para><b>Two key spaces, never one combined set.</b> A film membership is keyed by the published
    /// record key and a series by its slug - the same two keys <c>CatalogFilter</c> marks by - and one set
    /// over both silently under- or over-counts the moment a slug collides with a key.</para>
    /// <para>
    /// <b>AN EPISODE IS COUNTED BY ITS SERIES, WHICH IS AN OVER-APPROXIMATION AND IS THE CHOSEN ONE.</b> An
    /// episode's key is a series slug, a pipe and a slot, so the slug half is asked against
    /// <paramref name="seriesKeys"/> -- the SAME set the series map is asked against. That is not the
    /// combined set the paragraph above refuses: an episode's slug half IS a series slug by construction, the
    /// maps stay apart, and a film key that reads like a slug still cannot be confused with one. What
    /// this cannot see is the SLOT. An episode of a published series that the series no longer carries -- a
    /// re-cut, a row removed -- is counted here and would answer not-found if he followed it. The precise
    /// answer needs the published episode keys, and those are in <c>data/tv/{slug}.json</c>: one file per
    /// series, 122 of them. A page does not read them to print a number beside a list's name.
    /// </para>
    /// <para>
    /// <b>The direction of that error was chosen and not inherited.</b> Leaving episodes out made every
    /// episode read as unpublished, so a list holding nothing but episodes showed "0 titles" in its row
    /// while its delete question read "3 titles come out of it, 3 of them not in the library at the moment":
    /// a row that denies a list with something in it, and a confirmation whose one clause was false about
    /// every title it covered. That is wrong always. The state is reachable only through a hand-edited
    /// import file today, since no page puts an episode into a list -- <c>ListChoices</c> renders on the
    /// film page and the series page alone -- and it is answered here rather than left to that, because
    /// this type takes the keys it is given and a reader with an imported file is the reader least able to
    /// explain a wrong number. This is wrong for an episode whose series was re-cut after he
    /// rated it. Nothing on the lists page says anything about the case, because a caveat the page cannot
    /// condition on would be read in every row for ever and there is nothing the reader could do with it; the
    /// episode's own address answers a slot the library does not carry with the not-found state
    /// <see cref="EpisodeCode"/>'s remarks exist for.
    /// </para>
    /// <para>
    /// <b>GAMES ARE NOT COUNTED HERE.</b> No page puts a game into a list, so a games membership can only
    /// come from a hand-edited import file, and there is no published-games key set to ask it against. Such a
    /// membership is in <see cref="CountIn"/>'s total and not in this one. The day a control adds a game to a
    /// list, this method takes the games' handles in the same change.
    /// </para>
    /// <para>A key with no pipe in it is counted for nobody; <see cref="EpisodeCode.SeriesOf"/> owns that
    /// reading and says why.</para>
    /// <para>The caller passes the published keys because this type knows nothing about the catalog and must
    /// not learn: it is the owner's saved state, read on every page, and a catalog dependency here would put
    /// a network read behind every mark the site draws. Counted when asked, for the reason the remarks on
    /// <see cref="CountIn"/> give: a cached count is a second answer that can disagree with the first.</para>
    /// </remarks>
    public int CountInPublished(string listId, IReadOnlySet<string> filmKeys, IReadOnlySet<string> seriesKeys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);
        ArgumentNullException.ThrowIfNull(filmKeys);
        ArgumentNullException.ThrowIfNull(seriesKeys);

        return Count(document.Films, key => filmKeys.Contains(key))
             + Count(document.Series, key => seriesKeys.Contains(key))
             + Count(document.Episodes, key => EpisodeCode.SeriesOf(key) is { } slug && seriesKeys.Contains(slug));

        // The membership test is spelled ONCE and each kind supplies only its own published question: a
        // second copy of "is in this list" is a second answer, and the one that lost would be a wrong number.
        int Count(Dictionary<string, TitlePreference> map, Func<string, bool> published) =>
            map.Count(e => published(e.Key) && e.Value.ListIds.Contains(listId, StringComparer.Ordinal));
    }

    private Dictionary<string, TitlePreference> Map(TitleKind kind) => kind switch
    {
        TitleKind.Film => document.Films,
        TitleKind.Series => document.Series,
        TitleKind.Episode => document.Episodes,
        TitleKind.Game => document.Games,

        // Unreachable while TitleKind has four members, and a throw rather than a default map because the
        // default would be SOMEBODY's state written into the wrong one.
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Not a kind of title this store holds."),
    };

    /// <summary>Stars or unstars a title.</summary>
    public Task SetFavoriteAsync(TitleKind kind, string key, int tmdbId, bool favorite) =>
        EditAsync(kind, key, tmdbId, entry => entry with { Favorite = favorite });

    /// <summary>Sets the owner's own score, or clears it with null. See <see cref="TitlePreference.Rating"/>.</summary>
    public Task SetRatingAsync(TitleKind kind, string key, int tmdbId, int? rating)
    {
        if (rating is { } value and (< TitlePreference.MinRating or > TitlePreference.MaxRating))
            throw new ArgumentOutOfRangeException(
                nameof(rating), value,
                $"A rating is {TitlePreference.MinRating} to {TitlePreference.MaxRating} on TMDB's own scale, "
                + "or null for a title the owner has not scored. Zero is a score and is not the same as null.");

        return EditAsync(kind, key, tmdbId, entry => entry with { Rating = rating });
    }

    /// <summary>Puts a title into one of the owner's lists, or takes it out.</summary>
    /// <remarks>
    /// Membership is stored on the TITLE and not on the list, so a list is a name and nothing else. The
    /// other arrangement -- ids of titles held on each list -- makes "which lists is this in?", the question
    /// every record page asks, a walk of every list the owner has.
    /// </remarks>
    public Task SetMembershipAsync(TitleKind kind, string key, int tmdbId, string listId, bool member)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(listId);

        if (member && !document.Lists.Any(list => string.Equals(list.Id, listId, StringComparison.Ordinal)))
            throw new ArgumentException(
                $"No list has the id '{listId}'. A title can only be added to a list that exists, or the "
                + "entry would carry a membership nothing on screen could ever show or undo.", nameof(listId));

        return EditAsync(kind, key, tmdbId, entry =>
        {
            var ids = entry.ListIds.Where(id => !string.Equals(id, listId, StringComparison.Ordinal));
            return entry with { Lists = member ? [.. ids, listId] : [.. ids] };
        });
    }

    /// <summary>
    /// Applies one change to one title, drops the entry if it now says nothing, and writes the document.
    /// </summary>
    /// <remarks>
    /// The TMDB id is recorded on every edit rather than only on the first, because the id a record carries
    /// can be corrected by the record store after an entry was saved -- and the fallback is worth nothing if
    /// it holds the id the catalog USED to think was right. 0 is written as 0: an unmatched record has no
    /// id, and pretending otherwise would hand the recovery walk a value it could match the wrong film on.
    /// </remarks>
    private async Task EditAsync(
        TitleKind kind, string key, int tmdbId, Func<TitlePreference, TitlePreference> edit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var map = Map(kind);
        TitlePreference? before = map.TryGetValue(key, out var found) ? found : null;
        var edited = edit(For(kind, key)) with { TmdbId = tmdbId };

        if (edited.IsEmpty) map.Remove(key);
        else map[key] = edited;

        try
        {
            await SaveAsync();
        }
        catch (PreferenceStorageException)
        {
            // PUT THE DOCUMENT BACK. The caller reverts what is on screen -- FavoriteButton un-presses
            // itself -- and a document that kept the change would make that revert a lie the moment
            // anything read the store again: a tile re-rendered by paging, the same title's record page,
            // or the next SUCCESSFUL write, which would persist the change the browser refused. The entry
            // is restored exactly as it was, including its absence.
            if (before is null) map.Remove(key);
            else map[key] = before;

            throw;
        }
    }

    /// <summary>
    /// Remembers the reader's chosen page size.
    /// </summary>
    /// <remarks>
    /// A refused write leaves the STORED size as the browser has it while the reader's current view keeps
    /// the size they just chose: the view shows what they asked for, and the page says it was not
    /// remembered.
    /// </remarks>
    public Task SetPageSizeAsync(int size)
    {
        var previous = document.PageSize;
        document.PageSize = size;

        return SaveOrUndoAsync(() => document.PageSize = previous);
    }

    /// <summary>Remembers the reader's chosen view of the games wall, as <see cref="SetPageSizeAsync"/> does a size.</summary>
    public Task SetGamesViewAsync(GameView view)
    {
        var previous = document.GamesView;
        document.GamesView = QueryState.ViewToken(view);

        return SaveOrUndoAsync(() => document.GamesView = previous);
    }

    /// <summary>
    /// Makes a list. The name is trimmed, may not be empty, and may not repeat one the owner already has.
    /// </summary>
    /// <remarks>
    /// <b>Duplicate names are refused rather than allowed and disambiguated.</b> Membership is shown by
    /// name on a record page, as chips and as "Add to ..." buttons, and two reading "Christmas" is a control
    /// a screen-reader reader cannot tell apart at all -- it hears the same name twice and has nothing to choose by (SC 4.1.2 Name,
    /// Role, Value asks for a name; it does not help if two controls share one). Case is ignored for the
    /// comparison and kept in what is stored: "christmas" is the same list as "Christmas", spelled his way.
    /// </remarks>
    public async Task<(ListEdit Result, TitleList? List)> CreateListAsync(string name)
    {
        var trimmed = (name ?? string.Empty).Trim();

        if (trimmed.Length == 0) return (ListEdit.EmptyName, null);
        if (Named(trimmed) is not null) return (ListEdit.DuplicateName, null);

        var list = new TitleList(NewId(), trimmed);
        document.Lists.Add(list);
        await SaveOrUndoAsync(() => document.Lists.Remove(list));

        return (ListEdit.Done, list);
    }

    /// <summary>Renames a list, under the same rules as making one.</summary>
    public async Task<ListEdit> RenameListAsync(string listId, string name)
    {
        var trimmed = (name ?? string.Empty).Trim();
        var index = document.Lists.FindIndex(l => string.Equals(l.Id, listId, StringComparison.Ordinal));

        if (index < 0) return ListEdit.NoSuchList;
        if (trimmed.Length == 0) return ListEdit.EmptyName;

        // Its own name is not a duplicate of itself: correcting the case of a list's name is a rename.
        if (Named(trimmed) is { } clash && !string.Equals(clash.Id, listId, StringComparison.Ordinal))
            return ListEdit.DuplicateName;

        var before = document.Lists[index];
        document.Lists[index] = before with { Name = trimmed };
        await SaveOrUndoAsync(() => document.Lists[index] = before);

        return ListEdit.Done;
    }

    /// <summary>
    /// Deletes a list AND every title's membership of it.
    /// </summary>
    /// <remarks>
    /// Both halves, in one write. Leaving the memberships behind would keep a dangling id on every title
    /// that was in it -- invisible, since nothing names that list any more, and resurrected the day an id
    /// was ever reused. Titles whose only saved state was that membership become empty and are dropped by
    /// the same rule that drops an unstarred title.
    /// </remarks>
    public async Task<ListEdit> DeleteListAsync(string listId)
    {
        var index = document.Lists.FindIndex(l => string.Equals(l.Id, listId, StringComparison.Ordinal));
        if (index < 0) return ListEdit.NoSuchList;

        var removed = document.Lists[index];
        document.Lists.RemoveAt(index);

        // What this edit touched, so a refused write can be put back exactly: the map, the key, and the
        // entry AS IT WAS. An entry that was dropped for being empty is restored by the same record.
        var touched = new List<(Dictionary<string, TitlePreference> Map, string Key, TitlePreference Before)>();

        foreach (var map in new[] { document.Films, document.Series, document.Episodes, document.Games })
        {
            foreach (var (key, entry) in map.ToList())
            {
                if (!entry.ListIds.Contains(listId, StringComparer.Ordinal)) continue;

                var kept = entry with
                {
                    Lists = [.. entry.ListIds.Where(id => !string.Equals(id, listId, StringComparison.Ordinal))],
                };

                touched.Add((map, key, entry));

                if (kept.IsEmpty) map.Remove(key);
                else map[key] = kept;
            }
        }

        await SaveOrUndoAsync(() =>
        {
            document.Lists.Insert(index, removed);

            foreach (var (map, key, before) in touched) map[key] = before;
        });

        return ListEdit.Done;
    }

    /// <summary>
    /// Re-files entries whose published key has MOVED, using the TMDB id saved beside it. Returns how many.
    /// </summary>
    /// <param name="known">Whether the catalog still carries this key.</param>
    /// <param name="keyOf">The key the catalog files this TMDB id under now, or null if it carries none or several.</param>
    /// <remarks>
    /// <para>
    /// <b>This is the method <c>RecordKey</c>'s remarks ask for, and without it a favorite rots.</b> A
    /// matched key is <c>{tmdbId}-{runtimeMinutes}</c>, so Apple re-encoding a file and the sheet's runtime
    /// moving one minute re-keys the record -- the match holds, the title is the same film on screen, and
    /// the entry saved under the old key belongs to nothing. Nothing on screen would say so: the star would
    /// simply be off, which reads as "I never starred this".
    /// </para>
    /// <para>
    /// <b>Only where the id identifies exactly ONE record.</b> The owner owns several cuts of some films and
    /// every cut carries the same TMDB id, so an id matching two records says nothing about which of them
    /// the entry meant -- and the wrong guess moves his rating of the theatrical cut onto the extended one.
    /// That ambiguity is what <paramref name="keyOf"/> returns null for; such an entry is left where it is,
    /// because a later edit to the sheet can still resolve it and a deletion cannot be undone.
    /// </para>
    /// <para>
    /// <b>Not wired to any production caller yet, and when it is, <paramref name="keyOf"/> must be fed from the
    /// PRE-HIDE, unfiltered record set and not from the published catalog, so that hidden records still count
    /// toward ambiguity.</b> Not "the stored id set": the store holds an id only where a record carries an
    /// override, and a hide-only entry need carry nothing but the flag, so reading ids from the store would
    /// leave exactly the hidden record out of the count and collapse the ambiguity all over again. Hiding a record removes it from the published
    /// files, so two cuts that both carry TMDB id 78 become, with one of them hidden, a single published record
    /// carrying that id: <paramref name="keyOf"/> then resolves unambiguously to the VISIBLE cut, and the
    /// hidden cut's rating, favorite and list memberships are moved onto its sibling, leaving the record that
    /// comes back on un-hiding with nothing attached. This is reasoning from how the published files are built,
    /// not a measured failure: no code path reaches this method outside its tests.
    /// </para>
    /// <para>
    /// An unmatched record has no id at all (0 is written for them), so its entry can never be recovered
    /// this way. That is the trade <c>RecordKey</c> records for the hash form: it re-keys on any edit to the
    /// title, runtime or directors, and a record in that state exists to be fixed.
    /// </para>
    /// </remarks>
    public async Task<int> RecoverMovedKeysAsync(
        Func<TitleKind, string, bool> known, Func<TitleKind, int, string?> keyOf)
    {
        ArgumentNullException.ThrowIfNull(known);
        ArgumentNullException.ThrowIfNull(keyOf);

        var moved = 0;

        // FILMS AND SERIES ONLY, AND EPISODES ARE EXCLUDED ON PURPOSE. Recovery re-points state whose
        // PUBLISHED KEY moved -- a film whose RecordKey changed, a series whose slug changed. An episode key
        // is a series slug and a slot: the slug half moves with its series and is recovered there, and the
        // slot half is TMDB's own numbering, which this app has no record of ever having renumbered. A
        // recovery pass over episodes would therefore have nothing to match on and could only guess.
        // GAMES ARE EXCLUDED FOR THE SAME SHAPE OF REASON: a game's key is its handle and it carries no TMDB
        // id at all, so a moved handle has nothing to be matched on.
        foreach (var kind in new[] { TitleKind.Film, TitleKind.Series })
        {
            var map = Map(kind);

            foreach (var (key, entry) in map.ToList())
            {
                if (known(kind, key) || entry.TmdbId <= 0) continue;
                if (keyOf(kind, entry.TmdbId) is not { } fresh) continue;
                if (string.Equals(fresh, key, StringComparison.Ordinal)) continue;

                // The destination can already hold an entry -- two keys of one id, one of which the
                // catalog now agrees with -- so the two are merged on the import's own rules rather than
                // one overwriting the other.
                map[fresh] = map.TryGetValue(fresh, out var there) ? Union(there, entry) : entry;
                map.Remove(key);
                moved++;
            }
        }

        if (moved > 0) await SaveAsync();

        return moved;
    }

    /// <summary>Both sides kept, on <see cref="ImportMode.Merge"/>'s rules: see there for why nulls lose.</summary>
    private static TitlePreference Union(TitlePreference here, TitlePreference other)
    {
        string[] ids = [.. here.ListIds.Concat(other.ListIds).Distinct(StringComparer.Ordinal)];

        return here with
        {
            TmdbId = here.TmdbId > 0 ? here.TmdbId : other.TmdbId,
            Favorite = here.Favorite || other.Favorite,
            Rating = here.Rating ?? other.Rating,
            Lists = ids.Length == 0 ? null : ids,
        };
    }

    /// <summary>The document exactly as it is stored, which is what the owner downloads.</summary>
    public string Export() => JsonSerializer.Serialize(document, Format);

    /// <summary>
    /// Reads a document the owner exported, from this build or another, and says what it did.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>A file from a NEWER build is refused and nothing is touched.</b> This build cannot know what a
    /// later shape means, and the failure mode of guessing is a favorite landing on the wrong title -- so
    /// the sentence on screen has to be "this file was written by a newer version of the site", which is
    /// something the owner can act on, and not a merge that half worked.
    /// </para>
    /// <para>
    /// <b>A score outside TMDB's scale is dropped; the entry is kept.</b> The alternative -- refusing the
    /// whole file over one bad field -- loses 1,500 good entries to one typo in a file someone hand-edited,
    /// and the count comes back in the report so the page can say how many were dropped rather than
    /// silently mangling them.
    /// </para>
    /// <para>
    /// <b>An import never changes this browser's page size, in either mode.</b> Every other member of the
    /// document describes the library, and is identical wherever the reader is; the page size is a property
    /// of the screen in front of him. A size chosen on a large monitor has no business on a phone, and a
    /// file written before the member existed carries none, so taking the file's value would silently
    /// reset a choice to "never chose". This agrees with <see cref="PreferenceDocument.PageSize"/>, where
    /// "a reader who wants to see more at a time wants that everywhere" means every wall in THIS browser,
    /// not every device. <see cref="Export"/> still writes the member, because the export is the stored
    /// document as it is; it is the reading that ignores it.
    /// </para>
    /// <para>
    /// <b>The games view is left alone in both modes too</b>, for the same reason.
    /// </para>
    /// </remarks>
    public async Task<ImportReport> ImportAsync(string json, ImportMode mode)
    {
        if (Inspect(json) is { Outcome: not ImportOutcome.Done } refused) return refused;

        var incoming = Parse(json)!;
        var dropped = Sanitise(incoming);

        // THE WHOLE DOCUMENT, SERIALIZED, BEFORE ANYTHING IS TOUCHED. Every other edit can be undone by
        // putting one entry back, but an import rewrites the document wholesale -- Replace swaps it and
        // Merge mutates every map and the list set in place -- so the only honest undo is the bytes the
        // browser already holds. A refused write would otherwise leave this build holding the FILE while
        // the browser held his library, and the next successful write would persist that swap: the one
        // edit on the site where a refusal could lose everything.
        var before = JsonSerializer.Serialize(document, Format);

        if (mode == ImportMode.Replace)
        {
            // Carried across the swap, so the file's size and view, or their absence, never reach this
            // browser. Merge needs nothing: it only ever writes into the maps and the list set.
            incoming.PageSize = document.PageSize;
            incoming.GamesView = document.GamesView;
            document = incoming;
            await SaveOrUndoAsync(() => document = Parse(before) ?? new PreferenceDocument());

            return new ImportReport(
                ImportOutcome.Done, incoming.Films.Count, incoming.Series.Count, incoming.Episodes.Count,
                incoming.Games.Count, incoming.Lists.Count, dropped);
        }

        var lists = MergeLists(incoming.Lists);
        var films = MergeTitles(document.Films, incoming.Films, lists);
        var series = MergeTitles(document.Series, incoming.Series, lists);
        var episodes = MergeTitles(document.Episodes, incoming.Episodes, lists);
        var games = MergeTitles(document.Games, incoming.Games, lists);
        KeepUnrecognized(incoming);

        await SaveOrUndoAsync(() => document = Parse(before) ?? new PreferenceDocument());

        return new ImportReport(ImportOutcome.Done, films, series, episodes, games, lists.Added, dropped);
    }

    /// <summary>
    /// What a file WOULD bring, without touching anything: the same refusals, and the counts as the file
    /// holds them.
    /// </summary>
    /// <remarks>
    /// <b>The lists page shows this before it offers to import at all.</b> Merging and replacing are both
    /// decisions the owner cannot take back, and he cannot take either one sensibly without knowing what
    /// is in the file he picked -- the empty export from the device he never uses looks exactly like the
    /// full one until something counts it. So Check this file runs this, the page says what it found, and
    /// only then are the two buttons there to press (SC 3.3.4 Error Prevention, the same reason deleting a
    /// list asks first).
    /// <para>
    /// The counts are the FILE's own and not what a merge would add, which is why the sentence the page
    /// writes from them says "holds" rather than "will add": what a merge adds depends on what is already
    /// here, and reporting a predicted delta that then differed would be worse than reporting nothing.
    /// <see cref="ImportReport.DroppedRatings"/> is counted here as well, so a file with scores this build
    /// would refuse can be named as such before he commits to it.
    /// </para>
    /// </remarks>
    public ImportReport Inspect(string json)
    {
        if (Parse(json) is not { } incoming) return new ImportReport(ImportOutcome.NotOurFile);

        if (incoming.Version > PreferenceDocument.CurrentVersion)
            return new ImportReport(ImportOutcome.NewerVersion);

        var dropped = Sanitise(incoming);

        return new ImportReport(
            ImportOutcome.Done, incoming.Films.Count, incoming.Series.Count, incoming.Episodes.Count,
            incoming.Games.Count, incoming.Lists.Count, dropped);
    }

    /// <summary>
    /// Drops the fields a hand-edited file can carry that this app would never write. Returns how many.
    /// </summary>
    /// <remarks>
    /// <b>Every map the document holds, because the file is hand-editable and the walk is the only thing
    /// standing between a typed number and the store.</b> A map left out of this walk keeps whatever the file
    /// said and reports nothing: an episode rated 99 would survive the import, be counted as imported, and
    /// then be rendered by a page that trusts the range. Adding another map means adding it here.
    /// </remarks>
    private static int Sanitise(PreferenceDocument incoming)
    {
        var dropped = 0;

        foreach (var map in new[] { incoming.Films, incoming.Series, incoming.Episodes, incoming.Games })
        {
            foreach (var (key, entry) in map.ToList())
            {
                var rating = entry.Rating is { } r and >= TitlePreference.MinRating and <= TitlePreference.MaxRating
                    ? entry.Rating
                    : null;

                if (rating != entry.Rating) dropped++;

                var cleaned = entry with { Rating = rating };

                if (cleaned.IsEmpty) map.Remove(key);
                else map[key] = cleaned;
            }
        }

        return dropped;
    }

    /// <summary>
    /// A merge's half of <see cref="PreferenceDocument.Unrecognized"/>: a member only the file has is taken
    /// whole, and where both sides hold an object under one name, the entries only the file has are added.
    /// </summary>
    /// <remarks>
    /// This build does not know what those members mean, so it cannot apply <see cref="ImportMode.Merge"/>'s
    /// rules inside an entry: where both sides hold the same one, the one already here stays.
    /// </remarks>
    private void KeepUnrecognized(PreferenceDocument incoming)
    {
        foreach (var (name, theirs) in incoming.Unrecognized ?? [])
        {
            var mine = document.Unrecognized ??= [];

            if (!mine.TryGetValue(name, out var here))
            {
                mine[name] = theirs;
                continue;
            }

            if (here.ValueKind != JsonValueKind.Object || theirs.ValueKind != JsonValueKind.Object) continue;

            // Entry by entry and never ToDictionary: a hand-edited file can name one entry twice, which would
            // throw here, after the merge has changed the document and before anything saves or undoes it. The
            // last of the two wins.
            var union = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var entry in theirs.EnumerateObject()) union[entry.Name] = entry.Value;
            foreach (var entry in here.EnumerateObject()) union[entry.Name] = entry.Value;

            mine[name] = JsonSerializer.SerializeToElement(union, Format);
        }
    }

    private TitleList? Named(string name) =>
        document.Lists.FirstOrDefault(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// An id for a new list: short, opaque and checked against the ones in hand.
    /// </summary>
    /// <remarks>
    /// Eight hex characters, as <c>RecordKey</c> uses for an unmatched film and for the same reason -- it is
    /// short enough to read in an exported file. The uniqueness check is not ceremony: these are generated
    /// on one device and MERGED with ids generated on another, so the collision this guards against is two
    /// browsers independently minting the same id, not one browser doing it twice.
    /// </remarks>
    /// <summary>
    /// Brings the file's lists in, and says which incoming id means which list HERE.
    /// </summary>
    /// <remarks>
    /// <b>The same list made twice on two devices is one list, matched by NAME.</b> Its ids differ -- they
    /// were minted independently -- so matching by id alone would leave the owner with two "Christmas"
    /// chips on every record page, which is the duplicate name <c>CreateListAsync</c> refuses outright.
    /// The local id wins and the incoming memberships are remapped onto it, so the titles from both devices
    /// end up in the one list he thinks of as his.
    /// </remarks>
    private ListMerge MergeLists(IEnumerable<TitleList> incoming)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var added = 0;

        foreach (var list in incoming)
        {
            var name = (list.Name ?? string.Empty).Trim();
            if (name.Length == 0 || string.IsNullOrWhiteSpace(list.Id)) continue;

            if (Named(name) is { } mine)
            {
                map[list.Id] = mine.Id;
                continue;
            }

            // Its own id is kept where nothing here uses it, so a second import of the same file is a no-op
            // rather than a third copy of every list.
            var id = document.Lists.Any(l => string.Equals(l.Id, list.Id, StringComparison.Ordinal))
                ? NewId()
                : list.Id;

            document.Lists.Add(new TitleList(id, name));
            map[list.Id] = id;
            added++;
        }

        return new ListMerge(map, added);
    }

    private readonly record struct ListMerge(Dictionary<string, string> Ids, int Added)
    {
        /// <summary>The incoming id, translated to the one this browser uses, or null where the list was skipped.</summary>
        public string? Mine(string incoming) => Ids.TryGetValue(incoming, out var mine) ? mine : null;
    }

    /// <summary>Merges one key space, and returns how many titles the file touched.</summary>
    private static int MergeTitles(
        Dictionary<string, TitlePreference> mine, Dictionary<string, TitlePreference> theirs, ListMerge lists)
    {
        foreach (var (key, incoming) in theirs)
        {
            var here = mine.TryGetValue(key, out var found) ? found : new TitlePreference();

            // OfType rather than Where(id => id is not null): the Where leaves the element type nullable and
            // the compiler is right to refuse it. A list the merge skipped (no name, no id) maps to null,
            // and a membership of it is dropped with it rather than kept as an id nothing names.
            var ids = incoming.ListIds
                .Select(lists.Mine)
                .OfType<string>()
                .Concat(here.ListIds)
                .Distinct(StringComparer.Ordinal)
                .ToArray();

            mine[key] = here with
            {
                // The id the FILE carries, where it has one: see EditAsync on why a corrected id must win.
                TmdbId = incoming.TmdbId > 0 ? incoming.TmdbId : here.TmdbId,
                Favorite = here.Favorite || incoming.Favorite,
                Rating = incoming.Rating ?? here.Rating,
                Lists = ids.Length == 0 ? null : ids,
            };
        }

        return theirs.Count;
    }

    private string NewId()
    {
        string id;
        do
        {
            id = Guid.NewGuid().ToString("n")[..8];
        }
        while (document.Lists.Any(l => string.Equals(l.Id, id, StringComparison.Ordinal)));

        return id;
    }

    private Task SaveAsync() => storage.WriteAsync(JsonSerializer.Serialize(document, Format));

    /// <summary>
    /// Saves, and on a refusal puts the document back the way the browser has it before rethrowing.
    /// </summary>
    /// <remarks>
    /// <b>Every edit goes through this, and the reason is the lie a kept change becomes.</b> The caller
    /// reverts what is on screen -- the page un-ticks the box, the row goes back -- and a document that
    /// kept the change would make that revert false the moment anything read the store again: another
    /// page, a re-render, or the next SUCCESSFUL write, which would persist the very change the browser
    /// refused. <c>EditAsync</c> argues the same thing for a title's entry and did it by hand first; the
    /// three list edits had no rollback at all until a page test noticed a list still on screen after a
    /// refused save.
    /// <para>
    /// The undo is passed in rather than computed here because only the caller knows what it changed, and
    /// "put it back" is not the same as "remove it": a rename has to restore a name, a delete has to
    /// restore a list AND every membership of it, at the index it came from.
    /// </para>
    /// </remarks>
    private async Task SaveOrUndoAsync(Action undo)
    {
        try
        {
            await SaveAsync();
        }
        catch (PreferenceStorageException)
        {
            undo();
            throw;
        }
    }

    private static PreferenceDocument? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;

        try
        {
            return JsonSerializer.Deserialize<PreferenceDocument>(json, Format);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
