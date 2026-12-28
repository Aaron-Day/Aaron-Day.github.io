using System.Globalization;
using MovieLibrary.Core.Games;
using MovieLibrary.Core.Models;

namespace MovieLibrary.Web.Editor.Store;

/// <summary>Which control a field is typed into, and nothing more.</summary>
/// <remarks>
/// <b>No shape member and no override state.</b> <see cref="FieldDraft"/> next door carries
/// <c>FieldShape</c> because a correction to a published record has three states -- unset, set to empty, set
/// to a value -- and the store's own types allow three only for the string ones. A game is AUTHORED and has
/// no upstream value to correct, so a populated field is a value and an empty one is absence. That is the
/// whole state model, and it is why nothing here grows a sentence saying which of three a field is in.
/// </remarks>
public enum GameInput
{
    /// <summary>A single-line text box.</summary>
    Line,

    /// <summary>A single-line text box whose keyboard offers digits.</summary>
    Whole,

    /// <summary>A single-line text box whose keyboard offers digits AND a decimal separator.</summary>
    Fraction,

    /// <summary>A single-line text box whose keyboard offers the characters a web address needs.</summary>
    Address,

    /// <summary>A text area, one value to a line.</summary>
    Lines,

    /// <summary>A text area of prose.</summary>
    Prose,

    /// <summary>A closed list of the other records.</summary>
    Choice,
}

/// <summary>
/// One field of the games form: what it is called, what it says about itself, and what has been typed.
/// </summary>
/// <remarks>
/// <b><see cref="Hint"/> is permanent and an error is a visitor</b>, which is the order the form renders them
/// in and the order they go into the input's described-by list. A field whose hint is empty renders no hint
/// paragraph at all and contributes no id: an always-rendered empty paragraph is a resolve target with no
/// text in it.
/// </remarks>
public sealed class GameField(string slug, string label, GameInput input, string hint = "")
{
    /// <summary>The stem of this field's element ids, and the key the form's reference slots use.</summary>
    public string Slug { get; } = slug;

    /// <summary>The field's accessible name, carried by a native <c>label for</c>. No two share one.</summary>
    public string Label { get; } = label;

    public GameInput Input { get; } = input;

    /// <summary>What the field says about itself, or empty where the label already says everything.</summary>
    public string Hint { get; } = hint;

    /// <summary>What is in the box. Trimmed when it is read, never as it is typed.</summary>
    public string Typed { get; set; } = string.Empty;

    /// <summary>Whether focus has left the box, which is when this field's own error may first be shown.</summary>
    public bool Left { get; set; }

    /// <summary>The value, or null where the box is empty. A field of whitespace is empty.</summary>
    public string? Value => Typed.Trim() is { Length: > 0 } text ? text : null;

    /// <summary>
    /// The <c>inputmode</c> this field's box carries, or null. NEVER <c>type="number"</c>: a spin button's
    /// arrows are under the target floor and adjacent to each other, the scroll wheel changes the value with
    /// nothing said, and it announces as "spin button" rather than as the field's own name.
    /// </summary>
    /// <remarks>
    /// <c>decimal</c> and not <c>numeric</c> for the rating and the two complexity scores: a digits-only pad
    /// cannot type 4.1, which is the value those fields want.
    /// </remarks>
    public string? Mode => Input switch
    {
        GameInput.Whole => "numeric",
        GameInput.Fraction => "decimal",
        GameInput.Address => "url",
        _ => null,
    };
}

/// <summary>
/// The games form's working values, as strings, and the one place that turns them into a
/// <see cref="GameRecord"/> or says why it cannot.
/// </summary>
/// <remarks>
/// <para><b>EIGHTEEN fields for a record with nineteen members.</b> <see cref="GameRecord.PlayerCounts"/> is
/// not typed: the owner types the smallest and the largest number of players and the list is DERIVED as
/// <c>Min..Max</c> at save. Measured over the whole collection on 2026-12-28: the list is contiguous on every
/// record and equals exactly <c>Min..Max</c> on all 299 that carry one, zero mismatches and zero gaps -- so
/// the list carries nothing the bounds do not, and three records reach a largest of 99, where typing the list
/// would be ninety-eight or ninety-nine numbers for nothing. THE COST THE OWNER ACCEPTED KNOWINGLY on
/// 2026-12-28: a game that plays at two and at four but not at three cannot be expressed. No such game is in
/// the collection. The published record keeps all three members and the public filter goes on reading
/// <see cref="GameRecord.PlayerCounts"/>; it is computed now rather than typed.</para>
/// <para><b>An empty pair is a value and not an omission.</b> Nine booster and expansion packs in the
/// collection carry no player count of their own, so both boxes empty yields null, null and an empty list.
/// One box filled and the other empty is refused, because there is no range to derive from half a pair.</para>
/// <para><b>A blank numeric field is null and never 0.</b> The import spent a class removing those sentinels:
/// the scrape wrote 0 for a missing rating, year, age and playtime and for both player bounds of a pack with
/// no player count. Both complexity scales genuinely start at 1.00, so a stored 0 would read as the easiest
/// game in the collection rather than as one nobody has scored.</para>
/// <para><b>The rating is entered and stored on the 1 to 5 scale it was collected on.</b> The rescale for
/// display belongs to the public site, in <c>GameFilter.OutOfTen</c>, which its Community order sorts on as
/// well as whatever prints the figure. A form that stored a doubled figure would put every new game on a
/// different scale from the 290 that already carry one, and nothing would say so. A 0 is refused: it was the
/// source's word for no rating and is not a score, and the public site reads a stored 0 as no rating at
/// all.</para>
/// </remarks>
public sealed class GameDraft
{
    /// <summary>
    /// The characters a handle may hold, in the words this form refuses one with. <see cref="GameHandle"/>
    /// holds both the words and the test, because the import tool enforces the same rule and the two used to
    /// disagree about it; this is an alias so the three call sites below stay short.
    /// </summary>
    private const string HandleShape = GameHandle.Shape;

    private readonly GameField name = new("name", "Name", GameInput.Line);

    private readonly GameField handle = new(
        "handle", "Handle", GameInput.Line,
        "The game's identity. It is the address its own page is reached at, the stem of its two image file "
        + $"names, and what another game's base game points at, so it must be {HandleShape} and must be used "
        + "by no other game.");

    private readonly GameField year = new(
        "year", "Year published", GameInput.Whole,
        "The four digits of the year this edition came out. Leave it empty if you do not know it.");

    private readonly GameField minPlayers = new(
        "min-players", "Smallest number of players", GameInput.Whole,
        "The player counts are worked out from this and the largest, every number between the two included. "
        + "Leave this and the largest both empty for a pack that has no player count of its own.");

    private readonly GameField maxPlayers = new(
        "max-players", "Largest number of players", GameInput.Whole,
        "The largest number the game plays at. Leave this and the smallest both empty for a pack that has no "
        + "player count of its own.");

    private readonly GameField minPlaytime = new(
        "min-playtime", "Shortest playing time", GameInput.Whole,
        "In whole minutes. Leave it empty if the box does not say.");

    private readonly GameField maxPlaytime = new(
        "max-playtime", "Longest playing time", GameInput.Whole,
        "In whole minutes. Leave it empty if the box does not say.");

    private readonly GameField minAge = new(
        "min-age", "Youngest age", GameInput.Whole,
        "The age on the box, in whole years. Leave it empty if the box does not say.");

    private readonly GameField rating = new(
        "rating", "Average rating", GameInput.Fraction,
        "On the 1 to 5 scale it was collected on, so 4.1 means four point one out of five. The public site "
        + "doubles it for display. Leave it empty rather than typing 0 if nobody has rated it.");

    private readonly GameField learning = new(
        "learning", "Average learning complexity", GameInput.Fraction,
        "Between 1 and 5. The scale starts at 1.00, so leave it empty rather than typing 0 if nobody has "
        + "scored it: a 0 would read as the easiest game in the collection.");

    private readonly GameField strategy = new(
        "strategy", "Average strategy complexity", GameInput.Fraction,
        "Between 1 and 5. The scale starts at 1.00, so leave it empty rather than typing 0 if nobody has "
        + "scored it: a 0 would read as the least demanding game in the collection.");

    private readonly GameField description = new(
        "description", "Description", GameInput.Prose,
        "What the game is, in your own words. Leave it empty if you have nothing to say about it yet.");

    private readonly GameField mechanics = new(
        "mechanics", "Mechanics", GameInput.Lines,
        "One mechanic to a line, in the order they should be listed. A mechanic the collection has not seen "
        + "before is allowed and is pointed out when you leave the box.");

    private readonly GameField categories = new(
        "categories", "Categories", GameInput.Lines,
        "One category to a line, in the order they should be listed. A category the collection has not seen "
        + "before is allowed and is pointed out when you leave the box.");

    private readonly GameField imageUrl = new(
        "image-url", "Image address", GameInput.Address,
        "Where the box picture came from. It records the source and nothing draws from it: both pictures are "
        + "served from files named after the handle. Leave it empty if there is no source to record.");

    private readonly GameField rulesUrl = new(
        "rules-url", "Rulebook address", GameInput.Address,
        "A link to the rules. Leave it empty if there is none.");

    private readonly GameField officialUrl = new(
        "official-url", "Official page address", GameInput.Address,
        "A link to the publisher's own page for the game. Leave it empty if there is none.");

    private readonly GameField expands = new(
        "expands", "Base game", GameInput.Choice,
        "The game this one expands, chosen from the collection. Choosing one does not add or remove the "
        + "Expansion category: the collection deliberately holds records that disagree, and anything typed "
        + "here is reported rather than corrected.");

    /// <summary>
    /// The record this form is CORRECTING, or null while it is authoring a game the library does not hold.
    /// </summary>
    /// <remarks>
    /// <b>It is the identity of what a save replaces, and it is the handle it held when it was opened.</b>
    /// The handle is editable like every other box, so the record cannot be found again by what is typed now:
    /// a save that looked the new handle up would find nothing and append, which is the one outcome a
    /// correction may not have.
    /// <para>
    /// Three of this class's own answers read it, and each would be wrong without it: a handle is not taken
    /// by the record that already holds it, a changed handle leaves two picture files and any number of base-
    /// game links behind it, and a published player-count list this form cannot express would be replaced by
    /// one it can.
    /// </para>
    /// </remarks>
    public GameRecord? Opened { get; private set; }

    /// <summary>
    /// A draft holding <paramref name="game"/>'s own values, to be corrected and saved back over it.
    /// </summary>
    /// <remarks>
    /// <b>A fresh draft and never a reset of this one</b>, so that no box can keep a value from whatever was
    /// in the form before: a field this method forgot would otherwise carry the previous game's value into
    /// the next save, and the one thing that would not show is the field nobody looked at.
    /// <para>
    /// <b>The two player boxes are read back from the BOUNDS and not from the list</b>, because the bounds
    /// are what the owner types and the list is what is derived from them: a record whose published list is
    /// not every number between its own two bounds cannot be expressed by this form at all, which
    /// <see cref="NoticeFor"/> states rather than quietly rewriting.
    /// </para>
    /// <para>
    /// <b>Every value goes in verbatim, with no normalising of any kind</b>, which is what makes a correction
    /// that changes one field leave the other eighteen byte for byte as they were. A number is written with
    /// the invariant culture, which is the culture it will be read back with and the one CI runs under.
    /// </para>
    /// </remarks>
    public static GameDraft For(GameRecord game)
    {
        ArgumentNullException.ThrowIfNull(game);

        return new GameDraft
        {
            Opened = game,
            Name = game.Name,
            Handle = game.Handle,
            ImageUrl = game.ImageUrl,
            YearPublished = Entered(game.YearPublished),
            MinPlayers = Entered(game.MinPlayers),
            MaxPlayers = Entered(game.MaxPlayers),
            MinPlaytime = Entered(game.MinPlaytime),
            MaxPlaytime = Entered(game.MaxPlaytime),
            MinAge = Entered(game.MinAge),
            AverageRating = Entered(game.AverageRating),
            AverageLearningComplexity = Entered(game.AverageLearningComplexity),
            AverageStrategyComplexity = Entered(game.AverageStrategyComplexity),
            Description = game.Description ?? string.Empty,
            Mechanics = string.Join("\n", game.Mechanics),
            Categories = string.Join("\n", game.Categories),
            RulesUrl = game.RulesUrl ?? string.Empty,
            OfficialUrl = game.OfficialUrl ?? string.Empty,
            ExpandsHandle = game.ExpandsHandle ?? string.Empty,
        };
    }

    /// <summary>
    /// A stored number as the box holds it, or empty where there is none. ABSENT AND EMPTY ARE ONE STATE
    /// here, which is the same equivalence <see cref="TryBuild"/> saves with, so the pair round-trips.
    /// </summary>
    private static string Entered(int? value) => value is { } number ? Spell(number) : string.Empty;

    /// <remarks>
    /// <b>The default format and never a fixed number of decimal places.</b> Since .NET Core 3.0 a double's
    /// own <c>ToString</c> is the shortest string that reads back as the same double, so a rating stored as
    /// 1.6666666666666665 -- which one game in the collection carries -- comes back as that same double and
    /// is written out as the same characters. A format such as "0.00" would round it on the way in.
    /// </remarks>
    private static string Entered(double? value) => value is { } number ? Spell(number) : string.Empty;

    public GameDraft()
    {
        Fields =
        [
            name, handle, year,
            minPlayers, maxPlayers,
            minPlaytime, maxPlaytime, minAge,
            rating, learning, strategy,
            description, mechanics, categories,
            imageUrl, rulesUrl, officialUrl,
            expands,
        ];
    }

    /// <summary>
    /// Every field, in the order the form renders them, which is the order refusals are collected in and
    /// therefore the order "focus the first field that is wrong" walks.
    /// </summary>
    public IReadOnlyList<GameField> Fields { get; }

    /// <summary>The group of fields with <paramref name="legend"/> over it, for the form to render.</summary>
    public IReadOnlyList<GameField> Group(string legend) => legend switch
    {
        WhatItIs => [name, handle, year],
        Players => [minPlayers, maxPlayers],
        Sitting => [minPlaytime, maxPlaytime, minAge],
        Scores => [rating, learning, strategy],
        HowItPlays => [mechanics, categories],
        Links => [imageUrl, rulesUrl, officialUrl],
        _ => throw new ArgumentOutOfRangeException(nameof(legend), legend, "No group of the games form is called that."),
    };

    /// <summary>
    /// The legends, in render order. A GROUP OF ONE IS NOT A GROUP, which is why the description and the base
    /// game are not here: each is a single control and a fieldset round one field is a group a reader has to
    /// enter to find nothing it did not already know.
    /// </summary>
    public static IReadOnlyList<string> Groups => [WhatItIs, Players, Sitting, Scores, HowItPlays, Links];

    public const string WhatItIs = "What this game is";
    public const string Players = "Players";
    public const string Sitting = "How long it takes and who it is for";
    public const string Scores = "What people thought of it";
    public const string HowItPlays = "How it plays";
    public const string Links = "Where it came from";

    /// <summary>The description, which is rendered on its own because a group of one is not a group.</summary>
    public GameField DescriptionField => description;

    /// <summary>The base game, which is rendered on its own for the same reason.</summary>
    public GameField Expands => expands;

    public string Name { get => name.Typed; set => name.Typed = value; }
    public string Handle { get => handle.Typed; set => handle.Typed = value; }
    public string YearPublished { get => year.Typed; set => year.Typed = value; }
    public string MinPlayers { get => minPlayers.Typed; set => minPlayers.Typed = value; }
    public string MaxPlayers { get => maxPlayers.Typed; set => maxPlayers.Typed = value; }
    public string MinPlaytime { get => minPlaytime.Typed; set => minPlaytime.Typed = value; }
    public string MaxPlaytime { get => maxPlaytime.Typed; set => maxPlaytime.Typed = value; }
    public string MinAge { get => minAge.Typed; set => minAge.Typed = value; }
    public string AverageRating { get => rating.Typed; set => rating.Typed = value; }
    public string AverageLearningComplexity { get => learning.Typed; set => learning.Typed = value; }
    public string AverageStrategyComplexity { get => strategy.Typed; set => strategy.Typed = value; }
    public string Description { get => description.Typed; set => description.Typed = value; }
    public string Mechanics { get => mechanics.Typed; set => mechanics.Typed = value; }
    public string Categories { get => categories.Typed; set => categories.Typed = value; }
    public string ImageUrl { get => imageUrl.Typed; set => imageUrl.Typed = value; }
    public string RulesUrl { get => rulesUrl.Typed; set => rulesUrl.Typed = value; }
    public string OfficialUrl { get => officialUrl.Typed; set => officialUrl.Typed = value; }
    public string ExpandsHandle { get => expands.Typed; set => expands.Typed = value; }

    /// <summary>
    /// The record the form describes, or null and the reasons it is not representable.
    /// </summary>
    /// <param name="held">
    /// Every handle already in the collection. A handle in here is taken, and a base game NOT in here names a
    /// record that is not in the collection.
    /// </param>
    /// <remarks>
    /// <b>The refusals come back in field order</b>, which is what makes "focus the first field that is
    /// wrong" the same walk the reader's eye makes. Each one says what went wrong AND what to do about it,
    /// and quotes the value that is wrong, so the sentence can be acted on without looking anywhere else.
    /// </remarks>
    public bool TryBuild(IReadOnlySet<string> held, out GameRecord? game, out IReadOnlyList<string> refusals)
    {
        ArgumentNullException.ThrowIfNull(held);

        var found = Fields.Select(f => ProblemFor(f, held)).OfType<string>().ToList();

        refusals = found;

        if (found.Count > 0)
        {
            game = null;
            return false;
        }

        var low = Whole(minPlayers);
        var high = Whole(maxPlayers);

        game = new GameRecord(
            name.Value!,
            handle.Value!,
            imageUrl.Value ?? string.Empty,
            Whole(year),
            low,
            high,
            Counts(low, high),
            Whole(minPlaytime),
            Whole(maxPlaytime),
            Whole(minAge),
            description.Value,
            Fraction(rating),
            Fraction(learning),
            Fraction(strategy),
            Listed(mechanics),
            Listed(categories),
            rulesUrl.Value,
            officialUrl.Value,
            expands.Value);

        return true;
    }

    /// <summary>
    /// Every number from <paramref name="low"/> to <paramref name="high"/>, or an empty list where the pair
    /// is absent. Never null: <see cref="GameRecord.PlayerCounts"/> is not nullable and an empty array is how
    /// the nine packs with no player count are already published.
    /// </summary>
    private static int[] Counts(int? low, int? high) =>
        low is { } first && high is { } last ? [.. Enumerable.Range(first, last - first + 1)] : [];

    /// <summary>
    /// This field's own refusal, or null. <paramref name="held"/> is only read by the two fields that are
    /// about another record.
    /// </summary>
    public string? ProblemFor(GameField field, IReadOnlySet<string> held)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(held);

        if (ReferenceEquals(field, name)) return NameProblem();
        if (ReferenceEquals(field, handle)) return HandleProblem(held);
        if (ReferenceEquals(field, year)) return WholeProblem(year, 1, 2200);
        if (ReferenceEquals(field, minPlayers)) return PlayerProblem(minPlayers, maxPlayers);
        if (ReferenceEquals(field, maxPlayers)) return PlayerProblem(maxPlayers, minPlayers) ?? OrderProblem();
        if (ReferenceEquals(field, minPlaytime)) return WholeProblem(minPlaytime, 1, 100_000);
        if (ReferenceEquals(field, maxPlaytime)) return WholeProblem(maxPlaytime, 1, 100_000);
        if (ReferenceEquals(field, minAge)) return WholeProblem(minAge, 1, 120);
        if (ReferenceEquals(field, rating)) return FractionProblem(rating, 1, 5, RatingScale);
        if (ReferenceEquals(field, learning)) return FractionProblem(learning, 1, 5, ComplexityScale);
        if (ReferenceEquals(field, strategy)) return FractionProblem(strategy, 1, 5, ComplexityScale);
        if (ReferenceEquals(field, mechanics)) return ListProblem(mechanics);
        if (ReferenceEquals(field, categories)) return ListProblem(categories);
        if (ReferenceEquals(field, expands)) return ExpandsProblem(held);

        return null;
    }

    /// <summary>Whether anything at all is refused, which is what stops a save before it writes.</summary>
    public bool AnyProblem(IReadOnlySet<string> held) => Fields.Any(f => ProblemFor(f, held) is not null);

    /// <summary>
    /// Whether this field's refusal may be SHOWN yet: on blur, or once a save has been attempted, and never
    /// on a keystroke. A message that appears while a half-typed value is in the box is a message about a
    /// value nobody has finished entering.
    /// </summary>
    public bool Show(GameField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return SaveAttempted || field.Left;
    }

    /// <summary>Set by the page on a save that was refused, and cleared when the form is emptied.</summary>
    public bool SaveAttempted { get; set; }

    /// <summary>The category that says a game is an expansion, spelled once.</summary>
    public const string ExpansionCategory = "Expansion";

    /// <summary>
    /// What this field has to SAY rather than refuse, or null. A notice is never a refusal: it does not stop
    /// a save and it changes nothing.
    /// </summary>
    /// <remarks>
    /// <b>A base game and the Expansion category that disagree are STATED and never reconciled.</b> Eleven
    /// games in the collection carry a base game with no Expansion category and one carries the category with
    /// no base game, every one of them on purpose, so a form that added or removed the category would rewrite
    /// a categorisation the owner chose and would do it silently. The notice names both facts, names the game
    /// it expands so he can act on it, and asserts neither.
    /// <para>
    /// <b>A mechanic or a category the collection has never seen is pointed out and allowed.</b> That is the
    /// one thing these two fields exist to be able to do -- 36 mechanics and 17 categories already sit on a
    /// single record each, so a closed list would be wrong -- but a typo creates a value of its own that
    /// splits the facet in two, and the only moment anyone would notice is this one.
    /// </para>
    /// <para>
    /// Shown on blur and on Save, NEVER per keystroke: a notice raised while half a word is in the box would
    /// say every prefix of every mechanic is new.
    /// </para>
    /// </remarks>
    public string? NoticeFor(GameField field, IReadOnlyList<GameRecord> collection)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(collection);

        if (ReferenceEquals(field, expands)) return ExpansionNotice(collection);
        if (ReferenceEquals(field, mechanics)) return NovelNotice(mechanics, collection.SelectMany(g => g.Mechanics));
        if (ReferenceEquals(field, categories)) return NovelNotice(categories, collection.SelectMany(g => g.Categories));
        if (ReferenceEquals(field, handle)) return RenameNotice(collection);
        if (ReferenceEquals(field, minPlayers)) return InexpressibleCountsNotice();

        return null;
    }

    /// <summary>Where a game's two box pictures are served from. The handle IS the file-name stem.</summary>
    /// <remarks>
    /// Spelled out as paths the owner can open rather than as a rule he has to apply, because the sentence
    /// that names them is the one asking him to rename two files by hand.
    /// </remarks>
    internal static string TileImage(string handle) =>
        $"src/MovieLibrary.Web/wwwroot/img/games/{handle}.webp";

    internal static string FullImage(string handle) =>
        $"src/MovieLibrary.Web/wwwroot/img/games/full/{handle}.webp";

    /// <summary>
    /// What a changed handle costs, or null. CHANGING IT IS ALLOWED AND IS NEVER CORRECTED: a handle typed
    /// wrongly in the first place can only be put right by changing it, so a refusal here would make one
    /// class of mistake permanent.
    /// </summary>
    /// <remarks>
    /// <b>It names every consequence this form cannot carry out itself.</b> The handle is the address the
    /// game's own page is reached at, the stem of two picture files and what another game's base game points
    /// at. A save rewrites one record and nothing else: it renames no file and re-points no link, so both
    /// pictures keep the old name and every game expanding this one keeps pointing at the old handle. The
    /// count is read off the collection rather than claimed, so the sentence says how much work is waiting.
    /// </remarks>
    private string? RenameNotice(IReadOnlyList<GameRecord> collection)
    {
        if (Opened is not { } open
            || handle.Value is not { } text
            || string.Equals(text, open.Handle, StringComparison.Ordinal)) return null;

        var pointing = collection.Count(
            g => string.Equals(g.ExpandsHandle, open.Handle, StringComparison.Ordinal));

        var links = pointing switch
        {
            0 => "No other game names the old handle as its base game.",
            1 => $"One other game names \"{open.Handle}\" as its base game and would be left pointing at "
                 + "nothing, so open that one here afterwards and point it at the new handle.",
            _ => $"{Spell(pointing)} other games name \"{open.Handle}\" as their base game and would be left "
                 + "pointing at nothing, so open each of those here afterwards and point it at the new handle.",
        };

        return $"This game is published as \"{open.Handle}\" and would be saved as \"{text}\". A save rewrites "
               + $"this one record and nothing else: it renames no file, so rename {TileImage(open.Handle)} "
               + $"and {FullImage(open.Handle)} to \"{text}.webp\" yourself, or the game loses both its "
               + $"pictures. {links}";
    }

    /// <summary>
    /// That the opened record's published player counts are not a list this form can express, or null.
    /// </summary>
    /// <remarks>
    /// <b>Measured over the whole collection on 2026-12-28: no record is in this state.</b> The list is
    /// contiguous on every one of the 308 and equals exactly <c>Min..Max</c> on all 299 that carry one, and
    /// the nine with no player count carry no bounds and an empty list. The notice exists because the cost
    /// the owner accepted knowingly -- that a game playing at two and four but not three cannot be entered --
    /// becomes a SILENT REWRITE the moment the form is opened on a record that is in that state: the two
    /// boxes can only say a smallest and a largest, so a save would replace the stored list with every number
    /// between them and the only trace would be in the diff.
    /// <para>
    /// It is read off <see cref="Opened"/> and not off the boxes, so correcting the bounds on purpose raises
    /// nothing: the question it answers is whether the RECORD can be expressed, not whether the owner has
    /// changed his mind about it.
    /// </para>
    /// </remarks>
    private string? InexpressibleCountsNotice()
    {
        if (Opened is not { } open) return null;

        // THE GATE IS THE RECORD AND THE SENTENCE IS THE BOXES, and the two have to be read separately. The
        // gate asks whether the published list is every number between the record's OWN two bounds, which is
        // what makes it a list this form cannot say. What a save would write is derived from the boxes as
        // they stand, because that is literally what TryBuild puts in the record -- naming the record's own
        // bounds there would be a false claim the moment either box is corrected.
        if (open.PlayerCounts.SequenceEqual(Counts(open.MinPlayers, open.MaxPlayers))) return null;

        return "Two facts, and only a save changes either: this game is published with the player counts "
               + $"{Spelled(open.PlayerCounts)}, and these two boxes can only say a smallest and a largest, "
               + $"so a save would put {Spelled(Counts(Whole(minPlayers), Whole(maxPlayers)))} in their "
               + "place. Correct the two boxes if the published list is wrong; edit the catalogue file by "
               + "hand instead if that list is right and this form cannot say it.";
    }

    /// <summary>A list of player counts in words, or what an empty one is.</summary>
    private static string Spelled(IReadOnlyList<int> counts) =>
        counts.Count == 0 ? "no player count at all" : string.Join(", ", counts.Select(Spell));

    private string? ExpansionNotice(IReadOnlyList<GameRecord> collection)
    {
        var filed = Listed(categories).Contains(ExpansionCategory, StringComparer.Ordinal);

        if (expands.Value is { } parent)
        {
            if (filed) return null;

            var named = collection.FirstOrDefault(g => string.Equals(g.Handle, parent, StringComparison.Ordinal));

            return $"Two facts, and this form changes neither: this game expands \"{named?.Name ?? parent}\", "
                   + $"and \"{ExpansionCategory}\" is not one of the categories entered for it. Games in the "
                   + "collection are deliberately left in that state, so add the category yourself only if "
                   + "this one belongs with them.";
        }

        return filed
            ? $"Two facts, and this form changes neither: \"{ExpansionCategory}\" is one of the categories "
              + "entered for this game, and no base game is chosen for it. A game in the collection is "
              + "deliberately left in that state, because its base game is not in the collection at all. "
              + "Choose the base game only if the collection holds it."
            : null;
    }

    private static string? NovelNotice(GameField field, IEnumerable<string> known)
    {
        var seen = known.ToHashSet(StringComparer.Ordinal);
        var novel = Listed(field).Where(value => !seen.Contains(value)).ToArray();

        if (novel.Length == 0) return null;

        var quoted = string.Join(", ", novel.Select(v => "\"" + v + "\""));

        return (novel.Length == 1
                   ? $"{quoted} is a value this collection has not used before, under {Lower(field.Label)}."
                   : $"{quoted} are values this collection has not used before, under {Lower(field.Label)}.")
               + " Keep it if it really is new; correct the spelling if it is not, because a misspelling "
               + "becomes a value of its own and splits the filter in two.";
    }

    /// <summary>
    /// What the player counts will be saved as, in words, for the paragraph that describes both player
    /// fields. Never a live region and never announced: it is read from the boxes' own described-by list.
    /// </summary>
    /// <remarks>
    /// It says the list rather than only the bounds, because the list is what is written to the file and the
    /// cost the owner accepted -- that a game playing at two and four but not three cannot be expressed -- is
    /// only visible in the list. Three games in the collection reach a largest of 99, so the count is given as
    /// a figure rather than by spelling out every number.
    /// </remarks>
    public string PlayerCountsSentence
    {
        get
        {
            if (Whole(minPlayers) is not { } low || Whole(maxPlayers) is not { } high)
                return minPlayers.Value is null && maxPlayers.Value is null
                    ? "With both boxes empty this game is saved with no player count at all, as the packs in "
                      + "the collection that have none of their own are."
                    : "The player counts are worked out once both boxes hold a whole number.";

            if (low > high)
                return "The player counts cannot be worked out while the smallest is larger than the largest.";

            var count = high - low + 1;

            return count == 1
                ? $"Saved as the one player count {Spell(low)}."
                : $"Saved as every player count from {Spell(low)} to {Spell(high)}, which is "
                  + $"{Spell(count)} of them. A game that plays at some of those numbers and not others "
                  + "cannot be entered here.";
        }
    }

    private const string RatingScale =
        "It is kept on the 1 to 5 scale it was collected on, which the public site doubles for display: a 0 is "
        + "not a score on it, and a figure above 5 would put this game on a different scale from the 290 that "
        + "already carry one. Correct it to that scale, or leave the box empty if nobody has rated it.";

    private const string ComplexityScale =
        "The scale starts at 1.00, so 0 would read as the easiest game in the collection rather than as one "
        + "nobody has scored. Leave the box empty for that instead.";

    private string? NameProblem() =>
        name.Value is null
            ? "The name is empty. Type the game's name as the library should list it, for example \"Azul\"."
            : null;

    private string? HandleProblem(IReadOnlySet<string> held)
    {
        if (handle.Value is not { } text)
            return "The handle is empty. Type the handle this game is addressed by, for example \"azul\": "
                   + $"{HandleShape}, and used by no other game.";

        // GameHandle.IsWellFormed and never a copy of its character test: the import tool asks the same
        // question of the same handles, and a second spelling of the rule is how the two came to disagree.
        if (!GameHandle.IsWellFormed(text))
            return $"The handle \"{text}\" holds characters an address and a file name cannot carry. Use "
                   + $"{HandleShape} only, for example \"azul\".";

        // A GAME DOES NOT TAKE ITS OWN HANDLE. held is every handle in the collection, the opened record's
        // among them, so without this arm every correction to an existing game would be refused for holding
        // the handle it is published under and the editor could only ever add. Another record's handle is
        // still refused, which is the whole of what this rule is for.
        if (held.Contains(text) && !string.Equals(text, Opened?.Handle, StringComparison.Ordinal))
            return $"The handle \"{text}\" already belongs to another game in the collection. Two games "
                   + "sharing one handle would make one of them unreachable at its own address and would "
                   + "point both at one box picture. Choose a handle no other game uses.";

        return null;
    }

    private string? ExpandsProblem(IReadOnlySet<string> held)
    {
        if (expands.Value is not { } text) return null;

        if (handle.Value is { } own && string.Equals(text, own, StringComparison.Ordinal))
            return $"This game is set to expand itself: the base game and the handle are both \"{text}\". "
                   + "Choose another game, or choose \"" + NotAnExpansion + "\".";

        return held.Contains(text)
            ? null
            : $"The base game \"{text}\" is not a game in the collection, so nothing would be found at the "
              + "other end of the link. Choose a game from the list, or choose \"" + NotAnExpansion + "\".";
    }

    /// <summary>
    /// The first option of the base-game list, and NEVER an empty option: 231 of the 308 records are in this
    /// state, so it is the ordinary answer and has to read as one rather than as a gap.
    /// </summary>
    public const string NotAnExpansion = "This game is not an expansion";

    private string? PlayerProblem(GameField mine, GameField other)
    {
        if (mine.Value is null)
            return other.Value is { } set
                ? $"{mine.Label} is empty while {Lower(other.Label)} reads \"{set}\". The player counts are "
                  + "worked out from both, so type this one as well, or empty them both for a pack that has "
                  + "no player count of its own."
                : null;

        return WholeProblem(mine, 1, 1000);
    }

    private string? OrderProblem()
    {
        if (Whole(minPlayers) is not { } low || Whole(maxPlayers) is not { } high || low <= high) return null;

        return $"The smallest number of players, \"{Spell(low)}\", is larger than the largest, "
               + $"\"{Spell(high)}\". Swap them, or correct whichever of the two is wrong.";
    }

    private static string? WholeProblem(GameField field, int least, int most)
    {
        if (field.Value is not { } text) return null;

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number))
            return $"{field.Label} reads \"{text}\", which is not a whole number. Type the digits on their "
                   + "own, with no other characters, or leave the box empty.";

        return number < least || number > most
            ? $"{field.Label} reads \"{text}\". It has to be between {Spell(least)} and {Spell(most)}. "
              + "Correct it, or leave the box empty."
            : null;
    }

    private static string? FractionProblem(GameField field, double least, double most, string scale)
    {
        if (field.Value is not { } text) return null;

        if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            return $"{field.Label} reads \"{text}\", which is not a number. Type it with a full stop for the "
                   + "decimal point, as in \"4.1\", or leave the box empty.";

        return number < least || number > most
            ? $"{field.Label} reads \"{text}\", and it has to be between {Spell(least)} and {Spell(most)}. "
              + scale
            : null;
    }

    private static string? ListProblem(GameField field)
    {
        var entered = Listed(field);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var value in entered)
            if (!seen.Add(value))
                return $"\"{value}\" is on more than one line of {Lower(field.Label)}. Delete the repeated "
                       + "line: each value is listed once, in the order the lines are in.";

        return null;
    }

    /// <summary>
    /// The lines of a text area as a list of values: trimmed, blank lines dropped, ORDER PRESERVED.
    /// </summary>
    /// <remarks>
    /// <b>Newline and not a comma, and the comma would have worked.</b> Measured over the collection: not one
    /// of the 116 mechanics and not one of the 77 categories holds a comma, so a comma-separated single-line
    /// box would round-trip every value there is. The text area is still the choice, because it shows every
    /// value at once with no truncation and no sideways scrolling, and a value scrolled out of sight in a
    /// one-line box is a value the owner cannot check.
    /// <para>
    /// Line endings are normalised first. A paste from a file carries CRLF, a paste from a browser carries
    /// LF, and a value with a stray carriage return on the end of it is a second spelling of that value --
    /// which, for a mechanic, is a 117th mechanic that splits the facet in two.
    /// </para>
    /// </remarks>
    public static string[] Listed(GameField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return [.. field.Typed
            .ReplaceLineEndings("\n")
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)];
    }

    private static int? Whole(GameField field) =>
        field.Value is { } text
        && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    private static double? Fraction(GameField field) =>
        field.Value is { } text
        && double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    private static string Spell(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Spell(double value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A label mid-sentence. Only the first letter is lowered: "Largest number of players" becomes "largest
    /// number of players", and a label that begins with something other than a letter is left alone.
    /// </summary>
    private static string Lower(string label) =>
        label.Length > 0 && char.IsAsciiLetterUpper(label[0])
            ? char.ToLowerInvariant(label[0]) + label[1..]
            : label;
}
