using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MovieLibrary.Core.Store;

/// <summary>Parses and validates <c>record-store.json</c>. Every rejection names the file, the entry and the fix.</summary>
/// <remarks>
/// <para><b>Comments and trailing commas are allowed.</b> This file is hand-edited by its owner, by design --
/// that is the whole point of Phase 1 shipping before the editor -- so the two things that make hand-editing
/// JSON bearable are on. Nothing else is relaxed: an unknown property is still an error, because a typed key
/// is a correction that would otherwise be dropped in silence.</para>
/// <para><b>Validation is not optional politeness.</b> Each rule below exists because the alternative is a
/// published catalog that is quietly wrong: a store entry that binds to nothing, two entries fighting over
/// one row, an expanded row whose records all claim the bundle's runtime.</para>
/// <para><b>A BLANK EXTRA KEY IS REFUSED AND A BLANK EXTRA VALUE IS NOT, and the asymmetry is the decision
/// rather than an omission.</b> A key with no name can never appear on a page, so without the refusal the
/// owner has typed a field that cannot exist and hears nothing about it; a film record, a series record and
/// an episode correction are each refused for one. A blank VALUE is a pair that says nothing, and
/// <c>ExtraFields</c> drops it where a page lists the map, which is the DESIGNED answer -- which is why
/// <c>"Tape": ""</c> and <c>"Disc": ""</c> are ordinary shapes in the fixtures. Refusing it here would
/// reject the owner's whole store over one empty cell and would make two policies out of one condition.
/// Do not complete the symmetry.</para>
/// </remarks>
public static class RecordStoreReader
{
    /// <summary>The default path, relative to the repository root, where the build looks for the store.</summary>
    public const string DefaultFileName = "record-store.json";

    /// <summary>Characters in an identity key: <c>Convert.ToHexStringLower(SHA1.HashData(...))</c>.</summary>
    private const int KeyLength = 40;

    /// <summary>
    /// The fields an episode correction can overwrite, and so the only names
    /// <see cref="EpisodeTmdb.GaveNothing"/> may hold. The rules that pair a name with its value spell their
    /// own names beside those values; this list is what a name in "gaveNothing" is tested against AND what the
    /// refusal prints as the spellings to use, so those two can never disagree about which names are valid.
    /// </summary>
    private static readonly string[] EpisodeFields = ["title", "air", "runtime", "overview"];

    /// <summary>
    /// A worked example of every member, at the repository root and TRACKED. Named in the parse failure
    /// because nothing else points a hand-editor at the format: Phase 1 ships no README and no seed path
    /// (<see cref="Write"/> exists, but only a test calls it).
    /// </summary>
    /// <remarks>
    /// <b>It replaced the design spec's path, which is not in the repository.</b> The spec lives under
    /// <c>docs/</c>, which is gitignored, so on any clone -- the owner's own, if he re-clones -- that path
    /// named a document that is not there, which is worse than naming nothing. This file is committed.
    /// <para>
    /// Nothing LOADS it: the build reads <see cref="DefaultFileName"/> by that exact name, so an example
    /// carrying invented ids cannot reach a catalog. <c>RepositoryFileTests</c> parses it through this
    /// reader, so it cannot drift away from what the reader accepts.
    /// </para>
    /// </remarks>
    public const string ExampleFileName = "record-store.example.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        // Without this, `required` only demands that a property is PRESENT, and a JSON null walks through.
        RespectNullableAnnotations = true,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { WriteEpisodesOnlyWhenPopulated } },
    };

    /// <summary>
    /// <c>WhenWritingNull</c> ignores nulls and not empty collections, so without this every series entry the
    /// editor saves would carry <c>"episodes": []</c>. The store is sparse by house rule (<c>Hidden</c> is written
    /// only when true), and an empty list says nothing the absent key does not: the reader gives <c>[]</c> either way.
    /// </summary>
    private static void WriteEpisodesOnlyWhenPopulated(JsonTypeInfo info)
    {
        if (info.Type != typeof(SeriesEntry)) return;

        foreach (var property in info.Properties)
            if (property.PropertyType == typeof(IReadOnlyList<EpisodeOverride>))
                property.ShouldSerialize = (_, value) => value is IReadOnlyList<EpisodeOverride> { Count: > 0 };
    }

    /// <summary>The store at <paramref name="path"/>, or <see cref="RecordStore.Empty"/> when there is no file there.</summary>
    public static async Task<RecordStore> ReadFileAsync(string path, CancellationToken ct)
    {
        // File.Exists is false for a folder, so without this a --store that names a folder would read as "no
        // store" and every correction in the owner's file would be dropped without a word.
        if (Directory.Exists(path))
            throw new RecordStoreException(
                $"'{path}' is a folder, not a file. Point the record store at the JSON file itself, " +
                $"for example '{Path.Combine(path, DefaultFileName)}'.");

        if (!File.Exists(path)) return RecordStore.Empty;

        string json;
        try
        {
            json = await File.ReadAllTextAsync(path, ct);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file or the environment, and the owner can act on it -- unlike the fault Read's catch-all reports.
            throw new RecordStoreException(
                $"'{path}' exists but could not be opened: {ex.GetType().Name}: {ex.Message} Check that no other " +
                "program (an editor, a sync client, antivirus) has it locked, that this account may read it, " +
                "and that the path names a file.", ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new RecordStoreException(
                $"Unexpected internal error while opening '{path}' as a record store: " +
                $"{ex.GetType().Name}: {ex.Message} This is a fault in the reader, not in the file's contents, " +
                "and editing the file will not fix it.", ex);
        }

        return Read(json, path);
    }

    /// <param name="whatItIs">The file's path, or any name the owner would recognize. Appears in every message.</param>
    public static RecordStore Read(string json, string whatItIs)
    {
        try
        {
            return ReadCore(json, whatItIs);
        }
        catch (RecordStoreException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // The safety net: whatever happens in here, nothing raw escapes and the run stops with the file named.
            // Every rejection the owner can act on is a RecordStoreException thrown above, so reaching this line
            // means the READER failed, not the file. Say so, or a CI log sends someone hunting through the JSON.
            throw new RecordStoreException(
                $"Unexpected internal error while reading '{whatItIs}' as a record store: " +
                $"{ex.GetType().Name}: {ex.Message} This is a fault in the reader, not in the file's contents, " +
                "and editing the file will not fix it.", ex);
        }
    }

    private static RecordStore ReadCore(string json, string whatItIs)
    {
        RecordStore? store;
        try
        {
            store = JsonSerializer.Deserialize<RecordStore>(json, Options);
        }
        catch (JsonException ex)
        {
            // System.Text.Json's own wording is precise and assumes you know the shape. Nothing else in Phase 1
            // writes that shape down where a hand-editor meets it: there is no README and no seed path (Write
            // exists but only a test calls it), so this is where the shape gets named. The member list stands
            // on its own without any external file, and ExampleFileName is one that is actually committed.
            throw new RecordStoreException(
                $"'{whatItIs}' could not be read as a record store: {ex.Message} The file is " +
                $"{{ \"version\": {RecordStore.CurrentVersion.ToString(CultureInfo.InvariantCulture)}, " +
                "\"films\": [...], \"series\": [...] }; a movie entry takes \"identityKey\", " +
                "\"sheet\", \"note\" and \"records\", a series entry the same with one \"record\" and an optional " +
                "\"episodes\" list of per-slot corrections; a record " +
                "takes \"tmdbId\" or \"candidates\" but never both, plus \"runtime\", \"titles\", " +
                "\"year\", \"directors\", \"appleGenre\", \"purchaseInfo\", \"franchise\", \"extra\", \"hidden\" and " +
                "\"publishedKey\" (which the editor writes and a hand-editor leaves out), all " +
                "optional; and \"sheet\" takes " +
                "\"title\", \"runtime\" and \"directors\". Every name is camelCase, comments and trailing " +
                "commas are allowed, and a worked example of all of it is " +
                $"{ExampleFileName} at the root of this repository. " +
                "Run --print-keys for a row's \"identityKey\".", ex);
        }

        if (store is null)
            throw new RecordStoreException($"'{whatItIs}' could not be read as a record store: the body was JSON null.");

        // A RANGE, and not an equality. Version 2 added RecordOverride.PublishedKey, version 3 Hidden,
        // version 4 SeriesEntry.Episodes, version 5 EpisodeTmdb.GaveNothing and version 6
        // RecordOverride.Franchise, and nothing else, so an older
        // file is a current one with those members omitted everywhere -- which each member's own contract
        // already allows (a missing "episodes" array is [], an absent "gaveNothing" is absent). Rejecting it would mean hand-migrating a file whose content needs no change.
        // The range is still CLOSED at the top, but this check is not the first thing a newer file meets. The
        // deserialization above runs with UnmappedMemberHandling.Disallow, so a file carrying any member this
        // build does not know is refused there, with the message that describes the shape of the file, and never
        // reaches this line. A higher version number gets this far only on a file whose every member this build
        // knows, and that file is refused on the number alone. The cost is real: this build turns away a file it
        // could otherwise have read.
        if (store.Version < RecordStore.OldestReadableVersion || store.Version > RecordStore.CurrentVersion)
            throw new RecordStoreException(
                $"'{whatItIs}' declares version {store.Version.ToString(CultureInfo.InvariantCulture)}, and this " +
                $"build reads versions {RecordStore.OldestReadableVersion.ToString(CultureInfo.InvariantCulture)} " +
                $"to {RecordStore.CurrentVersion.ToString(CultureInfo.InvariantCulture)}. " +
                $"A missing version reads as 0. Set \"version\": {RecordStore.CurrentVersion.ToString(CultureInfo.InvariantCulture)}.");

        // UPGRADED ON READ, so one number is true of every store past this point. Everything downstream --
        // StoreDraft.From, which refuses any other version, and the writer, which round-trips what it is given --
        // then sees CurrentVersion and nothing has to care which file it came from. The upgrade is the version
        // number alone; no entry is touched.
        store = store with { Version = RecordStore.CurrentVersion };

        Validate(store, whatItIs);
        return store;
    }

    /// <summary>The store as JSON, in the same shape <see cref="Read"/> accepts. Used to seed and to rewrite the file.</summary>
    public static string Write(RecordStore store) => JsonSerializer.Serialize(store, Options);

    private static void Validate(RecordStore store, string file)
    {
        RejectNullEntries(store.Films, file, "movie");
        RejectNullEntries(store.Series, file, "series");

        RejectDuplicateKeys(store.Films.Select(f => (f.IdentityKey, Name(f.Sheet, f.IdentityKey))), file, "movie");
        RejectDuplicateKeys(store.Series.Select(s => (s.IdentityKey, Name(s.Sheet, s.IdentityKey))), file, "series");

        foreach (var entry in store.Films)
        {
            var where = $"In '{file}', movie entry {Name(entry.Sheet, entry.IdentityKey)}";
            RequireKey(entry.IdentityKey, where);

            if (entry.Records.Count == 0)
                throw new RecordStoreException(
                    $"{where} has no records. An entry must carry at least one record, " +
                    "or it says nothing; delete the entry instead.");

            for (var i = 0; i < entry.Records.Count; i++)
            {
                var position = (i + 1).ToString(CultureInfo.InvariantCulture);
                if (entry.Records[i] is null)
                    throw new RecordStoreException(
                        $"{where}, record {position} is null. Remove it, or write the record's fields.");

                RequireUsableRecord(entry.Records[i], $"{where}, record {position}");
            }

            // An expanded row cannot share one Apple runtime: the key is {id}-{runtime}, and a record carrying
            // the bundle's length would publish a false runtime on its card.
            if (entry.Records.Count > 1)
            {
                if (entry.Records.Any(r => r.Runtime is null))
                    throw new RecordStoreException(
                        $"{where} expands into {entry.Records.Count.ToString(CultureInfo.InvariantCulture)} records, " +
                        "so every one of them needs its own \"runtime\" in minutes. " +
                        "The sheet has one runtime for the whole Apple entry and it is not any movie's.");

                // A field-only record has nothing to look up: the pipeline searches TMDB from the SHEET row, and
                // an expanded row's sheet title and bundle runtime describe none of its films. Four such records
                // would run the same hopeless search four times.
                if (entry.Records.Any(r => r.TmdbId is null && r.Candidates is null))
                    throw new RecordStoreException(
                        $"{where} expands into several records, so each one needs a \"tmdbId\" or a " +
                        "\"candidates\" list. There is nothing to search for: the sheet has one title and one " +
                        "runtime for the whole Apple entry, and they describe none of the movies in it.");

                // RecordKey.ForFilm is {tmdbId}-{runtime} for a matched record and reads `position` only for an
                // UNMATCHED one, so two matched records agreeing on both fields publish one key: the reconciler
                // drops one and the entry quietly publishes fewer records than it lists. Filling in a four-film
                // bundle by copying the first record and editing it is exactly how that slip happens. A record
                // offering candidates is not checked, because it publishes unmatched and position parts those.
                var repeated = entry.Records
                    .Where(r => r.TmdbId is not null)
                    .GroupBy(r => (r.TmdbId, r.Runtime))
                    .FirstOrDefault(g => g.Count() > 1);

                if (repeated is not null)
                    throw new RecordStoreException(
                        $"{where} has {repeated.Count().ToString(CultureInfo.InvariantCulture)} records with the " +
                        $"same \"tmdbId\" ({repeated.Key.TmdbId?.ToString(CultureInfo.InvariantCulture)}) and " +
                        $"\"runtime\" ({repeated.Key.Runtime?.ToString(CultureInfo.InvariantCulture)}). A matched " +
                        "record's published key is its id and its runtime and nothing else, so those records would " +
                        "publish ONE key, the catalog would keep one of them, and the entry would publish fewer " +
                        "movies than it lists. Give each record the id and the runtime of the movie it is, or delete " +
                        "the copy.");
            }
        }

        foreach (var entry in store.Series)
        {
            var where = $"In '{file}', series entry {Name(entry.Sheet, entry.IdentityKey)}";
            RequireKey(entry.IdentityKey, where);

            // An entry is usable when its record overrides something OR it carries an episode correction. The
            // owner's commonest use of "episodes" is a series that matched fine and has one episode in the wrong
            // slot, which needs no record override at all: demanding one would make him invent a dummy.
            // RequireUsableRecord still runs on a record that says something, so its other rules apply.
            if (entry.Episodes.Count == 0 || !SaysNothing(entry.Record))
                RequireUsableRecord(entry.Record, where, "series");

            var filmOnly = new (string Name, object? Value)[]
            {
                ("runtime", entry.Record.Runtime), ("year", entry.Record.Year),
                ("directors", entry.Record.Directors), ("purchaseInfo", entry.Record.PurchaseInfo),
                ("appleGenre", entry.Record.AppleGenre),
                ("franchise", string.IsNullOrWhiteSpace(entry.Record.Franchise) ? null : entry.Record.Franchise),
            }.Where(f => f.Value is not null).Select(f => f.Name).ToList();

            if (filmOnly.Count > 0)
                throw new RecordStoreException(
                    $"{where} sets {string.Join(", ", filmOnly)}, which a series record has no field for " +
                    "(runtime and year are per-episode, a series has no directors or purchase info of its own, and its " +
                    "genre is read from its own rows on the Shows tab, so an entry's \"appleGenre\" would have nothing " +
                    "to apply to; a series publishes no franchise; each would be dropped without a word). " +
                    "Remove them, or move this entry to \"films\" if it is a movie.");

            RejectNullEntries(entry.Episodes, file, "episode override");

            var slots = new HashSet<(int Season, int Episode)>();
            var rows = new HashSet<string>(StringComparer.Ordinal);

            foreach (var episode in entry.Episodes)
            {
                var which = $"{where}, episode override " +
                    $"s{episode.Season.ToString(CultureInfo.InvariantCulture)}" +
                    $"e{episode.Episode.ToString(CultureInfo.InvariantCulture)}";

                if (episode.Season < 1)
                    throw new RecordStoreException(
                        $"{which} targets season {episode.Season.ToString(CultureInfo.InvariantCulture)}. " +
                        "Either \"season\" is 0 or the key is missing, which reads as 0 -- and season 0 is not " +
                        "a season: it is the bucket the build puts rows it could not place into, which is not " +
                        "addressable as a season because its numbers are assigned in name order and renumber " +
                        "whenever any row is placed. Name the real season this episode belongs to.");

                if (episode.Episode < 1)
                    throw new RecordStoreException(
                        $"{which} targets episode {episode.Episode.ToString(CultureInfo.InvariantCulture)}, " +
                        "and TMDB numbers episodes from 1.");

                if (!slots.Add((episode.Season, episode.Episode)))
                    throw new RecordStoreException(
                        $"{which} is the second override for that slot. One slot, one correction: two would " +
                        "disagree and nothing here could choose between them.");

                if (episode.Row is not null && episode.Row.Trim().Length == 0)
                    throw new RecordStoreException(
                        $"{which} has an empty row name. Omit \"row\" to mean \"owned, with no sheet row to " +
                        "spend\", or name the row this placement consumes.");

                // An Owned: false override never reads its row (the pipeline unclaims the slot and ignores it), so
                // it must not take part in the uniqueness rule either: "move Beta from e2 to e5" is naturally
                // written as a disown of e2 naming Beta plus a placement of e5 naming Beta, and refusing that
                // for claiming one purchase twice describes a conflict that does not exist.
                if (episode.Owned != false && episode.Row is { } row && !rows.Add(row))
                    throw new RecordStoreException(
                        $"{which} claims the row \"{row}\", which another override in this series already " +
                        "claims. One purchase cannot be two episodes.");

                // THE SAME REFUSAL A FILM OR A SERIES RECORD GETS in RequireUsableRecord, in the same
                // words, because a key with no name is unusable wherever it is written: the site would
                // show the name, and there is none. Until this rule existed the owner got no word at all
                // that he had typed a field which can never appear. The VALUE is deliberately not checked
                // here or there; the remark on this class says why, and it is not an omission to fix.
                if (episode.Extra is { } extra && extra.Keys.Any(string.IsNullOrWhiteSpace))
                    throw new RecordStoreException(
                        $"{which} has an \"extra\" key that is blank. Every extra field needs a name a " +
                        "human can read, because the name is what the site would show.");

                // THE SAME REFUSAL A FILM OR A SERIES RECORD GETS in RequireUsableRecord, in the same words,
                // and the episode path did not inherit it until 2026-12-22. It is the one owner-visible
                // validation the record path had and this one did not: "runtime": -47 loaded without a word
                // and Overwritten published it, so the episode page rendered a negative runtime -- or, at 0,
                // dropped the fact entirely, because the byline tests `Rt is { } r && r > 0`. UNLIKE the
                // extra-key rule above, whose value half is deliberately unchecked, a runtime is a NUMBER with
                // one legal shape, so there is no judgement here for the owner to be making. The baseline in
                // the "tmdb" block is deliberately NOT checked the same way: that records what TMDB said, and
                // TMDB really does answer 0 for an episode that has not aired.
                if (episode.Runtime is { } minutes and <= 0)
                    throw new RecordStoreException(
                        $"{which} has \"runtime\": {minutes.ToString(CultureInfo.InvariantCulture)}. " +
                        "A runtime is in whole minutes and is positive.");

                var overwritten = new (string Name, object? Value)[]
                {
                    ("title", episode.Title), ("air", episode.Air),
                    ("runtime", episode.Runtime), ("overview", episode.Overview),
                }.Where(f => f.Value is not null).Select(f => f.Name).ToList();

                if (overwritten.Count > 0 && episode.Tmdb is null)
                    throw new RecordStoreException(
                        $"{which} overwrites {string.Join(", ", overwritten)} with no \"tmdb\" block " +
                        "recording what TMDB said when it was written. Without that the build cannot tell " +
                        "you when TMDB has moved on, and a hand-typed value goes stale with nothing to " +
                        "notice. Add a \"tmdb\" block holding the value TMDB gave for each field you " +
                        "overwrote, and naming in \"gaveNothing\" each field TMDB gave no value for. The " +
                        "editor's episode screen writes this block itself.");

                // A LIST OF NAMES IS A NEW WAY TO BE WRONG, so each way is refused here rather than read as a
                // claim about no field at all. These run before the rules below because they say which line is
                // wrong: a misspelled name would otherwise be reported as a field with no evidence, which
                // names the block and not the name that is actually at fault.
                if (episode.Tmdb is { GaveNothing: { } gaveNothing } evidence)
                {
                    // THE SAME REFUSAL AN EMPTY "candidates" LIST GETS, on the same reasoning: a member that is
                    // present and says nothing is one its writer meant to say something with.
                    if (gaveNothing.Length == 0)
                        throw new RecordStoreException(
                            $"{which} has an empty \"gaveNothing\" list. Name the field or fields TMDB gave no " +
                            "value for, or omit the member altogether.");

                    var unknown = gaveNothing.Where(n => !EpisodeFields.Contains(n, StringComparer.Ordinal)).ToList();
                    if (unknown.Count > 0)
                        throw new RecordStoreException(
                            $"{which} lists \"{unknown[0]}\" in \"gaveNothing\", which is not one of the fields " +
                            $"a \"tmdb\" block records: {string.Join(", ", EpisodeFields)}. Correct the spelling " +
                            "or remove the name. A name nothing recognizes records nothing, so the field it was " +
                            "meant for would be refused for having no evidence, and that message names the block " +
                            "rather than the one word that is wrong.");

                    var both = new (string Name, bool Evidenced)[]
                    {
                        ("title", evidence.Title is not null),
                        ("air", evidence.Air is not null),
                        ("runtime", evidence.Runtime is not null),
                        ("overview", evidence.Overview is not null),
                    }.Where(f => f.Evidenced && evidence.GaveNothingFor(f.Name)).Select(f => f.Name).ToList();

                    if (both.Count > 0)
                        throw new RecordStoreException(
                            $"{which} records a TMDB value for {string.Join(", ", both)} and also lists " +
                            (both.Count == 1 ? "it" : "them") + " in \"gaveNothing\". They say opposite things " +
                            "about the same field -- a value is what TMDB answered, a listing is TMDB answering " +
                            "with nothing -- and nothing here could choose between them. Keep whichever is true.");
                }

                // An evidence block with no evidence in it cannot be what the rule above is for. The evidence is
                // PER FIELD, and that is decided: the staleness alarm compares each overwritten field with
                // TMDB's value for that same field, and a field with nothing recorded has nothing to compare, so
                // it would either never match or never be checked. Evidence for a field that is NOT overwritten
                // is harmless and allowed. A block that lists a field in "gaveNothing" is NOT empty: that
                // listing is the one fact the block exists to carry for a field TMDB had no value for.
                if (episode.Tmdb is { Title: null, Air: null, Runtime: null, Overview: null, GaveNothing: null or [] })
                    throw new RecordStoreException(
                        $"{which} has a \"tmdb\" block with nothing in it. The block records what TMDB said " +
                        "when an overwrite was written, so give it the value or values that were replaced, " +
                        "list in \"gaveNothing\" the fields TMDB had no value for, or " +
                        "omit it when nothing is overwritten.");

                // EVIDENCED OR RECORDED AS NONE, and the second is as good as the first: a field listed in
                // "gaveNothing" carries what TMDB answered for it, which was nothing. The message below is for
                // a field that is genuinely neither.
                var unevidenced = new (string Name, bool Overwritten, bool Evidenced, bool RecordedAsNone)[]
                {
                    ("title", episode.Title is not null, episode.Tmdb?.Title is not null, RecordedAsNone("title")),
                    ("air", episode.Air is not null, episode.Tmdb?.Air is not null, RecordedAsNone("air")),
                    ("runtime", episode.Runtime is not null, episode.Tmdb?.Runtime is not null, RecordedAsNone("runtime")),
                    ("overview", episode.Overview is not null, episode.Tmdb?.Overview is not null, RecordedAsNone("overview")),
                }.Where(f => f.Overwritten && !f.Evidenced && !f.RecordedAsNone).Select(f => f.Name).ToList();

                if (unevidenced.Count > 0)
                    throw new RecordStoreException(
                        $"{which} overwrites {string.Join(", ", unevidenced)} but its \"tmdb\" block records " +
                        "nothing for " + (unevidenced.Count == 1 ? "it" : "them") + ". The block must say, for " +
                        "EACH field overwritten, either the value TMDB gave or that TMDB gave none, the second " +
                        "by naming the field in \"gaveNothing\". Otherwise the build cannot tell when an " +
                        "overwrite goes stale.");

                bool RecordedAsNone(string field) => episode.Tmdb?.GaveNothingFor(field) == true;
            }
        }
    }

    /// <summary>
    /// Whether the record corrects nothing. A trimmed-empty franchise counts as absent, so it is set aside before
    /// the comparison with the empty record.
    /// </summary>
    private static bool SaysNothing(RecordOverride record)
        => (string.IsNullOrWhiteSpace(record.Franchise) ? record with { Franchise = null } : record)
            == new RecordOverride();

    private static void RequireUsableRecord(RecordOverride record, string where, string kind = "film")
    {
        if (SaysNothing(record))
            throw new RecordStoreException(
                $"{where} overrides nothing" + (kind == "series" ? " and carries no episode corrections" : "") +
                ". An entry which corrects nothing should be deleted; " +
                "otherwise give it a \"tmdbId\", \"candidates\" or another field" +
                (kind == "series" ? ", or an \"episodes\" correction (with \"record\": {})." : "."));

        if (record.TmdbId is not null && record.Candidates is not null)
            throw new RecordStoreException(
                $"{where} sets both \"tmdbId\" and \"candidates\". They mean opposite things: an id is a decision, " +
                "candidates are the absence of one. Keep whichever is true.");

        if (record.TmdbId is { } id and <= 0)
            throw new RecordStoreException(
                $"{where} has \"tmdbId\": {id.ToString(CultureInfo.InvariantCulture)}. A TMDB id is positive; " +
                "to say \"no match\", leave the record's id out altogether.");

        if (record.Candidates is { } candidates)
        {
            if (candidates.Length == 0)
                throw new RecordStoreException(
                    $"{where} has an empty \"candidates\" list. Give at least one candidate id, or remove the property.");

            if (candidates.Any(c => c <= 0))
                throw new RecordStoreException($"{where} has a candidate id that is not positive.");

            var repeated = candidates.GroupBy(c => c).FirstOrDefault(g => g.Count() > 1);
            if (repeated is not null)
                throw new RecordStoreException(
                    $"{where} lists candidate {repeated.Key.ToString(CultureInfo.InvariantCulture)} twice.");
        }

        if (record.Runtime is { } runtime and <= 0)
            throw new RecordStoreException(
                $"{where} has \"runtime\": {runtime.ToString(CultureInfo.InvariantCulture)}. " +
                "A runtime is in whole minutes and is positive.");

        if (record.Year is { } year and (< 1870 or > 2200))
            throw new RecordStoreException(
                $"{where} has \"year\": {year.ToString(CultureInfo.InvariantCulture)}, which is not a release year. " +
                "Cinema starts in the 1870s.");

        if (record.Extra is { } extra && extra.Keys.Any(string.IsNullOrWhiteSpace))
            throw new RecordStoreException(
                $"{where} has an \"extra\" key that is blank. Every extra field needs a name a human can read, " +
                "because the name is what the site would show.");
    }

    private static void RequireKey(string key, string where)
    {
        if (key.Length == KeyLength && key.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f')) return;

        throw new RecordStoreException(
            $"{where} has an \"identityKey\" that is not one: '{key}'. An identity key is " +
            $"{KeyLength.ToString(CultureInfo.InvariantCulture)} lower-case hex characters, as " +
            "IdentityKey.ForFilm and IdentityKey.ForSeries produce. A key of any other shape can never bind " +
            "to a row, so the entry would be silently ignored.");
    }

    private static void RejectNullEntries<T>(IReadOnlyList<T> entries, string file, string kind)
    {
        for (var i = 0; i < entries.Count; i++)
            if (entries[i] is null)
                throw new RecordStoreException(
                    $"In '{file}', {kind} entry {(i + 1).ToString(CultureInfo.InvariantCulture)} is null. " +
                    "Remove it, or write the entry.");
    }

    private static void RejectDuplicateKeys(IEnumerable<(string Key, string Name)> entries, string file, string kind)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (key, name) in entries)
        {
            if (seen.TryGetValue(key, out var first))
                throw new RecordStoreException(
                    $"In '{file}', two {kind} entries carry the same identity key: {first} and {name}. " +
                    "One row cannot have two sets of corrections; merge them into one entry, whose " +
                    "\"records\" list may hold several records.");

            seen[key] = name;
        }
    }

    /// <summary>
    /// The entry as a human knows it: its sheet title AND its key. The title alone cannot tell a remake pair
    /// apart, and the key alone is not something a person recognizes.
    /// </summary>
    private static string Name(SheetEcho sheet, string key)
        => string.IsNullOrWhiteSpace(sheet.Title) ? $"'{key}'" : $"'{sheet.Title}' (key {key})";
}
