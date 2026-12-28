using MovieLibrary.Web.Services;
using AngleSharp.Dom;
using Bunit;
using MovieLibrary.Core.Models;
using MovieLibrary.Web.Components;
using MovieLibrary.Web.Models;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The tile. Three of its rules cannot be retrofitted and so are each pinned here: every tile carries
/// visible text, the action slot is a sibling of the text block rather than inside it, and truncation
/// happens in CSS or not at all.
/// <para>
/// What this file cannot prove: anything needing layout. Whether a long title is READABLE at the narrowest
/// column is a browser question; what is provable here is that the whole string is in the DOM and that the
/// stylesheet clips nothing, which is what StyleContractTests.TheTileTitleWrapsRatherThanClipping covers.
/// </para>
/// </summary>
public class PosterTileTests : BunitContext
{
    public PosterTileTests() => this.AddLocalOnlyFields();

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void ADegradedTileCarriesItsBadgeInALocalBuildOnly(bool shown, int badges)
    {
        this.AddLocalOnlyFields(shown);

        var cut = RenderTile(Film() with { I = 0, Mc = 0d });

        Assert.Equal(badges, cut.FindAll(".tile .badge").Count);
    }

    /// <summary>
    /// A record with every field filled, so a test can vary the one it is about. The defaults are a
    /// confident match; <see cref="Unmatched"/> is the other end of the range.
    /// </summary>
    private static MovieRecord Film(
        string title = "Se7en", int? year = 1995, string? poster = "/se7en.jpg", int id = 807,
        string key = "807-110") =>
        new(id, key, title, year, 110, poster, "/se7en-bd.jpg", [80, 9648], "Thriller", 8.4, ["David Fincher"],
            "Two detectives.", "Seven deadly sins.", [new CastMember("Brad Pitt", "Mills", "/bp.jpg")],
            null, "Blu-ray", 0.95);

    /// <summary>
    /// What a real unmatched row looks like: TMDB id 0, no poster, no year, and Vote 0d. NO published
    /// record is this shape today: MEASURED on 2026-12-24 against
    /// <c>src/MovieLibrary.Web/wwwroot/data/movies.json</c>, the catalogue holds 1,475 films, none with a
    /// TMDB id of 0 and none with a vote at or below zero. Nothing in this file asserts those numbers and
    /// they move with the sheet. The fixture stays anyway, for the reason <c>TileView.ForFilm</c>'s own
    /// remarks give: an unmatched record returns the moment a title fails to match, nothing in the pipeline
    /// promises it will not, and a tile that rendered one as an empty box, or that invented a score for it,
    /// would defeat the point of the page.
    /// </summary>
    private static MovieRecord Unmatched() =>
        new(0, "u-d2f1c6e2", "An Unlisted Film", null, 101, null, null, [], "Documentary", 0d, [],
            null, null, [], null, null, 0d);

    /// <remarks>
    /// <paramref name="own"/> IS THE OWNER'S OWN SCORE AND IT DEFAULTS TO ABSENT, which is what every test
    /// written before his score existed is about: a film he has not rated. It is a parameter and not a field
    /// of <see cref="MovieRecord"/> because it is not published -- see <c>TileView.ForFilm</c>.
    /// </remarks>
    private IRenderedComponent<PosterTile> RenderTile(MovieRecord film, int? own = null) =>
        Render<PosterTile>(p => p.Add(x => x.Tile, TileView.ForFilm(film, own)));

    /// <summary>
    /// The tile as the WALLS render it: the same component with the favorite control in its slot.
    /// </summary>
    /// <remarks>
    /// <b>The rules below that say "nothing here carries X" have to be read over this one as well.</b> They
    /// were written when the slot was empty, so each of them would have gone on passing over a tile that no
    /// longer exists anywhere in the app -- which is the quietest way a contract can expire. The real
    /// component and not a stand-in button: the point is what the walls actually put in the slot.
    /// </remarks>
    private IRenderedComponent<PosterTile> RenderStarredTile(MovieRecord film, int? own = null)
    {
        this.AddPreferences();

        return Render<PosterTile>(p => p
            .Add(x => x.Tile, TileView.ForFilm(film, own))
            .Add<FavoriteButton>(x => x.ActionSlot, star => star
                .Add(c => c.Kind, TitleKind.Film)
                .Add(c => c.Key, film.K)
                .Add(c => c.TmdbId, film.I)
                .Add(c => c.Title, film.T)
                .Add(c => c.Year, film.Y)));
    }

    [Theory]
    [InlineData("Se7en")]
    [InlineData("The Lord of the Rings: The Fellowship of the Ring")]
    [InlineData("Birdman or (The Unexpected Virtue of Ignorance)")]
    public void TheTitleIsVisibleTextAndIsNeverShortened(string title)
    {
        var cut = RenderTile(Film(title: title));

        // The WHOLE title, character for character. Cutting it in C# would destroy the accessible name
        // permanently, and the two long ones here are the real titles that a two-line clamp would cut.
        Assert.Equal(title, cut.Find(".tile-title").TextContent);
    }

    /// <remarks>
    /// "NOTHING ELSE PRETENDS TO EXIST" IS ABOUT THE ABSENT FIELDS, not about the whole tile. Since Task 7
    /// this record also renders a "Not matched" badge, which is a real piece of information about the record
    /// rather than a placeholder standing in for data it does not have -- so the name still holds, but it
    /// reads looser than it did and the badge is deliberately not in the list below.
    /// <c>DegradedRecordTests</c> owns the badge's own assertions; this test owns the three absences.
    /// </remarks>
    [Fact]
    public void AnUnmatchedRecordStillRendersItsTitleAndNothingElsePretendsToExist()
    {
        var cut = RenderTile(Unmatched());

        Assert.Equal("An Unlisted Film", cut.Find(".tile-title").TextContent);
        Assert.Empty(cut.FindAll("img"));                      // no poster path, so no image at all
        Assert.Single(cut.FindAll("span.poster-placeholder"));
        Assert.Empty(cut.FindAll(".tile-year"));               // no year, so no empty year element

        // THE RATING, which is the absence most likely to be lost. Vote is 0d on every unmatched record,
        // so an unguarded tile prints "0.0/10" and states that a film nobody looked up scored zero. No
        // published record is that shape today -- Unmatched() above carries the measurement and its date,
        // and nothing asserts it -- so the guard is defensive, exactly as TileView.ForFilm's own remarks
        // argue. The runtime is asserted present in the same breath, because the guard must not take both:
        // Rt is read from the sheet and no published film has one at or below zero.
        Assert.Empty(cut.FindAll(".tile-rating"));
        Assert.Equal("1h 41m", cut.Find(".tile-runtime").TextContent);
    }

    /// <summary>
    /// A rated film shows the score WITH its scale, and a runtime in hours and minutes.
    /// </summary>
    /// <remarks>
    /// "8.4/10" and not a bare "8.4": alone, the number's meaning rests on its position in the tile, which
    /// is SC 1.3.1 Info and Relationships. It cannot be carried by title= or aria-label instead -- both are
    /// banned on this tile, by StandingAuditTests and by the assertion below this one.
    /// </remarks>
    [Theory]
    [InlineData(110, "1h 50m")]
    [InlineData(101, "1h 41m")]
    [InlineData(45, "45m")]       // under the hour, so no leading "0h"
    [InlineData(120, "2h")]       // exactly on the hour, so no trailing "0m"
    [InlineData(1353, "22h 33m")] // the longest published row, and never "1,353"
    public void TheRuntimeReadsAsHoursAndMinutesAndIsNeverGroupFormatted(int minutes, string expected)
    {
        var cut = Render<PosterTile>(p => p.Add(x => x.Tile,
            TileView.ForFilm(Film() with { Rt = minutes }, own: null)));

        Assert.Equal(expected, cut.Find(".tile-runtime").TextContent);
    }

    [Fact]
    public void TheRatingCarriesItsOwnScaleAsVisibleText()
    {
        var cut = RenderTile(Film());

        Assert.Equal("8.4/10", cut.Find(".tile-rating").TextContent);
    }

    [Fact]
    public void ThePosterIsPrunedFromTheAccessibilityTreeAndReservesItsBoxBeforeItArrives()
    {
        var img = RenderTile(Film()).Find("img");

        // alt="" rather than alt="@Movie.T": the title is visible text in the same tile, so a description
        // here would announce it twice. PRESENT and empty -- a missing alt makes a reader read the file
        // name, and the two look identical in a browser.
        Assert.Equal("", img.GetAttribute("alt"));
        Assert.Equal("https://image.tmdb.org/t/p/w342/se7en.jpg", img.GetAttribute("src"));
        Assert.Equal("342", img.GetAttribute("width"));
        Assert.Equal("513", img.GetAttribute("height"));
        Assert.Equal("lazy", img.GetAttribute("loading"));
    }

    /// <remarks>
    /// A REGRESSION GUARD rather than coverage, and worth labeling as one: with the image emitted only
    /// inside a pattern match on a non-empty poster path, this assertion cannot fail today. It exists
    /// because the obvious "simplification" is src="@(Movie.P ?? "")", which renders broken-image chrome
    /// and in some browsers exposes the URL as text.
    /// </remarks>
    [Fact]
    public void NoImageIsEverEmittedWithAnEmptySrc()
    {
        foreach (var film in new[] { Film(), Unmatched(), Film(poster: "") })
            Assert.All(RenderTile(film).FindAll("img"),
                img => Assert.False(string.IsNullOrEmpty(img.GetAttribute("src"))));
    }

    [Fact]
    public void AnEmptyPosterPathIsTreatedAsNoPosterRatherThanAsOne()
    {
        var cut = RenderTile(Film(poster: ""));

        Assert.Empty(cut.FindAll("img"));
        Assert.Single(cut.FindAll("span.poster-placeholder"));
    }

    [Fact]
    public void TheYearIsAYearAndNotAFormattedNumber()
    {
        // N0 would render 1,995. Only the grid head's total is formatted.
        Assert.Equal("1995", RenderTile(Film(year: 1995)).Find(".tile-year").TextContent);
    }

    /// <remarks>
    /// C1. No /movies/{key} route exists and RouteAnnouncer maps only "" and "movies", so a link here
    /// would land all 1,456 tiles on the not-found page. Nothing in the tile is interactive in Part A,
    /// which is also why nothing in the grid is a tab stop.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTileRendersExactlyOneLinkAndNothingElseInteractive(bool franchised)
    {
        var root = MarkupRules.Parse(RenderTile(PlainOrFranchised(franchised)).Markup);

        AssertFranchiseRendered(root, franchised);

        // ONE anchor, and it is the whole of the tile's interactivity. The ban was on every anchor while
        // there was no /movies/{key} route to point one at; narrowed rather than deleted, as its own note
        // asked for, because what the rule is really about is that a tile is ONE target and not several.
        // Two anchors in a card -- a poster link and a title link, which is the usual way this goes wrong --
        // double the tab stops in the wall and read as two links to the same film.
        var anchor = Assert.Single(root.QuerySelectorAll("a"));

        Assert.Equal("movies/807-110", anchor.GetAttribute("href"));
        Assert.Equal(new[] { anchor }, MarkupRules.InteractiveElements(root));

        // NOTHING ELSE, and [role] stays in the list: the anchor's role is implicit and nothing in here
        // declares one. The list semantics live on the grid's ul and li, and the badge is content rather
        // than a role. If a later task does need a role in here, narrow this to the roles it is about
        // rather than deleting the assertion.
        Assert.Empty(root.QuerySelectorAll("button, input, select, textarea, [tabindex], [role]"));
    }

    /// <remarks>
    /// WHAT THE LINK IS NAMED BY, and in what order, because that is the string read on each of sixty
    /// tiles. A field moved out of the anchor, a field added to it, or the order of two of them swapped
    /// changes what a reader hears, and nothing else in the suite would catch it: the structural tests
    /// above ask where elements are and the text tests ask what each one says, and neither asks what the
    /// link as a whole announces. The poster is alt="" and contributes nothing.
    /// <para>
    /// <b>The PARTS are pinned, not one joined string, and that is a real limit rather than a style
    /// choice.</b> Razor emits these spans with no text between them at all, so <c>TextContent</c> is
    /// "Se7en19951h 50m8.4/10" -- the spaces a reader hears come from the accessible NAME algorithm, which
    /// separates each element child's contribution, and there is no accessibility tree here to compute it.
    /// Asserting a joined string would therefore be asserting a space this DOM does not contain. What this
    /// does hold is the content and the order, which is everything the algorithm is given.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheLinkIsNamedByTheFilmsOwnVisibleText()
    {
        var anchor = RenderTile(Film()).Find("a.tile-body");

        // Document order: TextInside walks the anchor's descendant text nodes in that order, and the name
        // algorithm walks the same one.
        Assert.Equal(new[] { "Se7en", "1995", "1h 50m", "8.4/10" }, TextInside(anchor));
    }

    /// <remarks>
    /// EVERY TEXT NODE IN THE ELEMENT, in document order, and deliberately no list of class names. A query
    /// that names the classes it expects cannot see an element added under a new one: the link would announce
    /// more than the assertion says it does, and the assertion would go on passing.
    /// </remarks>
    private static string[] TextInside(IElement element) =>
        [.. element.Descendants<IText>().Select(t => t.Text.Trim()).Where(t => t.Length > 0)];

    /// <summary>A film the owner has filed under a franchise whose name is different from its title.</summary>
    private static MovieRecord Franchised() =>
        Film(title: "The Fellowship of the Ring", year: 2001) with { Fr = "The Lord of the Rings" };

    /// <remarks>
    /// The franchise is a branch of the markup, so a rule about what the tile must NOT carry has to be read
    /// with that branch rendered as well as without it.
    /// </remarks>
    private static MovieRecord PlainOrFranchised(bool franchised) =>
        franchised ? Film() with { Fr = "The Lord of the Rings" } : Film();

    private static void AssertFranchiseRendered(IElement root, bool franchised) =>
        Assert.Equal(franchised ? 1 : 0, root.QuerySelectorAll(".tile-franchise").Length);

    [Fact]
    public void AFranchiseIsNamedByTheLinkStraightAfterTheTitle()
    {
        var anchor = RenderTile(Franchised()).Find("a.tile-body");

        Assert.Equal(
            new[] { "The Fellowship of the Ring", "The Lord of the Rings", "2001", "1h 50m", "8.4/10" },
            TextInside(anchor));
    }

    /// <remarks>
    /// UNDER THE TITLE, which is where the owner asked for it, and so not a fact in <c>.tile-meta</c>, whose
    /// spans are nowrap: right for "1h 50m" and an overflow for a long franchise name. aria-hidden is asserted
    /// absent because it would take the words out of the link's name while leaving every text assertion green.
    /// </remarks>
    [Fact]
    public void TheFranchiseSitsDirectlyUnderTheTitleInsideTheLink()
    {
        var cut = RenderTile(Franchised());
        var anchor = cut.Find("a.tile-body");

        var franchise = cut.Find(".tile-title").NextElementSibling;

        Assert.NotNull(franchise);
        Assert.Equal("span", franchise.LocalName);
        Assert.Equal("tile-franchise", franchise.ClassName);
        Assert.Equal("The Lord of the Rings", franchise.TextContent);
        Assert.Equal(anchor, franchise.ParentElement);
        Assert.False(franchise.HasAttribute("aria-hidden"));
        Assert.Empty(cut.FindAll(".tile-meta .tile-franchise"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void AFilmWithNoFranchiseRendersNoFranchiseElementAtAll(string? franchise)
    {
        var cut = RenderTile(Film() with { Fr = franchise });

        Assert.Empty(cut.FindAll(".tile-franchise"));
        Assert.Equal("tile-year", cut.Find(".tile-title").NextElementSibling?.ClassName);
    }

    /// <remarks>
    /// A degraded record has fewer parts, and the name must still be the film: no year, no rating, and the
    /// badge OUTSIDE the anchor, which is what
    /// <c>DegradedRecordTests.TheBadgeIsASiblingOfTheTextBlockAndNeverInsideIt</c> pins from the other
    /// side. "An Unlisted Film, 1h 41m" and never "An Unlisted Film, 1h 41m, Not matched". No published
    /// record is this shape today -- <c>Unmatched()</c> carries the measurement and its date, and nothing
    /// asserts it -- and the first one to arrive must still be named by what the record actually has.
    /// </remarks>
    [Fact]
    public void AnUnmatchedFilmsLinkIsNamedByWhatTheRecordActuallyHas()
    {
        var cut = RenderTile(Unmatched());
        var anchor = cut.Find("a.tile-body");

        Assert.Equal(new[] { "An Unlisted Film", "1h 41m" }, TextInside(anchor));

        // The badge exists and is NOT in the name. Without this the assertion above would also pass over a
        // tile that had stopped rendering a badge at all, which is a different defect wearing the same green.
        Assert.Equal("Not matched", cut.Find(".badge").TextContent.Trim());
        Assert.Empty(anchor.QuerySelectorAll(".badge"));
    }

    /// <remarks>
    /// The slot's POSITION is the requirement, not its contents. Part B wraps <c>.tile-body</c> -- and
    /// nothing else -- in an anchor, so anything the slot holds has to be outside that element: a
    /// <c>&lt;button&gt;</c> inside an <c>&lt;a&gt;</c> is invalid and unusable. Fixing this later means
    /// moving markup that Task 7 will already have built against.
    /// </remarks>
    [Fact]
    public void ActionSlotContentIsASiblingOfTheTextBlockAndNeverInsideIt()
    {
        var cut = Render<PosterTile>(p => p
            .Add(x => x.Tile, TileView.ForFilm(Film(), own: null))
            .Add(x => x.ActionSlot, "<button type=\"button\" id=\"fav\">Favorite</button>"));

        var slotted = cut.Find("#fav");
        var body = cut.Find(".tile-body");

        Assert.False(body.Contains(slotted), "the slot's content is inside .tile-body, which is what Part "
                                             + "B's anchor will wrap -- a button inside an anchor.");
        Assert.Equal(cut.Find(".tile"), slotted.ParentElement);
        Assert.Equal(cut.Find(".tile"), body.ParentElement);
    }

    /// <remarks>
    /// <b>THIS REPLACED A RULE THAT HAD EXPIRED.</b> It used to assert that the slot was empty and that the
    /// tile had no control of its own, which was true of Part A and is now true of nothing the app renders:
    /// both walls fill the slot. A test asserting the old shape would have gone on passing for ever,
    /// because it rendered the tile WITHOUT a slot -- so the assertion is inverted rather than deleted, and
    /// it is read over the tile the walls really draw.
    /// <para>
    /// A CONFIDENT film, so the badge is absent and the count is exact: the body and the control, and the
    /// control OUTSIDE the body because .tile-body is the anchor -- a button inside an anchor is invalid
    /// markup and unusable with a keyboard. <c>DegradedRecordTests.AConfidentTileRendersNoBadgeAtAll</c>
    /// reads the badge's absence from the other side.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheTileNowCarriesOneControlOfItsOwnAndItIsOutsideTheLink()
    {
        var cut = RenderStarredTile(Film());

        Assert.Equal(["tile-body", "tile-fav"], cut.FindAll(".tile > *").Select(e => e.ClassName));
        Assert.Empty(cut.Find("a.tile-body").QuerySelectorAll("button"));
        Assert.Equal("Favorite, Se7en, 1995", cut.Find("button.tile-fav").TextContent.Trim());
    }

    /// <remarks>
    /// No label on the tile, deliberately: the visible title IS the name, and an aria-label would let the
    /// two diverge. There is also nothing here for a label to name -- the tile is not a widget in Part A.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTileCarriesNoAuthorLabelAndNoTitleAttribute(bool franchised)
    {
        var root = MarkupRules.Parse(RenderTile(PlainOrFranchised(franchised)).Markup);

        AssertFranchiseRendered(root, franchised);

        Assert.Empty(root.QuerySelectorAll("[aria-label], [aria-labelledby], [title]"));
    }

    /// <remarks>
    /// The same rule over the tile the walls render, and this is where it earns its keep: an aria-label was
    /// the obvious way to name a star, and a tile whose body is unlabeled while the control on it carries
    /// an author label is exactly the half-measure this would have missed. The control's name is real text
    /// in a visually-hidden span instead.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTileWithItsControlCarriesNoAuthorLabelAndNoTitleAttributeEither(bool franchised)
    {
        var root = MarkupRules.Parse(RenderStarredTile(PlainOrFranchised(franchised)).Markup);

        AssertFranchiseRendered(root, franchised);

        Assert.Empty(root.QuerySelectorAll("[aria-label], [aria-labelledby], [title]"));
        Assert.NotNull(root.QuerySelector("button.tile-fav"));   // T1: the subject is really there
    }

    /// <remarks>
    /// C1 again, from the other side: the tile must not create an id reference the app has to resolve.
    /// EveryIdReferenceResolvesToAnIdInTheSameRender is skipped precisely because the app has no failable
    /// reference, and 1,456 tiles each carrying one would be a poor way to end that.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTileCreatesNoIdReferenceAndNoIdAtAll(bool franchised)
    {
        var root = MarkupRules.Parse(RenderTile(PlainOrFranchised(franchised)).Markup);

        AssertFranchiseRendered(root, franchised);

        Assert.Empty(MarkupRules.IdReferences(root));
        Assert.Empty(root.QuerySelectorAll("[id]"));
    }

    /// <remarks>
    /// And over the tile with its control, for the reason the label rule above gives: an
    /// aria-describedby to a line of help text, or an id to hang a label off, are the two shapes a control
    /// invites. Sixty tiles each carrying an id reference is also how
    /// <c>EveryIdReferenceResolvesToAnIdInTheSameRender</c> would stop being skipped for want of a subject
    /// and start being a real risk.
    /// </remarks>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTileWithItsControlCreatesNoIdReferenceAndNoIdAtAll(bool franchised)
    {
        var root = MarkupRules.Parse(RenderStarredTile(PlainOrFranchised(franchised)).Markup);

        AssertFranchiseRendered(root, franchised);

        Assert.Empty(MarkupRules.IdReferences(root));
        Assert.Empty(root.QuerySelectorAll("[id]"));
        Assert.NotNull(root.QuerySelector("button.tile-fav"));   // T1: the subject is really there
    }

    /// <summary>A series' summary row, every field filled so a test can vary the one it is about.</summary>
    private static ShowSummary Show(int seasons = 3, int owned = 21, int total = 24) =>
        new(1396, "Breaking Bad", "breaking-bad", "/bb.jpg", 2008, "TV-14", seasons, owned, total, 0.95);

    private IRenderedComponent<PosterTile> RenderShowTile(ShowSummary show, int? own = null) =>
        Render<PosterTile>(p => p.Add(x => x.Tile, TileView.ForShow(show, own)));

    private static string[] CaptionClasses(IRenderedComponent<PosterTile> cut) =>
        [.. cut.FindAll(".tile-meta > span").Select(e => e.ClassName ?? "")];

    /// <remarks>
    /// The word "Rated" is TEXT and never an attribute. A bare "R" in a row of unlabelled caption facts
    /// leaves its meaning to position alone -- SC 1.3.1 -- and the tile is forbidden a title or an
    /// aria-label to carry it in. The same ruling FilmText already records for "/10".
    /// </remarks>
    [Fact]
    public void ARatedFilmShowsItsCertificationAsTextInTheCaption()
    {
        var cut = RenderTile(Film() with { Cert = "R", CertChecked = true });

        Assert.Equal("Rated R", cut.Find(".tile-cert").TextContent);
        Assert.Empty(cut.FindAll("[aria-label], [aria-labelledby], [title]"));
    }

    /// <remarks>
    /// Null with CertChecked true is "TMDB carries none"; null with CertChecked null is "nothing has
    /// looked yet". Both, and an empty or blank token, render NO fact at all: no span, no placeholder.
    /// The assertion reads <c>.tile-meta</c> and not the whole markup, so a fixture title containing
    /// "Rated" could not fail it falsely.
    /// </remarks>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, null)]
    [InlineData("", true)]
    [InlineData(" ", true)]
    public void AFilmWithNoCertificationShowsNoRatingFactAtAll(string? cert, bool? wasChecked)
    {
        var cut = RenderTile(Film() with { Cert = cert, CertChecked = wasChecked });

        Assert.Empty(cut.FindAll(".tile-cert"));
        Assert.DoesNotContain("Rated", cut.Find(".tile-meta").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The fact goes INSIDE the anchor, with the runtime and the score. Outside it would be a fact the
    /// title's own link does not carry, invisible to a reader working the wall through a links list.
    /// </remarks>
    [Fact]
    public void TheCertificationIsInsideTheLinkAndNotASiblingBadge()
    {
        var cut = RenderTile(Film() with { Cert = "PG-13", CertChecked = true });
        var body = cut.Find("a.tile-body");

        Assert.NotNull(body.QuerySelector(".tile-cert"));
        Assert.Empty(cut.FindAll(".tile > .tile-cert"));
        Assert.Contains("Rated PG-13", body.TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// One construction for every token: "Rated " and the token as fetched. "NR" is a value TMDB sent and
    /// "ZZ" is in neither vocabulary; both are shown, because the page reports what the source says.
    /// </remarks>
    [Theory]
    [InlineData("R")]
    [InlineData("PG-13")]
    [InlineData("NR")]
    [InlineData("ZZ")]
    public void EveryTokenIsShownAsFetchedWithNoVocabularyLookup(string token)
    {
        var cut = RenderTile(Film() with { Cert = token, CertChecked = true });

        Assert.Equal("Rated " + token, cut.Find(".tile-cert").TextContent);
    }

    /// <remarks>
    /// The SEQUENCE, not mere presence: after the vote, so the "/10" closes the score and "Rated" opens a
    /// new fact. A voted film with no certification and a certified film with no vote (an unmatched one)
    /// each keep the facts they have, in order.
    /// </remarks>
    [Fact]
    public void TheCaptionReadsRuntimeThenVoteThenCertification()
    {
        Assert.Equal(["tile-runtime", "tile-rating", "tile-cert"],
            CaptionClasses(RenderTile(Film() with { Cert = "R", CertChecked = true })));
        Assert.Equal(["tile-runtime", "tile-rating"], CaptionClasses(RenderTile(Film())));
        Assert.Equal(["tile-runtime", "tile-cert"],
            CaptionClasses(RenderTile(Film() with { Vote = 0d, Cert = "R", CertChecked = true })));
    }

    /// <remarks>
    /// The existing exact-children assertion renders an uncertified film, so it could not see a fact that
    /// escaped the anchor. This is the same assertion over a CERTIFIED tile: the sibling slot stays the
    /// body and the control and nothing else.
    /// </remarks>
    [Fact]
    public void ACertifiedTileStillHasOnlyTheBodyAndTheControlAsChildren()
    {
        var cut = RenderStarredTile(Film() with { Cert = "R", CertChecked = true });

        Assert.Equal(["tile-body", "tile-fav"], cut.FindAll(".tile > *").Select(e => e.ClassName));
        Assert.NotNull(cut.Find("a.tile-body").QuerySelector(".tile-cert"));
    }

    [Fact]
    public void ASeriesTileCarriesItsOwnVocabularyTheSameWay()
    {
        var cut = RenderShowTile(Show() with { Cert = "TV-MA", CertChecked = true });

        Assert.Equal("Rated TV-MA", cut.Find(".tile-cert").TextContent);
        Assert.Equal(["tile-seasons", "tile-episodes", "tile-cert"], CaptionClasses(cut));
        Assert.NotNull(cut.Find("a.tile-body").QuerySelector(".tile-cert"));
    }

    /// <remarks>
    /// The series factory has its OWN guard, so it needs its own coverage: dropping it fails nothing the
    /// film tests can see.
    /// </remarks>
    [Theory]
    [InlineData(null, true)]
    [InlineData(null, null)]
    [InlineData("", true)]
    [InlineData(" ", true)]
    public void ASeriesWithNoCertificationShowsNoRatingFactAtAll(string? cert, bool? wasChecked)
    {
        var cut = RenderShowTile(Show() with { Cert = cert, CertChecked = wasChecked });

        Assert.Empty(cut.FindAll(".tile-cert"));
        Assert.DoesNotContain("Rated", cut.Find(".tile-meta").TextContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("NR")]
    [InlineData("R")]   // a film token on a series stays as fetched; no vocabulary is checked per wall
    [InlineData("ZZ")]
    public void ASeriesShowsAnyTokenAsFetched(string token)
    {
        var cut = RenderShowTile(Show() with { Cert = token, CertChecked = true });

        Assert.Equal("Rated " + token, cut.Find(".tile-cert").TextContent);
    }

    /// <remarks>
    /// A series with no numbered season: an episode count and a certification, no seasons fact. MEASURED on
    /// 2026-12-24 against <c>src/MovieLibrary.Web/wwwroot/data/shows.json</c>, 5 of the 122 series are that
    /// shape. Nothing here asserts either number and both move with the sheet.
    /// </remarks>
    [Fact]
    public void ASeriesWithNoNumberedSeasonShowsEpisodesAndCertificationOnly()
    {
        var cut = RenderShowTile(Show(seasons: 0) with { Cert = "TV-MA", CertChecked = true });

        Assert.Equal(["tile-episodes", "tile-cert"], CaptionClasses(cut));
        Assert.Equal("Rated TV-MA", cut.Find(".tile-cert").TextContent);
    }

    // ================================================================ the owner's own score

    /// <summary>
    /// A film the owner has scored shows HIS number, and the text says whose number it is.
    /// </summary>
    /// <remarks>
    /// <b>THE WORD "Your" IS CONFORMANCE RATHER THAN COPY, AND NO AXE RULE CAN CATCH ITS ABSENCE.
    /// Assertions like this one are the whole of the protection.</b> His score is painted
    /// <c>var(--accent)</c> while TMDB's keeps the caption's inherited <c>--dim</c>, so across a wall of
    /// sixty tiles the COLOUR would otherwise be the only visual means telling two different quantities
    /// apart -- SC 1.4.1 Use of Color, Level A, below the AA bar this project is held to. Under
    /// <c>forced-colors: active</c> both tokens flatten to the same system colour, so there the gold is gone
    /// outright and the word is the only cue left. This test is where that reason is written down, and NOT
    /// the only assertion holding the literal: several more below do, <c>FavoritesOnTheWallsTests</c> holds
    /// it again on each rendered wall, and since 2026-12-24 the browser gate holds it as well -- not through
    /// a rule but through the subject check named in the next paragraph, which reads the caption's exact
    /// words before it says anything about their colour. So deleting the word reddens three files, and
    /// pruning any one of them as redundant still leaves it held.
    /// <para>
    /// <b>WHY THE BROWSER GATE GOES GREEN EITHER WAY, stated precisely.</b> It is NOT that axe has no rule
    /// for SC 1.4.1 -- it has exactly one, <c>link-in-text-block</c> (tag <c>wcag141</c>, axe-core 4.14.0,
    /// the version <c>AxeBundleTests</c> pins), and this repository already leans on it where
    /// <c>StyleContractTests.AnInProseLinkIsDistinguishedByMoreThanItsColor</c> carves <c>.tile-body</c>
    /// out. That rule asks whether a link inside a block of text is distinguished by more than its colour,
    /// and nothing in it can see two caption NUMBERS told apart by colour alone. The rule that DOES run over
    /// this text is <c>color-contrast</c>, and it passes the gold at 11.92:1 on <c>--bg</c>. So the gate is
    /// green with the word and green without it, and neither state is a gate failure.
    /// </para>
    /// <para>
    /// <b>THAT WAS A CALCULATION DESCRIBED AS A READING UNTIL 2026-12-24, which is the same shape as the
    /// "30 of 1,488" count this branch has already spent two commits correcting.</b> No scanned page had ever
    /// contained a <c>.tile-own-rating</c> element: his score is browser-local, so it reaches a page only
    /// from saved state, and the A11y harness seeded a document in exactly one place -- lists only, no score,
    /// on a film page rather than a wall -- while every other scan starts with empty storage. 11.92:1 was and
    /// is correct arithmetic, recomputed and recorded in app.css's token header, but <c>color-contrast</c>
    /// had no subject of this kind to read it off.
    /// <c>UseOfColorTests.AWallScanRendersTheOwnersOwnScoreAndColorContrastMeasuresTheGold</c> now seeds a
    /// score on every third film, asserts a visible <c>.tile-own-rating</c> on the movies wall, and asserts
    /// that <c>color-contrast</c> was evaluated against that very element -- not merely that the rule had
    /// some subject, which on a page of text the first heading already satisfies. The franchise had such a
    /// subject check from the start (<c>ReflowTests</c>); the one new element with a colour of its own did
    /// not, and that was the asymmetry.
    /// </para>
    /// <para>
    /// "Your" and not "My": <c>PreferenceStore</c> is browser-local, so the score a reader sees on the
    /// public deploy is their own, and <c>RatingChoice.razor</c>'s legend already calls this number "Your
    /// rating out of 10" (SC 3.2.4 Consistent Identification).
    /// </para>
    /// <para>
    /// "/10" is part of the text for the reason <c>FilmText.Rating</c> already records: a bare number among
    /// unlabelled caption facts leaves its meaning to position alone, SC 1.3.1, and the tile is forbidden a
    /// title or an aria-label to carry it in.
    /// </para>
    /// </remarks>
    [Theory]
    [InlineData(8, "Your 8/10")]
    [InlineData(10, "Your 10/10")]     // the longest form, at 10 characters against the caption's measured 17
    [InlineData(1, "Your 1/10")]
    public void HisOwnScoreSaysWhoseScoreItIsAndNotMerelyWhatItIs(int score, string expected)
    {
        var cut = RenderTile(Film(), own: score);

        Assert.Equal(expected, cut.Find(".tile-own-rating").TextContent);
    }

    /// <remarks>
    /// <b>A STORED 0 IS A SCORE HE GAVE, AND THE GUARD THAT DROPS IT IS ONE CHARACTER AWAY AND ALREADY IN
    /// THE FILE.</b> <c>TitlePreference.MinRating</c> is 0 and <c>MaxRating</c> is 10 -- he chose TMDB's own
    /// units so the two numbers compare, which leaves no value free to mean "unrated" -- and
    /// <c>PreferenceStoreTests.AScoreOfZeroIsAScoreAndIsNotTheSameAsNoScore</c> pins that a stored zero
    /// round-trips. The on-screen control offers 1 to 10, but a stored 0 still loads.
    /// <para>
    /// So the fact is guarded on PRESENCE. <c>own &gt; 0</c> would be the <c>film.Vote &gt; 0d</c> guard two
    /// lines above it in <c>TileView.ForFilm</c>, where it is correct for the opposite reason: TMDB's 0d is
    /// a sentinel meaning nobody looked the film up, while his 0 is him saying the film was worth nothing.
    /// Two adjacent guards, opposite rules, one character apart. Without this test that inversion drops a
    /// real score and nothing goes red.
    /// </para>
    /// </remarks>
    [Fact]
    public void AStoredZeroIsAScoreHeGaveAndIsRenderedAsOne()
    {
        var cut = RenderTile(Film(), own: 0);

        Assert.Equal("Your 0/10", cut.Find(".tile-own-rating").TextContent);
    }

    /// <remarks>
    /// REPLACEMENT, ASSERTED FROM BOTH SIDES, because he asked for his rating to BE "the one appearing in
    /// the tile" and not for a second number beside TMDB's. The fixture's <c>Vote</c> is 8.4, so TMDB's fact
    /// is the one that would render here -- a fixture without it would make the absence below inert. The
    /// last assertion reads the caption rather than the markup, so the number cannot simply have moved to
    /// another class.
    /// </remarks>
    [Fact]
    public void HisScoreReplacesTmdbsRatherThanJoiningIt()
    {
        var cut = RenderTile(Film(), own: 8);

        Assert.Equal("Your 8/10", cut.Find(".tile-own-rating").TextContent);
        Assert.Empty(cut.FindAll(".tile-rating"));
        Assert.DoesNotContain("8.4", cut.Find(".tile-meta").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The other end of the same rule: a film he has NOT scored is the tile exactly as it was before this
    /// task, TMDB's number included. Asserted because the obvious wrong fix -- rendering his fact always and
    /// leaving it empty -- would pass every assertion about a rated tile.
    /// </remarks>
    [Fact]
    public void AFilmHeHasNotScoredKeepsTmdbsNumberAndSaysNothingAboutHim()
    {
        var cut = RenderTile(Film(), own: null);

        Assert.Empty(cut.FindAll(".tile-own-rating"));
        Assert.Equal("8.4/10", cut.Find(".tile-rating").TextContent);
        Assert.DoesNotContain("Your", cut.Find(".tile-meta").TextContent, StringComparison.Ordinal);
    }

    /// <remarks>
    /// The sibling of <see cref="AnUnmatchedRecordStillRendersItsTitleAndNothingElsePretendsToExist"/>'s
    /// <c>.tile-rating</c> absence. An unmatched film he has rated must still show his score: <c>Vote</c> is
    /// 0d there, so TMDB's fact is correctly absent, and the two absences have nothing to do with each
    /// other. These are the records the wall exists to surface, and his score may be the only number on one.
    /// </remarks>
    [Fact]
    public void AnUnmatchedFilmHeHasScoredStillShowsHisScore()
    {
        var cut = RenderTile(Unmatched(), own: 7);

        Assert.Equal("Your 7/10", cut.Find(".tile-own-rating").TextContent);
        Assert.Empty(cut.FindAll(".tile-rating"));
        Assert.Equal(["tile-runtime", "tile-own-rating"], CaptionClasses(cut));
    }

    /// <remarks>
    /// <b>FOUR CAPTION FACTS ON A RATED SERIES TILE, which the owner weighed and accepted on
    /// 2026-12-23.</b> <c>ForShow</c> has no rating fact to replace, so his score is an addition here rather
    /// than a substitution, and the cost is a longer accessible name on each of sixty tiles.
    /// <para>
    /// THE POSITION IS THE SAME LEARNABLE RULE ON BOTH WALLS -- his score is the fact immediately before the
    /// certification -- which is what <c>TileView</c>'s own remarks give as the reason one component serves
    /// both walls (SC 3.2.3, SC 3.2.4). The SEQUENCE is asserted and not mere presence: a caption whose
    /// order moved would pass every text assertion in this file.
    /// </para>
    /// </remarks>
    [Fact]
    public void ARatedSeriesTileCarriesFourFactsAndHisScoreSitsBeforeTheCertification()
    {
        var cut = RenderShowTile(Show() with { Cert = "TV-14", CertChecked = true }, own: 9);

        Assert.Equal(["tile-seasons", "tile-episodes", "tile-own-rating", "tile-cert"], CaptionClasses(cut));
        Assert.Equal("Your 9/10", cut.Find(".tile-own-rating").TextContent);
    }

    /// <remarks>
    /// A series he has not scored keeps the three facts it had, so the fourth cannot arrive as an empty span
    /// on every tile in the library.
    /// </remarks>
    [Fact]
    public void ASeriesHeHasNotScoredKeepsTheThreeFactsItHad()
    {
        var cut = RenderShowTile(Show() with { Cert = "TV-14", CertChecked = true }, own: null);

        Assert.Equal(["tile-seasons", "tile-episodes", "tile-cert"], CaptionClasses(cut));
        Assert.Empty(cut.FindAll(".tile-own-rating"));
    }

    /// <remarks>
    /// WHAT THE LINK IS NAMED BY once his score is in it, on both walls -- the string read on each of sixty
    /// tiles, which is the cost the four-fact decision was weighed against. His score takes the slot TMDB's
    /// number held on a film, and the slot before the certification on a series, so a reader who has learned
    /// one wall has learned the other. The parts and not a joined string, for the reason
    /// <see cref="TheLinkIsNamedByTheFilmsOwnVisibleText"/> records in full: this DOM contains no spaces
    /// between the spans.
    /// </remarks>
    [Fact]
    public void HisScoreIsReadAsPartOfTheLinksNameOnBothWalls()
    {
        var film = RenderTile(Film() with { Cert = "R", CertChecked = true }, own: 8).Find("a.tile-body");

        Assert.Equal(new[] { "Se7en", "1995", "1h 50m", "Your 8/10", "Rated R" }, TextInside(film));

        var series = RenderShowTile(Show() with { Cert = "TV-14", CertChecked = true }, own: 9)
            .Find("a.tile-body");

        Assert.Equal(
            new[] { "Breaking Bad", "2008", "3 seasons", "21 of 24 episodes", "Your 9/10", "Rated TV-14" },
            TextInside(series));
    }

    /// <remarks>
    /// The fact is a CAPTION fact, inside <c>.tile-meta</c> and so inside the anchor, exactly as the
    /// certification is. Outside the anchor it would be a number the title's own link does not carry,
    /// invisible to a reader working the wall through a links list -- and it would break this file's pin of
    /// <c>.tile &gt; *</c>, which is read here over the tile the walls really draw, star and all.
    /// </remarks>
    [Fact]
    public void HisScoreIsACaptionFactInsideTheLinkAndNeverASiblingOfTheBody()
    {
        var cut = RenderStarredTile(Film(), own: 8);

        Assert.Equal(["tile-body", "tile-fav"], cut.FindAll(".tile > *").Select(e => e.ClassName));
        Assert.NotNull(cut.Find("a.tile-body").QuerySelector(".tile-meta > .tile-own-rating"));
        Assert.Empty(cut.FindAll(".tile > .tile-own-rating"));
    }

    /// <remarks>
    /// No attribute carries any of this, on a rated tile as on every other. The word is visible text in the
    /// span: a hidden word would satisfy a screen reader and leave the colour-blind sighted reader with
    /// nothing, which is the SC 1.4.1 failure itself, and text living in a stylesheet could not be read
    /// here at all.
    /// </remarks>
    [Fact]
    public void ARatedTileStillCarriesNoAuthorLabelAndNoTitleAttribute()
    {
        var root = MarkupRules.Parse(RenderTile(Film(), own: 8).Markup);

        Assert.NotNull(root.QuerySelector(".tile-own-rating"));   // T1: the subject is really there
        Assert.Empty(root.QuerySelectorAll("[aria-label], [aria-labelledby], [title]"));
    }
}
