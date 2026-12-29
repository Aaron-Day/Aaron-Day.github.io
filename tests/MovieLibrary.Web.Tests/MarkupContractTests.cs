using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components.Web;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The bUnit half of the accessibility gate: the proven rules in <see cref="MarkupRules"/> applied to the
/// real app, at every address a visitor can reach, and to the host page.
/// <para>
/// Rendered through <c>App</c>, not component by component. A routable component on its own contains
/// almost nothing -- the skip link, the nav, the landmarks and the live regions all live in MainLayout and
/// NavMenu, and the app's aria-controls is drawn by ListChoices on a record page -- and that is the difference
/// between five contracts with something to check and two. index.html is scanned as well, because it holds the TMDB
/// logo, the Dismiss button, the Reload control and the static title, and until now no contract touched any of it.
/// </para>
/// <para>
/// WHY A GREEN TEST HERE IS NOT AUTOMATICALLY A COVERED ONE. Even through App, several of these rules loop
/// over element sets that can be small or empty. The image and control subject sets are measured in
/// TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup; no number is repeated here, because a remark
/// that repeats one goes on describing coverage nobody has re-counted. There is
/// no positive tabindex anywhere. (It also said "and no id reference this gate can fail on at all" until Task 8, whose
/// filter labels are the first.) A loop over an empty
/// collection PASSES and reads in the output exactly like a rule that checked something, and the usual
/// proof -- break an assertion, watch it fail, restore it -- cannot tell the difference, because the
/// mutation passes too. So: every rule here asserts its own subject set is non-empty, and the rules whose
/// subjects do not exist yet are marked Skip by hand with the task that will create them, each with a live guard
/// beside it that fails the day they appear. There were three; the id-reference rule went live with Task 8, which
/// is what its guard said would happen, and two remain. A skipped test reads as not covered. A green one
/// reads as covered. The logic of every rule, including the skipped ones, is proven in
/// MarkupRuleTests against markup written for the purpose.
/// </para>
/// <para>
/// AND NON-EMPTY MUST MEAN NON-EMPTY AFTER THE RULE'S OWN EXEMPTIONS. A subject set that is entirely
/// carved out is not coverage. The count has to be of what the rule can actually fail on, not of what it
/// looked at, and where a rule has a carve-out the rule and the count share one predicate rather than each
/// keeping its own idea of the subject set -- MarkupRules.IsExemptCollapsedControls and
/// MarkupRules.FailableIdReferences are that shape, and a new rule with an exemption follows it.
/// The id-reference contract below is the worked example and the reason this paragraph exists: it counted
/// four aria-controls references and reported itself covered while every one of the four sat inside axe's
/// collapsed-control carve-out, so the id they pointed at (the nav drawer's, since removed) could have been
/// renamed, the reference left dangling, and nothing anywhere would have gone red.
/// </para>
/// <para>
/// xunit 2.9.3 has no Assert.Skip. It is a v3 API; Xunit.Sdk.SkipException ships in the shared assert
/// library but the v2 engine reports a throw of it as a failure, which was verified rather than assumed.
/// Hence Skip on the attribute plus a guard, which is strictly better in one way: the guard says in words
/// when the skip has expired.
/// </para>
/// <para>
/// What none of this can prove: anything that needs layout, focus or a real accessibility tree -- contrast,
/// focus order as experienced, whether .visually-hidden-focusable really becomes visible on focus, whether
/// a reader announces any of it. That is Task 4b, over the same markup, with axe and a browser.
/// </para>
/// </summary>
public class MarkupContractTests
{
    private sealed record Scope(string Where, IElement Root);

    /// <summary>
    /// Rendered once for the whole class. Each scope gets its own context -- one router per render, one
    /// render per scope -- so that no two live routers react to each other's navigation, and the markup is
    /// re-parsed into a standalone document so nothing here outlives the context it came from.
    /// <para>
    /// BEYOND THE DISCOVERED ADDRESSES THERE ARE THREE MORE SCOPES, and no ordinal is given for them: this
    /// block numbered them "a sixth" and "a seventh" from a route set that has since grown, and an
    /// ordinal written here goes stale the next time a page gets a route. What a reader should check is
    /// <see cref="TheContractsRunOverEveryAddressTheSiteServes"/>, which asserts the three and the host
    /// page as "addresses + 3" and "addresses + 4" and so cannot go stale when an address is added.
    /// </para>
    /// <para>
    /// THE FIRST IS THE MOVIES PAGE WITH A FAILED CATALOG FETCH. Since Task 5 the app's markup
    /// depends on a fetch outcome, and the Try again button exists in no other render -- so without this
    /// scope every rule below would be checking a control that only ever appears in the one state nothing
    /// looks at. The loading state adds no element these rules can fail on, so it has no scope of its own.
    /// </para>
    /// <para>
    /// THE SECOND IS THE WHOLE OF THE FILM DETAIL PAGE'S COVERAGE HERE. The discovered address for
    /// <c>/movies/{Key}</c> is <c>AddressOf</c>'s <c>/movies/1</c>, and "1" is not a key in
    /// <c>AnnouncerTestExtensions</c>'s catalog -- so that scope renders the NOT-FOUND state, which has no
    /// image, no description list and no heading below the first in it. Left at that, every rule below would
    /// have read as covering the detail page while covering the one state that has almost no markup. This
    /// scope renders the page at a real key, on the one fixture film that carries a backdrop, a poster, an
    /// overview, a tagline, a cast with and without photos, a collection, a purchase note and the owner's own
    /// extra fields. Both states are therefore in front of every rule, which is the point.
    /// </para>
    /// <para>
    /// THE THIRD IS THE SERIES PAGE, for exactly the same reason: <c>AddressOf</c> fills
    /// <c>/tv/{Slug}</c> as <c>/tv/1</c>, which is no series in the fixture catalog, so the discovered
    /// scope renders the not-found state there too. This one renders a real series -- seasons, a bucket of
    /// unmatched rows, episode links, the details list -- so the rules below see the markup the series page
    /// actually serves and not just the state it falls back to.
    /// </para>
    /// <para>
    /// <b>WHAT THESE SCOPES REACH OF THE CONTENT RATING, STATE BY STATE, AND WHAT THEY DO NOT.</b> The WALLS
    /// ("/", "/movies" and "/tv") now render all three states between their fixtures' records: a certified
    /// title (a <c>.tile-cert</c> fact on its tile and a token option in the Content rating group), a
    /// checked-and-nothing-found title (no tile fact, but the "No content rating on TMDB" option) and
    /// never-checked ones (neither). So every shared rule here runs over the group's checkboxes and labels and
    /// over a tile carrying the fact. The two DETAIL pages are still reached only in the never-checked state:
    /// neither detail fixture carries a rating, so a rated or checked-none Content rating row is in front of no
    /// shared rule, and the bespoke tests in <c>FilmDetailTests</c> and <c>ShowDetailTests</c> are what cover
    /// those two. And nothing here reaches a CHECKED box, an off-scale token, or the group's long-label case:
    /// a bUnit render has no layout, so what a long token does to the wall is the browser gate's.
    /// </para>
    /// </summary>
    private static readonly Lazy<IReadOnlyList<Scope>> RouteScopes = new(() =>
        AppUnderTest.Addresses()
            .Select(address => Rendered(address, CatalogOutcome.Ready, "the app at " + address))
            .Append(Rendered("/movies", CatalogOutcome.Failed,
                             "the app at /movies with a failed catalog fetch"))
            .Append(Rendered(AnnouncerTestExtensions.FilmAddress, CatalogOutcome.Ready,
                             "the app at " + AnnouncerTestExtensions.FilmAddress + ", on a film that "
                             + "carries every field a detail page can render except a fetched content rating: its "
                             + "Content rating row is in the never-checked state, the only one these contracts reach"))
            .Append(Rendered(AnnouncerTestExtensions.ShowAddress, CatalogOutcome.Ready,
                             "the app at " + AnnouncerTestExtensions.ShowAddress + ", on a series that "
                             + "carries every field a series page can render except a fetched content rating: its "
                             + "Content rating row is in the never-checked state, the only one these contracts reach"))
            .ToList());

    private static Scope Rendered(string address, CatalogOutcome catalog, string where)
    {
        using var context = new BunitContext();
        context.JSInterop.Mode = JSRuntimeMode.Loose;
        context.AddAnnouncer(catalog);
        return new Scope(where, MarkupRules.Parse(context.RenderAppAt(address).Markup));
    }

    /// <summary>
    /// The host page is a separate scope rather than being spliced into #app, and that is a real limit
    /// rather than laziness: at runtime Blazor REPLACES the children of #app, so the boot status and the
    /// spinner never coexist with the app's markup -- but #blazor-error-ui and footer.attribution do.
    /// Treating them separately therefore slightly under-approximates the live page. Checking the two
    /// together needs the page as the browser assembles it, which is Task 4b.
    /// </summary>
    private static IReadOnlyList<Scope> EveryScope() =>
        RouteScopes.Value.Append(new Scope("the host page index.html", HostPage.Doc.Body!)).ToList();

    private static IReadOnlyList<Scope> RouteOnlyScopes() => RouteScopes.Value;

    /// <summary>
    /// Every reflective contract runs this first. A rule driven from a route set that silently shrank to
    /// nothing -- a renamed attribute, a reflection walk that stopped matching -- would pass while
    /// visiting no page at all.
    /// </summary>
    private static void TheRouteSetIsWhatItShouldBe()
    {
        var addresses = AppUnderTest.Addresses();

        // The count is asserted FIRST on purpose. It is the failure mode worth a sentence -- a reflection
        // walk that stopped matching -- and behind the exact-array comparison its message was unreachable,
        // because any shortfall failed the equality a line earlier. The equality still follows, and still
        // pins identity and order rather than merely the number.
        Assert.True(addresses.Count >= 12,
            "The contracts discovered " + addresses.Count + " addresses. Twelve exist: \"/\" and "
            + "\"/movies\" (both Movies.razor), \"/movies/1\" (FilmDetail.razor), \"/games\" "
            + "(Games.razor), \"/games/1\" (GameDetail.razor), \"/lists\" "
            + "(Lists.razor), \"/not-found\", \"/tv\" (Tv.razor), \"/tv/1\" (ShowDetail.razor), "
            + "\"/tv/1/1\" and \"/tv/1/unknown/1\" (both EpisodeDetail.razor, which answers two routes "
            + "because an unplaced row cannot be addressed by a slot it does not have), and "
            + "an unmatched URL, which reaches NotFound by the router's NotFoundPage path rather than by "
            + "its route. AddressOf fills every route parameter with \"1\", so the four detail pages are "
            + "scanned in their not-found state here -- their loaded states are covered by their own test "
            + "files. Fewer than twelve means the reflection walk in AppUnderTest stopped finding routes, "
            + "not that the site shrank.");

        // 8 + 2 = 10 was the episode page's two routes, measured on 2026-12-15; the games wall made it 11
        // and the game's own page 12, both on 2026-12-28. Ordinal order puts
        // "/tv/1/unknown/1" BEFORE "/tv/1/1" because AddressOf fills a parameter AFTER sorting the
        // templates, and "/tv/{Slug}/unknown/{Row}" sorts first ('u' is 0x75, '{' is 0x7B). It puts
        // "/games" before "/games/1" for the plainer reason that the shorter string is a prefix of it.
        Assert.Equal(
            new[]
            {
                "/", "/games", "/games/1", "/lists", "/movies", "/movies/1", "/not-found", "/tv", "/tv/1",
                "/tv/1/unknown/1", "/tv/1/1",
                AppUnderTest.UnmatchedUrl,
            },
            addresses);
    }

    /// <summary>
    /// Asserts a rule had something to look at. The alternative -- a green test over an empty collection --
    /// is indistinguishable in the output from a rule that held, and this project has been bitten by
    /// exactly that before.
    /// </summary>
    private static void Subjects(Func<IElement, int> count, IReadOnlyList<Scope> scopes, string what, string whenItIsGone)
    {
        var total = scopes.Sum(s => count(s.Root));

        Assert.True(total > 0,
            "This rule found no " + what + " in any of " + scopes.Count + " scopes, so it looped over "
            + "nothing and passed without checking anything. " + whenItIsGone);
    }

    private static void NoViolations(
        Func<IElement, IReadOnlyList<string>> rule, IReadOnlyList<Scope> scopes, string why)
    {
        var found = scopes
            .SelectMany(s => rule(s.Root).Select(v => "  in " + s.Where + ": " + v))
            .ToList();

        Assert.True(found.Count == 0,
            why + Environment.NewLine + string.Join(Environment.NewLine, found));
    }

    // ================================================================== the contracts

    [Fact]
    public void TheContractsRunOverEveryAddressTheSiteServes()
    {
        TheRouteSetIsWhatItShouldBe();
        // The addresses, plus the movies page's failed state, a film page with a real film in it and a
        // series page with a real series in it, plus the host page.
        Assert.Equal(AppUnderTest.Addresses().Count + 3, RouteOnlyScopes().Count);
        Assert.Equal(AppUnderTest.Addresses().Count + 4, EveryScope().Count);
    }

    /// <remarks>
    /// House rule. SC 2.4.10 Section Headings is Level AAA and does not require a single h1, and SC 1.3.1
    /// asks that headings be marked up rather than counted. What earns it a place is App.razor's
    /// FocusOnNavigate selector, "#app h1": with two headings the focus move after a navigation lands on
    /// whichever is first in the DOM, and with none it does not happen at all.
    /// </remarks>
    [Fact]
    public void EveryRouteRendersExactlyOneH1()
    {
        TheRouteSetIsWhatItShouldBe();

        NoViolations(MarkupRules.ExactlyOneTopLevelHeading, RouteOnlyScopes(),
            "A route must render exactly one <h1>: FocusOnNavigate's selector is \"#app h1\", so a second "
            + "one steals the focus move after a navigation and none means it never happens.");
    }

    /// <remarks>
    /// SC 1.3.1 Info and Relationships, Level A. <b>LIVE SINCE THE DETAIL PAGE, AND IT WAS SKIPPED FOR
    /// FOUR TASKS BEFORE THAT.</b> Every route rendered exactly one heading, so there was not a single
    /// adjacent pair of headings anywhere in the app for the rule to compare: it would have passed, and it
    /// would have meant nothing. The Skip said in words that it must come off when a second heading
    /// arrived for a reason of its own, and <c>TheHeadingOrderContractIsStillSkippedForTheRightReason</c>
    /// is the guard that failed the day one did -- the detail page's Overview, Cast, Details and Additional
    /// information, which are a reader's outline of a page with four blocks in it and not markup invented
    /// to turn a test on. That guard is gone now; this is its replacement, and <c>Subjects</c> below is
    /// what keeps the rule from going quietly vacuous again if the headings ever leave.
    /// <para>
    /// The rule's logic is also proven in MarkupRuleTests, against a skipped level and against the
    /// h1-h2-h3-h2 outline it must not flag, which is what made it safe to turn on here with no doubt about
    /// whether a green result meant the outline was right or the rule was broken.
    /// </para>
    /// </remarks>
    [Fact]
    public void HeadingLevelsNeverSkipALevel()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.AdjacentHeadingPairs(s).Count, EveryScope(), "adjacent heading pair",
            "Mark this test Skip again, naming the task that will bring the headings back.");

        NoViolations(MarkupRules.HeadingLevelsNeverSkipALevel, EveryScope(),
            "A heading level skipped on the way down tells someone navigating by heading that a level "
            + "exists which does not, so the outline they build of the page is wrong.");
    }

    /// <remarks>
    /// The subject count, named and exact, which is the half <c>Subjects</c> cannot give: it only says
    /// "more than none". THIRTEEN PAIRS OVER THREE SCOPES, counted against the tree on 2026-12-22 and
    /// enumerated below rather than summarised, because a pair that goes missing is the thing this exists to
    /// report and a total cannot say which one it was.
    /// <list type="bullet">
    /// <item><b>The film with every field: five.</b> h1 "Se7en" to "Your library", then Your library to
    /// Overview, Overview to Cast, Cast to Details, and Details to Additional information. "Your library" is
    /// the hidden h2 in the poster frame and is as much a pair as the visible ones -- it is in the outline a
    /// reader navigating by heading builds, which is what this rule is about.</item>
    /// <item><b>The series with every field: four.</b> h1 "The Bureau" to "Your library", Your library to
    /// Seasons, Seasons to Details, and Details to Additional information. One fewer than the film because
    /// a series has no Cast section.</item>
    /// <item><b>The lists page: four.</b> h1 "Lists" to "Make a list", Make a list to Your lists, Your lists
    /// to Save a copy, and Save a copy to Read a copy back.</item>
    /// </list>
    /// <para>
    /// THE EPISODE SCOPES GIVE NONE, and that is the fixture rather than the page: <c>AddressOf</c> fills
    /// {Code} and {Row} with "1", so both of that page's routes are scanned in their NOT-FOUND state, which
    /// renders a heading and a sentence and no sections at all. Its Ready state has an outline -- h1 to the
    /// frame's hidden "Your library", on a PLACED episode -- and <c>EpisodeDetailTests</c> is where that is
    /// asserted, because these scopes never reach it.
    /// </para>
    /// <para>
    /// <b>THE FIGURE WAS "Three pairs" AND THE FLOOR WAS 4 UNTIL 2026-12-22, and both were wrong in ways
    /// that cancelled out.</b> The prose said three and then enumerated four, naming only the film page's
    /// visible sections and leaving out "Your library" -- so a reader could not tell whether the floor or the
    /// sentence was the error. The real figure had been more than four since the lists page went in and more
    /// again since the series page gained its sections, and every one of those pairs could have gone missing
    /// with this test green. Raise the floor in the commit that adds a section, not later.
    /// </para>
    /// </remarks>
    [Fact]
    public void TheHeadingOrderContractHasTheSubjectsTheOutlinedScopesGiveIt()
    {
        var pairs = EveryScope().Sum(s => MarkupRules.AdjacentHeadingPairs(s.Root).Count);

        Assert.True(pairs >= 13,
            "There are " + pairs + " adjacent heading pairs in the app, against the 13 measured on "
            + "2026-12-22 across three scopes: five on the film with every field (h1 to Your library, then "
            + "Overview, Cast, Details and Additional information), four on the series with every field (h1 "
            + "to Your library, then Seasons, Details and Additional information), and four on the lists "
            + "page (h1 to Make a list, then Your lists, Save a copy and Read a copy back). Fewer means a "
            + "scope has lost a section -- most likely AnnouncerTestExtensions's fixture film or series "
            + "losing a field, or the hidden Your library heading going from a record page -- and "
            + "HeadingLevelsNeverSkipALevel is then checking a shorter outline than it reads as checking.");
    }

    /// <remarks>
    /// SC 2.4.2 Page Titled, Level A. Deliberately NOT a presence check. index.html carries a static
    /// &lt;title&gt;Aaron's library&lt;/title&gt;, so a page that forgets PageTitle entirely still has
    /// a title and a presence check goes green over a route that never describes itself. This asserts the
    /// title is non-empty, names the site, and is not the bare host-page title.
    /// It does not subsume PageTests.NotFoundSetsTheDocumentTitle or
    /// PageTests.MoviesSetsTheDocumentTitleInItsFirstRender, which assert the exact strings. Those stay.
    /// </remarks>
    [Fact]
    public void EveryRouteSetsADocumentTitleOfItsOwn()
    {
        TheRouteSetIsWhatItShouldBe();

        var hostTitle = HostPage.Doc.Title;
        Assert.False(string.IsNullOrWhiteSpace(hostTitle),
            "index.html has no static title, so this contract cannot tell a route's own title from the "
            + "host page's and the check below would be weaker than it reads.");

        foreach (var address in AppUnderTest.Addresses())
        {
            using var context = new BunitContext();
            context.JSInterop.Mode = JSRuntimeMode.Loose;
            context.AddAnnouncer();

            var head = context.Render<HeadOutlet>();
            context.RenderAppAt(address);
            head.WaitForAssertion(() => Assert.NotEmpty(head.FindAll("title")));

            var title = head.Find("title").TextContent;
            var problems = MarkupRules.TitleDescribesTheRouteItself(title, hostTitle);

            Assert.True(problems.Count == 0,
                "At " + address + ": " + string.Join(" ", problems) + " A document title is the first "
                + "thing a screen reader says on arrival and the only label a tab, a window list and a "
                + "history entry get.");
        }
    }

    /// <remarks>
    /// SC 1.1.1 Non-text Content, Level A. Asserted over three images: the TMDB logo in index.html, plus
    /// one tile poster on each of the two Ready scopes since Task 6.
    /// TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup is where that number is measured and where a
    /// shortfall is explained, and it is the test to read before trusting this one -- until Task 6 landed
    /// the logo was the only subject here, and this remark claimed the posters as future work while the
    /// stub catalog carried no poster path for them to come from.
    /// alt="" is correct on all three and is what the rule accepts -- it prunes a
    /// decorative image from the accessibility tree, which is right because the sentence beside the logo
    /// already names TMDB and the tile's own title is visible text beside the poster. A MISSING alt is the
    /// defect, and the two are indistinguishable in a browser.
    /// </remarks>
    [Fact]
    public void EveryImgHasAnAltAttributeEvenIfEmpty()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.Images(s).Count, EveryScope(), "<img>",
            "Mark this test Skip, naming the task that adds the next image.");

        NoViolations(MarkupRules.EveryImageHasAnAltAttribute, EveryScope(),
            "An <img> with no alt attribute at all makes a screen reader fall back to announcing the file "
            + "name. Decorative images need alt=\"\", which is not the same as leaving it out.");
    }

    /// <remarks>
    /// House rule, and about layout shift rather than accessibility -- no WCAG criterion requires it. It is
    /// here because app.css's .attribution img rule depends on those attributes existing: it fixes exactly
    /// one axis and relies on the user agent deriving the aspect ratio from the attributes, and the comment
    /// there says so. A reflow during load is worst for someone tracking a focus ring, but no criterion
    /// says that either, so the rule says house rule in its own remarks.
    /// Same three subjects as the alt rule above, and the same place to check them:
    /// TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup.
    /// </remarks>
    [Fact]
    public void EveryImgHasExplicitWidthAndHeight()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.Images(s).Count, EveryScope(), "<img>",
            "Mark this test Skip, naming the task that adds the next image.");

        NoViolations(MarkupRules.EveryImageHasExplicitWidthAndHeight, EveryScope(),
            "Without valid integer width and height attributes the user agent cannot reserve the box "
            + "before the image arrives, and app.css's .attribution img rule sets only one axis because it "
            + "relies on the ratio being derived from them.");
    }

    /// <remarks>
    /// SC 4.1.2 Name, Role, Value, Level A. Asserted over every leaf widget in every scope. The subject set is
    /// measured, and a shortfall explained, in TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup; no
    /// number is repeated here, because a remark that repeats one goes on describing coverage nobody has
    /// re-counted.
    /// Framed as nested focusable WIDGET ROLES, which is how axe
    /// frames it and therefore how Task 4b will behave. The implicit-label pattern, summary inside details
    /// and an anchor in media fallback content are carved out by name and proven in MarkupRuleTests;
    /// composite roles are deliberately outside the rule, because a listbox or a tablist legitimately owns
    /// focusable children and flagging those would make the gate cry wolf from Task 8 onwards.
    /// </remarks>
    [Fact]
    public void NoFocusableWidgetIsNestedInsideAnother()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.LeafWidgets(s).Count, EveryScope(), "element with a leaf widget role",
            "Mark this test Skip, naming the task that adds the next control.");

        NoViolations(MarkupRules.NoFocusableWidgetIsNestedInsideAnother, EveryScope(),
            "A control in the tab order inside another control is not reliably announced, and the inner "
            + "one is often unreachable or unactivatable by keyboard.");
    }

    /// <remarks>
    /// SC 4.1.2 Name, Role, Value, Level A. Asserted over every interactive element in every scope, counted
    /// in TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup. Icon-only controls among them are named
    /// the two different correct ways -- the favorite button on each tile by a visually-hidden span, the
    /// Dismiss button by aria-label over an aria-hidden glyph -- so this contract
    /// exercises both the text path and the label path of the name computation on real markup.
    /// What it cannot prove: the name a browser actually computes. This has no CSS, so it cannot see
    /// generated content or a display:none that comes from a stylesheet rather than an inline style. The
    /// real accessible name comes from the accessibility tree, in Task 4b.
    /// </remarks>
    [Fact]
    public void EveryInteractiveElementHasAnAccessibleName()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.InteractiveElements(s).Count, EveryScope(), "interactive element",
            "Mark this test Skip, naming the task that adds the next control.");

        NoViolations(MarkupRules.EveryInteractiveElementHasAnAccessibleName, EveryScope(),
            "A control with no accessible name is announced as its role and nothing else, which tells the "
            + "user what it is but not what it does.");
    }

    /// <remarks>
    /// SC 2.5.3 Label in Name, Level A -- Level A, not AA, which an earlier draft of this brief had wrong.
    /// Skipped, because the criterion applies to a control that has an author label AND shows visible
    /// text, and no control in the app is both. The Dismiss button carries an author label and shows no text:
    /// its only content is an aria-hidden glyph, so it is outside 2.5.3 rather than passing it.
    /// TASK 8 DID NOT CHANGE THAT, and the reason is worth keeping. Its filter controls are the first that are
    /// labeled and visibly captioned at once, but they are named by a native label -- a label[for] or a
    /// wrapping label -- and carry no aria-label or aria-labelledby, so ElementsWhoseLabelReplacesVisibleText
    /// does not collect them. They would not be subjects if it did: the rule asks what text the CONTROL shows,
    /// an input has none, and the caption sits in the label beside it. The skip therefore stands, and the day
    /// a control is given an author label over visible text of its own is the day it ends.
    /// The rule is proven in MarkupRuleTests, including against both of those patterns, which a naive
    /// "visible text must appear in the label" rule reports as defects.
    /// </remarks>
    [Fact(Skip = "No control in the app has both an author label and visible text, so the criterion does "
                 + "not apply to any element and the rule would pass over an empty set. The Dismiss "
                 + "button has an author label but its content is an aria-hidden glyph, so it is outside "
                 + "SC 2.5.3 rather than passing it. Task 8's filter controls "
                 + "are named by native labels and show no text of their own, so they are not subjects "
                 + "either; remove this Skip when a control gets an author label over visible text. "
                 + "TheLabelInNameContractIsStillSkippedForTheRightReason fails when that happens.")]
    public void AnAriaLabelContainsTheVisibleTextItReplaces()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.ElementsWhoseLabelReplacesVisibleText(s).Count, EveryScope(),
            "control with both an author label and visible text",
            "Mark this test Skip again, naming the task that will bring such a control back.");

        NoViolations(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces, EveryScope(),
            "Someone operating the page by voice says the words they can see. If the accessible name does "
            + "not contain the visible text, the spoken command does not match the control.");
    }

    [Fact]
    public void TheLabelInNameContractIsStillSkippedForTheRightReason()
    {
        // The live half of the pair above.
        var subjects = EveryScope()
            .SelectMany(s => MarkupRules.ElementsWhoseLabelReplacesVisibleText(s.Root))
            .ToList();

        Assert.True(subjects.Count == 0,
            "SC 2.5.3 now applies to " + subjects.Count + " control(s), so "
            + "AnAriaLabelContainsTheVisibleTextItReplaces has subjects and is no longer vacuous. Remove "
            + "its Skip and delete this guard. The control(s): "
            + string.Join(" | ", subjects.Select(MarkupRules.Describe)));
    }

    /// <remarks>
    /// House rule, and axe calls it a best practice rather than a violation: no WCAG criterion forbids a
    /// positive tabindex. SC 2.4.3 Focus Order asks only that the order preserve meaning. Asserted over
    /// eight elements -- MainLayout's main[tabindex="-1"] and each route's h1[tabindex="-1"] -- so the
    /// subject set is real even though no positive value exists anywhere to catch.
    /// </remarks>
    [Fact]
    public void NoElementHasAPositiveTabIndex()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.ElementsWithATabIndex(s).Count, EveryScope(), "element with a tabindex",
            "Mark this test Skip, naming the task that adds the next focus target.");

        NoViolations(MarkupRules.NoElementHasAPositiveTabIndex, EveryScope(),
            "A positive tabindex jumps an element ahead of document order for the whole page, so every "
            + "control added afterwards has to be renumbered against it. This is a house rule, stricter "
            + "than WCAG: no criterion forbids it, and axe reports it as a best practice.");
    }

    /// <remarks>
    /// House rule, and the rationale is NOT the one the plan gave. It is not for FocusOnNavigate:
    /// focusBySelector reads "if (!element.hasAttribute('tabindex')) { element.tabIndex = -1 }" and adds
    /// the attribute itself, so for FocusOnNavigate it is redundant. The reason worth writing down is
    /// ElementReference.FocusAsync(), which does NOT add it and fails silently on an element that cannot
    /// take focus: no exception, no moved focus, nothing red. MainLayout's skip link already uses
    /// FocusAsync, and anything that replaces FocusOnNavigate later would break with no test to catch it.
    /// </remarks>
    [Fact]
    public void H1IsExplicitlyFocusableSoAnyFocusMechanismCanReachIt()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.TopLevelHeadings(s).Count, RouteOnlyScopes(), "<h1>",
            "EveryRouteRendersExactlyOneH1 would have caught this first; fix that one.");

        NoViolations(MarkupRules.TopLevelHeadingIsExplicitlyFocusable, RouteOnlyScopes(),
            "FocusOnNavigate adds tabindex=\"-1\" at runtime, so a bare <h1> looks fine today. "
            + "ElementReference.FocusAsync() does not add it and fails silently without it, so declaring "
            + "it is what keeps the heading reachable by whatever moves focus next.");
    }

    /// <remarks>
    /// Not a criterion of its own: a dangling IDREF breaks whichever criterion the attribute was serving --
    /// 1.3.1 for a label or a description, 4.1.2 for a name -- and it breaks it silently, because an
    /// unresolved reference is an error nowhere.
    /// LIVE SINCE TASK 8, which is what the skip said would end it. Until then the app's only id references were
    /// NavMenu's aria-controls="nav-links", once per address, and this is the contract that earned the paragraph
    /// about exemptions in the class summary. It sat on the nav drawer's button, since removed, which started
    /// collapsed, so every first render emitted aria-expanded="false" -- precisely the case axe deliberately
    /// does not fail, because the controlled element may legitimately not be in the DOM yet. 100% of the
    /// subject set was exempt, so the rule could fail on none of it: renaming the id it pointed at would have
    /// left the aria-controls dangling with this contract still green.
    /// It read as covered because the count was of IdReferences, which counts the exempt ones; it is now of
    /// MarkupRules.FailableIdReferences, which is the same predicate the rule itself filters through.
    /// The filter panel's label[for="q"] and label[for="sort"] are the first failable references -- two on each
    /// of the two Ready scopes -- and the subject floor below is what notices if they stop being there.
    /// The carve-out is correct and stays. Task 4b runs axe over this same markup, and a rule stricter here
    /// than there is a rule that disagrees with the other half of its own gate.
    /// Two traps, both handled and both proven in MarkupRuleTests: these attributes take space-separated
    /// LISTS, so the first multi-id reference anyone writes would be a false failure if the value were read
    /// as one id; and an aria-expanded="true" control pointing nowhere is still a failure, without which
    /// the carve-out would amount to never checking aria-controls at all.
    /// </remarks>
    [Fact]
    public void EveryIdReferenceResolvesToAnIdInTheSameRender()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.FailableIdReferences(s).Count, EveryScope(),
            "id reference the rule can fail on, outside axe's collapsed-control carve-out",
            "Mark this test Skip again, naming the task that will bring a failable reference back.");

        NoViolations(MarkupRules.EveryIdReferenceResolves, EveryScope(),
            "An attribute pointing at an id that is not in the render is silently ignored, so whatever it "
            + "was providing -- a name, a description, a relationship -- is simply absent, with nothing "
            + "anywhere reporting an error.");
    }

    /// <remarks>
    /// The subject count is ELEMENTS CARRYING an aria- attribute and not violations found, which is the only
    /// shape that keeps working after the bug is fixed: a floor over violations reads zero the moment the fix
    /// lands, and the rule then passes over nothing for ever while still printing green.
    /// </remarks>
    [Fact]
    public void EveryAriaAttributeInEveryScopeIsARealAriaAttribute()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.ElementsWithAnAriaAttribute(s).Count, EveryScope(),
            "element carrying an aria- attribute",
            "The nav, the live regions and every disclosure carry them, so none at all means the "
            + "scopes are not rendering the app.");

        NoViolations(MarkupRules.EveryAriaAttributeIsARealOne, EveryScope(),
            "An attribute whose name is not an ARIA attribute is not an error anywhere -- unknown attributes "
            + "are legal, so the browser, the build and the validator all stay silent -- and whatever it was "
            + "meant to provide is simply absent.");
    }

    /// <remarks>
    /// The sibling of the rule above, and the half of ARIA validity a static engine can also answer: whether
    /// the attribute is ALLOWED where it is. The one real defect of this class in this project was in the
    /// editor rather than here -- a bare div with an aria-labelledby, 301087a -- but the shell has eight
    /// named elements of its own, so this scope is where the rule proves it is pointed at the real app.
    /// </remarks>
    [Fact]
    public void EveryNameInEveryScopeSitsOnARoleThatPermitsIt()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.ElementsWithANamingAttribute(s).Count, EveryScope(),
            "element carrying aria-label or aria-labelledby",
            "The nav landmark, the pager, the list chips and the add panel all carry one, so none at all "
            + "means the scopes are not rendering the app.");

        NoViolations(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne, EveryScope(),
            "A name on a role that forbids one is computed and then dropped, so the element arrives silent "
            + "while the markup looks right -- no browser, no validator and no build says a word.");
    }

    /// <remarks>
    /// The ROLE half of SC 4.1.2, and the rule the two above lean on: both of them read a declared role, so
    /// a token that is not a role would send them to the wrong answer. ARIA ignores such a token, nothing
    /// reports it, and the element keeps its implicit role.
    /// </remarks>
    [Fact]
    public void EveryRoleInEveryScopeIsARealRole()
    {
        TheRouteSetIsWhatItShouldBe();

        Subjects(s => MarkupRules.ElementsWithARole(s).Count, EveryScope(),
            "element carrying a role attribute",
            "The nav list, the pager and the list chips all declare one, so none at all means the scopes "
            + "are not rendering the app.");

        NoViolations(MarkupRules.EveryRoleIsARealRole, EveryScope(),
            "A token that is not a role is ignored by ARIA and reported by nothing, so the element keeps its "
            + "implicit role and every attribute written for the role that was meant is silently inert.");
    }

    /// <remarks>
    /// WHETHER THE CONTRACTS ABOVE ACTUALLY SEE THE MOVIES PAGE, measured rather than assumed. Every rule in
    /// this class renders the app through <c>AnnouncerTestExtensions.AddAnnouncer</c>, so whether the movies
    /// page reaches READY inside these scopes depends entirely on what that helper registers. If it ever
    /// stops producing a catalog, every route scope renders the FAILED state instead, no tile and no pager
    /// appears anywhere, <c>EveryImgHasAnAltAttributeEvenIfEmpty</c> falls back to its one subject -- the
    /// TMDB logo in index.html -- and it stays green while reading as though it covered sixty posters. That
    /// is T1 vacuity one level up from the one T1 was written for, and no assertion in this file would say
    /// so.
    /// <para>
    /// MEASURED, before and after this task. The Ready scopes did reach Ready: Task 5's CatalogOutcome
    /// machinery works. But the stub catalog carried no poster path on any film, so the movies page
    /// emitted no image at all and the img contracts' subject count really was 1 for the whole app. One
    /// poster on one of the fixture films took it to 3, and the films without one keep the placeholder
    /// branch in the same scopes. The accessible-name and nested-widget contracts went from 25 subjects to
    /// 29: two pager buttons in each of the two Ready scopes.
    /// </para>
    /// </remarks>
    /// <remarks>
    /// <b>The certification markup is IN the subject sets, and this is the assertion that says so.</b> Every shared
    /// rule loops over what <see cref="MarkupRules"/> finds in the scopes, and a loop over markup that holds no
    /// certification passes for a feature it never saw: until the fixtures carried a rating, the records had no
    /// <c>cert</c> member at all, so no scope rendered a <c>.tile-cert</c> fact or the Content rating group and the
    /// rules covered neither. Exactly one tile fact and two options (a token, and "No content rating on TMDB") on
    /// each of the three walls; the fixtures give exactly one certified and one checked-none title per wall.
    /// </remarks>
    [Fact]
    public void TheWallScopesRenderTheCertificationFactAndTheContentRatingGroup()
    {
        TheRouteSetIsWhatItShouldBe();

        // THE WALLS OF TITLES, which is not every wall with a grid on it any more. A board game has no
        // content rating and no certification: TMDB does not rate them, the games catalogue carries no such
        // field, and a .tile-cert fact on a games tile would be an invention. The games wall is told apart
        // by its own state container, as the two kinds of title wall are told apart from each other below,
        // and the count is an equality so that a fourth wall of TITLES appearing fails here rather than
        // being quietly skipped.
        var walls = RouteOnlyScopes()
            .Where(s => s.Root.QuerySelector("ul.grid") is not null)
            .Where(s => s.Root.QuerySelector(".games-state") is null)
            .ToList();
        Assert.Equal(3, walls.Count);

        foreach (var scope in walls)
        {
            var facts = scope.Root.QuerySelectorAll(".tile .tile-cert");
            Assert.True(facts.Length == 1, scope.Where + " has " + facts.Length + " .tile-cert facts, expected 1.");

            var group = scope.Root.QuerySelectorAll("details.facet-group")
                .SingleOrDefault(d => d.QuerySelector("summary")!.TextContent.Trim().StartsWith("Content rating", StringComparison.Ordinal));
            Assert.True(group is not null, scope.Where + " renders no Content rating group.");

            var boxes = group!.QuerySelectorAll("input[type=checkbox]");
            Assert.True(boxes.Length == 2, scope.Where + " has " + boxes.Length + " Content rating checkboxes, expected 2.");

            var interactive = MarkupRules.InteractiveElements(scope.Root);
            Assert.All(boxes, b => Assert.Contains(b, interactive));
            Assert.Contains(group.QuerySelectorAll("label"), l => l.TextContent.Trim() == "No content rating on TMDB");
        }
    }

    [Fact]
    public void TheImageAndControlContractsCanSeeTheFilmsPagesOwnMarkup()
    {
        TheRouteSetIsWhatItShouldBe();

        var ready = RouteOnlyScopes().Where(s => s.Root.QuerySelector("ul.grid") is not null).ToList();

        // Four, and exactly four: "/" and "/movies" are both Movies.razor, "/tv" is the series wall and
        // "/games" is the games wall. The failed scope is the movies page with a FAILED fetch and must have
        // no grid in it at all -- if it did, the grid would be rendering over a fetch that produced nothing.
        //
        // IT WAS TWO, AND THAT IS WHAT THIS NUMBER IS FOR. AddAnnouncer scripted movies.json and meta.json
        // and nothing else, so the series wall in this scope set rendered its FAILED state -- a heading, a
        // sentence and a Try again button, which every rule in this file is perfectly happy with -- and the
        // tile, badge and pager contracts read as covering two pages while covering one. It became three
        // when shows.json was scripted and four on 2026-12-28, when games.json was: the games wall would
        // have joined the scope set in exactly that FAILED state otherwise, and the games tile -- whose img
        // is the only one of the three walls' that every record carries -- would have been in front of none
        // of the image contracts.
        Assert.Equal(4, ready.Count);

        foreach (var scope in ready)
        {
            var list = scope.Root.QuerySelector("ul.grid")!;
            var items = list.Children.Where(c => c.LocalName == "li").ToList();

            Assert.Equal("list", list.GetAttribute("role"));
            Assert.NotEmpty(items);
            Assert.Equal(scope.Root.QuerySelectorAll(".tile").Length, items.Count);

            var pager = scope.Root.QuerySelector("nav.pager");
            Assert.NotNull(pager);

            var buttons = pager.QuerySelectorAll("button");
            Assert.Equal(2, buttons.Length);

            // The point of the whole test: these two controls are in the subject set that
            // EveryInteractiveElementHasAnAccessibleName and NoFocusableWidgetIsNestedInsideAnother loop
            // over. A pager the rules cannot see is a pager they do not check.
            var interactive = MarkupRules.InteractiveElements(scope.Root);
            Assert.All(buttons, b => Assert.Contains(b, interactive));
        }

        var posters = EveryScope()
            .SelectMany(s => MarkupRules.Images(s.Root))
            .Where(img => img.Closest(".tile") is not null)
            .ToList();

        // The one fixture film with a poster path on each of the two films scopes, the one fixture series
        // with one on the series wall, and FOUR on the games wall -- every game, because a games tile's
        // image path is built from the handle rather than read from a poster field, so there is no games
        // record that renders the placeholder branch. Exact rather than a floor: this is the number the img
        // contracts gained, and it is the number that goes back to zero if a fixture loses its poster or the
        // tile stops emitting an image. The series PAGE's own poster is not counted -- it is not inside a
        // .tile -- and the images floor below is what covers it.
        Assert.Equal(7, posters.Count);

        var images = EveryScope().Sum(s => MarkupRules.Images(s.Root).Count);
        var controls = EveryScope().Sum(s => MarkupRules.InteractiveElements(s.Root).Count);

        // Floors, with the measurement in the message, because Tasks 7 and 8 only add to both. The numbers
        // matter in the other direction: a shortfall means a scope stopped reaching Ready, not that the site
        // shrank, and the two img contracts are the ones that go quietly vacuous when it does.
        Assert.True(images >= 12,
            "The img contracts have " + images + " subjects across " + EveryScope().Count + " scopes. Twelve "
            + "exist: seven tile posters over the four grid scopes (one on each films scope, one on the series "
            + "wall, four on the games wall), the film page's poster, backdrop and one cast photo, the series "
            + "page's poster, and index.html's TMDB logo. Fewer means a page is "
            + "not reaching its Ready state in these scopes, or a stub fixture has lost its poster path -- "
            + "in either case the poster contracts are checking nothing while reading as covered.");

        // MEASURED on 2026-11-29, per scope, rather than reasoned from the pages: 27 on each of the two
        // films scopes, 23 on the series page, 20 on the film page, 16 on the series wall, 11 on the lists
        // page, 7 on each of the three scopes with a Try again or an in-prose link, 6 on each of the two
        // scopes whose record is missing, and 2 on the host page. A FLOOR and not an equality, because every later task adds
        // controls; the number matters in the other direction, where a shortfall means a scope stopped
        // reaching the state it used to render and the contracts above went quiet about it.
        //
        // THE OWNER'S OWN MARKS MOVED THIS NUMBER TWICE, WHICH IS WHY THE BREAKDOWN IS WRITTEN OUT.
        // First the tiles: each one carries a favorite button of its own, so the grid scopes grew by
        // exactly one per tile -- 23 to 26 on the two films scopes, whose fixture holds three films, and
        // 11 to 15 on the series wall, whose fixture holds four series -- and the total went from 100 to
        // 110. Then the record pages: a Your library section with one favorite button and a twelve-option
        // rating group is thirteen more controls on each, so the film page went 5 to 18 and the series
        // page 8 to 21, and the total 110 to 136. Then the LISTS section on those same two pages, whose
        // chips and add buttons were once a checkbox per list and are now ONE control however many lists
        // there are. That is true of the LISTS and not of the MEMBERSHIPS: a scope whose document put the
        // title in three lists would also count three chip remove buttons. These scopes hold no
        // memberships, which is the only reason the floor is stable. The one control is the disclosure
        // that opens the add panel -- 19 and 22, and the total 138. Everything
        // else the section holds is out of reach of the count either way: the panel is rendered but
        // `hidden` while closed, and MarkupRules.InHiddenSubtree excludes everything under `hidden`, so a
        // scope with twenty lists in it still counts exactly one control there, and these scopes' own
        // document has none. (The sentence that once pointed at the lists page, and its link, were
        // deleted when the panel learned to make a list; the disclosure took that link's place in the
        // count, which is why the number did not move.) The two scopes still on 5 are the ones whose
        // record is not in the stub catalog: they render the missing-record state and no marks.
        //
        // THEN THE LISTS PAGE, which moved the number twice over in one task. Its own scope was 8 -- six
        // in the shell and the two controls that make a list, since the fixture document holds no lists to
        // put rows under -- and the NAV LINK that leads to it is a control on EVERY scope, so each page
        // scope rose by one as well. 138 to 156, measured, not reasoned: a third nav link is exactly the
        // kind of change that is easy to leave out of a sum written by hand.
        //
        // AND THEN THE FILE, which is three more on that one scope and nothing anywhere else: the button
        // that saves a copy, the file input, and the button that checks what was chosen. 8 to 11, and the
        // total 156 to 159. The two import answers are NOT in it, and that is the two-step import rather
        // than an omission -- they exist only after a file has been read, which no scope here does.
        //
        // AND THEN THE FACETS THAT ARE ABOUT HIM, which is one control on each of the three WALL scopes
        // and nothing anywhere else: "Favorites only", on the movies wall and now on the series wall too.
        // 159 to 162. The LIST picker is not in it, and that is these scopes rather than the panel: the
        // fixture document holds no list, and a select whose only option is "Any list" is a control whose
        // every use is a no-op, so the panel does not draw one. A scope with a list in it would count one
        // more per wall, which is the same reason the record pages' floor is measured on a first visit.
        //
        // AND THEN THE PAGING CONTROLS, which is THREE more on each of the same three wall scopes and
        // nothing anywhere else: the page size picker, and the Previous and Next of the second
        // pager -- the one under the tiles, which the owner asked for because the pager above is no use to
        // a reader who has just read to the end of sixty of them. 162 to 171, measured: three scopes times
        // three controls, which is the arithmetic the number agrees with rather than the reason for it.
        //
        // AND THEN THE CATALOG'S FACETS REACHED THE SERIES WALL. 167 to 177, which is TEN more on that
        // one scope and nothing anywhere else: the search box, three confidence radios, the closed Decade
        // summary, four decade boxes -- three decades the fixture's four series are in, plus Year unknown
        // for the one with no first year -- and the sort. The owner ruled on 2026-12-01 that this wall
        // offers what the movies wall offers; it had his two facets alone before. The GENRE group is the
        // one thing it did not gain, and that is shows.json rather than a choice: a ShowSummary carries
        // one aggregate genre string, not the id list the boxes match on, so the page passes no genres.
        //
        // AND THEN THE STARS, which took the number DOWN for the first time: TWO fewer on each of the two
        // record-page scopes that reach Ready, and nothing anywhere else. 171 to 167. The rating group
        // used to be twelve radios -- a Not rated member and the whole 0..10 range -- and is now ten, one
        // per star, because 0 and "no rating" draw the same ten outlines and the way to say either is to
        // press the star already holding the score. The two marks themselves did not move: the heart and
        // the stars both still render on each of those scopes, which is why the drop is exactly two and
        // not thirteen. The Your library SECTION around them is gone -- the heart sits on the poster and
        // the stars under it -- but a section is not a control, so dissolving it cost this number nothing.
        //
        // AND THEN THE EPISODE PAGE, which is TWO MORE SCOPES and nothing new in either: 177 to 189,
        // measured on 2026-12-15, which is 2 scopes x 6 controls = 12. Six was what a scope holding no record
        // held on that date -- the skip link, the brand link, the drawer toggle and the three nav links -- because
        // AddressOf fills {Code} with "1" and {Row} with "1", so both of the page's routes are scanned in
        // their NOT-FOUND state: "1" is not a code EpisodeCode.Parse accepts and no row slugs to it. The
        // page's own controls are therefore not in this number at all. Its Ready state has none today in
        // any case, and the dispatch that puts the owner's marks on it will raise this by the heart and the
        // ten stars -- on the episode page's OWN test file's fixture, not here, where the scan never
        // reaches a found episode.
        //
        // AND THEN THE OWNER'S MARKS REACHED THE EPISODE PAGE, WHICH MOVED THIS NUMBER BY NOTHING AT ALL:
        // 189 to 189, MEASURED on 2026-12-20 by raising the floor absurdly high and reading the count out of
        // this message, rather than reasoned from the two controls that were added. The paragraph above
        // predicted it and the prediction held: AddressOf fills {Code} and {Row} with "1", so both episode
        // scopes are scanned in their NOT-FOUND state, and a page holding no episode holds no marks to save
        // against one. The heart and the ten stars ARE asserted, on the episode page's own fixture in
        // EpisodeDetailTests, where a scan does reach a found episode. A floor that had been reasoned
        // upwards from "two controls on two scopes" would have been 211 and would have failed on arrival.
        //
        // AND THEN AN EPISODE ROW BECAME A LINK (c62ffaa), which is NINE more on ONE scope: 189 to 198,
        // measured on 2026-12-22 the way the entry above was measured, by raising the floor absurdly high
        // and reading the count out of this message. Nine is the series scope's own episode count -- three
        // unplaced rows, four in season 1 and two in season 2 -- and every one of them is a subject here
        // although every season starts CLOSED: the inside of a closed disclosure is in the DOM and carries
        // an accessible name, it is only out of the tab order. Nothing on the film side moved, and the
        // episode scopes did not move either, for the reason two paragraphs up: both of them are scanned in
        // their not-found state, which lists nothing. THE FLOOR WAS LEFT AT 189 BY THAT COMMIT and stayed
        // there for the whole of the series branch -- nine link subjects could have gone missing with this
        // test green -- which is what a floor costs when it is not raised in the commit that moves it.
        //
        // AND THEN THE NAV DRAWER WENT, taking its Menu button: THIRTEEN fewer, one on each of the thirteen
        // route scopes and nothing on the host page, which never had it. 207 to 194, MEASURED on 2026-12-28
        // both ways, with the button still in place and without it, by raising the floor absurdly high.
        // The 207 is nine above the 198 this floor stood at: a rise nobody recorded when it happened, and
        // one this number now includes.

        // AND THEN THE GAMES WALL GOT ITS PANEL: 256, measured on 2026-12-28 over 15 scopes. Twenty-nine of
        // them are that panel's on the fixture's four games: the search box, five group summaries, eight
        // player, four playtime and four age boxes, five tags and the two tail summaries they sit behind.
        // The sort was there already. The rest of the rise over 194 is the games wall's own stars and
        // controls, which arrived without the floor being raised.

        // A control on a tile is the first subject these contracts have had sixty copies of in the real
        // library, which is why the name rule above matters more than the count: sixty controls that
        // passed by sharing one name would be this floor met and the page unusable. The rating group is
        // the mirror image -- ten radios that SHARE one name on purpose, each named by its own label, and
        // each of those labels now a visually-hidden number beside an aria-hidden star rather than the
        // visible text it used to be -- and the accessible-name contract is what keeps them from going
        // missing, which on a star is the whole of the name rather than a part of it.
        Assert.True(controls >= 256,
            "The accessible-name and nested-widget contracts have " + controls + " subjects across "
            + EveryScope().Count + " scopes, against the 256 measured on 2026-12-28 over 15 scopes. Fewer "
            + "means a scope stopped rendering what it used to -- most likely a page that is no longer "
            + "reaching its Ready state in these scopes, a wall that has stopped putting a favorite control "
            + "on each of its tiles or a Favorites only box on its panel, a record page that has lost its "
            + "favorite heart or one of its ten rating stars, the series wall's panel having gone back to "
            + "the owner's two facets alone, or the series page's nine episode rows having stopped being "
            + "links.");

        // And the filter controls are NAMED in the subject set, not just counted: a floor survives one
        // control being swapped for another, and the panel is the first thing a refactor of the movies page
        // would reshuffle.
        //
        // EVERY WALL, NOT THE FILMS SCOPES ALONE, and that is the change of 2026-12-01. This loop used
        // to run over the two scopes carrying .catalog-state, because the series wall drew the owner's
        // two facets and none of the catalog's. It now draws the same controls, so the same assertions
        // over all three grid scopes are the claim SC 3.2.4 Consistent Identification makes about pages
        // a reader meets one after the other: the same control, under the same name, on every wall of
        // titles. A floor over the total would have been met by one wall carrying two copies.
        var walls = ready
            .Where(s => s.Root.QuerySelector("ul.grid") is not null)
            .Where(s => s.Root.QuerySelector(".games-state") is null)
            .ToList();
        Assert.Equal(3, walls.Count);

        // AND THE GAMES WALL IS NOT AMONG THEM, because its panel is its own: it has the search box and
        // the sort as the others do, its own facets, and no match confidence radios and no Favorites only
        // box. Those are asserted below in both directions, with a favorite control on every tile.
        var gamesWalls = ready.Where(s => s.Root.QuerySelector(".games-state") is not null).ToList();
        Assert.Single(gamesWalls);

        foreach (var scope in gamesWalls)
        {
            var interactive = MarkupRules.InteractiveElements(scope.Root);

            Assert.Contains(interactive, e => e.Id == "sort");
            Assert.Contains(interactive, e => e.Id == "q");
            Assert.DoesNotContain(interactive, e => e.GetAttribute("name") == "conf");
            Assert.Null(scope.Root.QuerySelector("label.facet-fav input"));
            var stars = scope.Root.QuerySelectorAll(".tile .tile-fav");
            Assert.Equal(scope.Root.QuerySelectorAll(".tile").Length, stars.Length);
            Assert.All(stars, s => Assert.Contains(s, interactive));

            Assert.Equal(
                new[]
                {
                    "Name", "Community rating, highest first", "Playtime, longest first",
                    "Year published, newest first",
                },
                scope.Root.QuerySelectorAll("#sort option").Select(o => o.TextContent.Trim()));
        }

        foreach (var scope in walls)
        {
            var interactive = MarkupRules.InteractiveElements(scope.Root);

            Assert.Contains(interactive, e => e.Id == "q");
            Assert.Contains(interactive, e => e.Id == "sort");
            Assert.Equal(3, interactive.Count(e => e.GetAttribute("name") == "conf"));

            var star = scope.Root.QuerySelector("label.facet-fav input");

            Assert.NotNull(star);
            Assert.Equal("Favorites only", MarkupRules.AccessibleName(star));

            // THE SORT IS THE ONE CONTROL WHOSE OPTIONS DIFFER, and they differ by KIND of wall: the movies
            // walls offer franchise first and then the four shared slots, the series wall the four alone.
            // A select reordered on one wall would read the same to anyone who only compared the names.
            var options = scope.Root.QuerySelectorAll("#sort option")
                .Select(o => o.TextContent.Trim()).ToArray();
            string[] expected = scope.Root.QuerySelector(".catalog-state") is not null
                ? ["Franchise, then release date", "Title", "Year, newest first", "Runtime, longest first", "Rating, highest first"]
                : ["Title", "Year, newest first", "Episodes, most first", "Your rating, highest first"];

            Assert.Equal(expected, options);
        }

        // AND THE GENRE GROUP IS THE FILMS SCOPES' ALONE. It is the one CONTROL a kind of wall lacks, and
        // shows.json is why: it carries no genre id. The sort select's options differ too, as asserted
        // above, but that is inside a control every wall has. SC 3.2.4 Consistent Identification is why
        // the search box, the sort, the match confidence radios and the star are asserted of all three
        // walls alike. The movies walls are found by that page's own state container, which is what tells
        // the two kinds of wall apart in a scope list; the assertion is written as an equality so that a
        // genre group appearing on the series wall fails here just as loudly as one disappearing from the
        // movies wall.
        var filmWalls = walls.Where(s => s.Root.QuerySelector(".catalog-state") is not null).ToList();
        Assert.Equal(2, filmWalls.Count);

        foreach (var scope in walls)
        {
            var genre = scope.Root.QuerySelectorAll("details > summary")
                .Any(e => e.TextContent.Trim().StartsWith("Genre", StringComparison.Ordinal));

            Assert.Equal(filmWalls.Contains(scope), genre);
        }
    }
}
