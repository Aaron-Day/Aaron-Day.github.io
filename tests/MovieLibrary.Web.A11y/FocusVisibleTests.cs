using MovieLibrary.Web.A11y.Harness;
using Xunit.Abstractions;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// Every control the keyboard can reach paints a focus ring, read off the browser rather than reasoned
/// about from the cascade.
/// </summary>
/// <remarks>
/// <para>
/// <b>SC 2.4.7 Focus Visible, Level AA.</b> <c>StyleContractTests.TheFocusRingIsOneGlobalRuleOnTheAccentToken</c>
/// greps app.css for <c>:focus-visible { outline: 3px solid var(--accent) }</c>, which proves the rule is
/// written and says nothing about whether it wins. Whether it wins is the cascade's answer against every
/// reset, scoped override and later rule in the app, and a browser is the only place that answer can be
/// read. A reset removing the focus ring is the regression this gate exists to catch.
/// </para>
/// <para>
/// <b>The ring is driven by real keypresses, which is the whole point.</b> The declaration is on
/// <c>:focus-visible</c>, and that pseudo-class only matches when the browser decides the focus came from
/// the keyboard. A programmatic <c>.focus()</c> or a mouse click on some elements does not match it, so a
/// test that moved focus by script could read <c>outline-style: none</c> on a page that is perfectly
/// conformant - and, worse, could read a ring on a page that had lost it.
/// </para>
/// <para>
/// <b>SC 2.4.13 Focus Appearance is Level AAA and is deliberately not gated.</b> Its 2 CSS px minimum
/// thickness and 3:1 contrast against the unfocused colors are not asserted anywhere here, and the
/// measured <c>3px solid #f5c518</c> would comfortably meet them - which is a reason not to need the gate,
/// not a reason to write one at the wrong level.
/// </para>
/// <para>
/// <b>SC 1.4.13 Content on Hover or Focus is a DIFFERENT criterion, it is Level AA, and it now has THREE
/// subjects.</b> The paragraph above carried the number 1.4.13 where it meant 2.4.13, which read as this
/// project declining to gate an <b>AA</b> criterion on AAA grounds - the exact inversion of what it says.
/// Both numbers are written out here so they cannot be transposed again.
/// </para>
/// <para>
/// <b>What this paragraph used to say, and why it is worth knowing that it was wrong.</b> It said 1.4.13
/// had no subject in Part A, and closed by predicting that "the day a control gains a tooltip they do".
/// That day arrived, three times, and not one test failed. The inventory the claim rested on is false in
/// four places. There IS a tooltip: <c>span.rating-tip</c> at <c>RatingChoice.razor:75</c>. There ARE
/// <c>details</c>/<c>summary</c> elements: two facet groups in <c>FacetPanel.razor</c> and one per season
/// in <c>ShowDetail.razor</c>. There ARE hover-revealed controls: the heart and, since the lists arrived,
/// a chip's remove button. And <c>.try-again:hover</c> no longer exists: it was real when this paragraph
/// was written, and <c>959a2ab</c> "one base button rule" folded it into the base <c>button:hover</c>
/// inside <c>@media (hover: hover)</c> in app.css - which is worth naming, because that commit is what
/// made this paragraph stale and nothing failed when it did. That base rule is one of TWELVE
/// <c>:hover</c> rules spread over eight of the app's own stylesheets, rather than the only one there is.
/// The single claim that survived is "no <c>title</c> attribute anywhere in the markup", and that one is
/// still true.
/// </para>
/// <para>
/// <b>The three subjects.</b> <c>.rating-tip</c> is a custom tooltip, which the criterion's <b>Note 2</b>
/// names as the archetype of covered content. <c>.tile-fav</c> (the heart) and <c>.list-chip-remove</c>
/// (a chip's x) are the non-obvious call, and they are subjects because <b>the hover trigger is an
/// ANCESTOR</b> - <c>.tile</c>, <c>.film-poster-frame</c>, <c>.show-poster-frame</c>,
/// <c>.episode-still-frame</c> or <c>.game-box-frame</c> for the heart, the <c>li</c> for the x. What the hover reveals is therefore content in addition to the triggering
/// component rather than the trigger itself. <b>Note 3</b>'s exclusion cannot be stretched into
/// "revealing a pre-existing hidden component is never additional content", because Note 2 covers custom
/// tooltips and a custom tooltip is also a pre-existing hidden component. The exclusion rests on
/// <b>trigger identity</b>, not on pre-existence.
/// </para>
/// <para>
/// <b>The skip link is still not a subject, and that is now citable rather than merely argued.</b> Note 3
/// says the criterion "applies to content that appears in addition to the triggering component itself",
/// and it names skip links as the excluded example, because they "do not present additional content".
/// <c>app.css</c>'s <c>.skip-link:focus</c> is that exact case: focus changes the presentation of the
/// <b>trigger itself</b> rather than revealing anything beside it.
/// </para>
/// <para>
/// <b>The accessibility-tree argument is the right answer to a different criterion.</b> The Understanding
/// page never mentions the DOM, the accessibility tree, <c>opacity</c>, <c>visibility</c> or
/// <c>display</c>. "Becomes visible and then hidden" is a <b>visual</b> test, written for sighted
/// beneficiaries - magnification, low vision - and an element at <c>opacity: 0</c> is not visible to
/// them. That these controls are rendered, focusable and named at rest is <b>SC 2.1.1 Keyboard</b>'s
/// answer, and is exactly why <c>opacity</c> was chosen over <c>display</c>; it decides nothing here.
/// Symmetrically, the tip's <c>aria-hidden="true"</c> neither creates nor removes subject status.
/// </para>
/// <para>
/// <b>Per subject. <c>.rating-tip</c>:</b> Hoverable conforms - the tip is a DESCENDANT of the hovered
/// label, and <c>bottom: 100%</c> puts its edge flush on the label's, so there is no non-hovering gap to
/// cross. Persistent conforms. Dismissable is <b>exempt</b>, because the tip paints into a strip reserved
/// for it, which is empty flow space - the Understanding page's own "appears over white space" wording.
/// <c>RatingChoice.razor.css:43-101</c> and <c>:197-212</c> reason both out, and that file was citing
/// this criterion by number while this paragraph said the criterion had no subject anywhere.
/// </para>
/// <para>
/// <b>AND THAT EXEMPTION WAS CONDITIONAL UNTIL IT WAS MEASURED, which is the correction worth keeping.</b>
/// The reserve was <c>.rating-options</c>'s <c>margin-top: 1.6rem</c> - a LENGTH. A reader's
/// minimum-font-size setting raises the size text is RENDERED at without moving any font-relative length,
/// so the tip outgrew the strip and painted 4.41px over the POSTER at a 20px minimum, measured. The
/// exemption asserted here, and asserted at length in that stylesheet, held only while the reader left
/// that setting alone - and no assertion in either suite could fail, because every stylesheet rule in this
/// project reads declarations and the defect was in the arithmetic BETWEEN two of them. The reserve is now
/// an element whose height is a line box inheriting what the tip inherits, so it is clamped by the same
/// number: see <see cref="MovieLibrary.Web.A11y.RatingReserveTests"/>, which asserts the property - the
/// tip's top edge never passes the fieldset's - in a browser with the clamp applied. The exemption now
/// rests on a construction rather than on a setting, and the 4.41px overlap is that rule's mutation proof.
/// </para>
/// <para>
/// <b><c>.list-chip-remove</c>:</b> all three met. Dismissable is exempt and the exemption is <b>earned by
/// layout</b>: <c>min-width</c> and <c>min-height: var(--touch)</c> sit OUTSIDE the hover block
/// (<c>ListChoices.razor.css:36-41</c>), so the 44px box is reserved at rest and the only thing that
/// paints on reveal is a 16px glyph on transparent ground. It obscures and replaces nothing.
/// </para>
/// <para>
/// <b><c>.tile-fav</c>:</b> Hoverable and Persistent conform. <b>Dismissable FAILS.</b> There is no
/// dismiss mechanism, which is the literal shape of failure <b>F114</b>, and the exemption turns on
/// whether a 27px opaque disc appearing over poster artwork is "other content" - the normative wording,
/// unqualified - or "purely decorative content", which is the Understanding gloss's "meaningful".
/// <b>Do not reach for the poster's <c>alt=""</c> to rescue it:</b> <c>PosterTile.razor:37-39</c> gives
/// the <b>redundant-text</b> ground for that empty alt, not the <b>decoration</b> ground, and
/// <c>FavoriteButton.razor.css:68-74</c> already commits this project to "a poster can be anything" when
/// it derives the disc rim's contrast floor from it. Both positions cannot be held at once.
/// </para>
/// <para>
/// <b>Two forks are recorded here both ways rather than decided, because a confident single reading is
/// what went stale the last time.</b> <b>(1) Subject status for the heart and the x.</b> The reading taken
/// above is that an ancestor trigger makes the revealed control additional content. The alternative is
/// that "additional content" means content <b>added</b>, so a control that is always present and only
/// changes <c>opacity</c> presents nothing additional and the criterion never engages - on which reading
/// all three are out of scope and Dismissable never arises at all. What defeats it in our view is Note 2,
/// which would exclude ordinary custom tooltips by the same logic. Nothing in the SC settles it against
/// us. <b>(2) The heart's exemption.</b> The normative SC says "does not obscure or replace <b>other
/// content</b>", unqualified; the Understanding body's gloss says "does not replace or obscure other
/// <b>meaningful</b> content (including the trigger element itself)". We took the normative wording,
/// which is why the heart fails. An auditor working from the gloss could reach the other answer for a
/// particular poster - but not for arbitrary artwork, which is what this app serves.
/// </para>
/// <para>
/// <b>THE FIFTH FRAME IS A GAME'S OWN PAGE, AND IT ADDS NO NEW KIND OF SURFACE.</b> Recorded the way the
/// 2026-12-07 decision and the episode page's frame are recorded, so that nobody reads silence as nobody
/// having looked. <c>.game-box-frame</c> puts the same disc over the same box art the GAMES WALL already
/// puts it over: that wall renders its hearts inside <c>PosterTile</c>'s <c>.tile</c>, so the first
/// selector in <c>FavoriteButton.razor.css</c> covered 308 box images the day the wall shipped, and this
/// frame is the one game at a larger size. Everything in the ruling above transfers unchanged - the
/// mechanism, the criterion, the F114 shape, and the narrowing to a hover-capable machine with no coarse
/// pointer - and the only thing that moved is how many frames can reveal a heart.
/// </para>
/// <para>
/// <b>AND THE EXEMPTION IS NOT CLAIMED HERE EITHER, although this one surface could tempt it.</b> A box
/// image is fitted whole inside its square with <c>object-fit: contain</c>, so on a record whose artwork is
/// not square the disc's corner can land on the frame's own tint rather than on the picture. That is the
/// Understanding page's "appears over white space" shape - but only for SOME records, and the collection's
/// 308 boxes are every shape between 168px and 1200px on a side. The normative wording is taken as it is
/// taken above, for arbitrary artwork, so the heart's Dismissable failure stands on this page too.
/// </para>
/// <para>
/// <b>The heart's failure is narrow, and it is real.</b> It is specific to a hover-capable machine with
/// no coarse pointer - an ordinary mouse desktop - because <c>@media (any-pointer: coarse)</c> restores
/// the heart and the chip's x at rest, so on a touchscreen laptop nothing becomes visible and then hidden
/// and the criterion is not engaged for those readers at all. That block restores the heart by its own
/// selector and not by its frame, so it covers the episode page's heart exactly as it covers the other
/// three: the fourth frame added nothing for a finger to need. <b>The rating tip is different and the
/// distinction matters:</b> its coarse block <b>adds a trigger</b>
/// (<c>.rating-options input:focus ~ .rating-tip</c>, <c>RatingChoice.razor.css:234-235</c>) and does
/// <b>not</b> restore the tip, so the tip is still hidden at rest there and still fully in scope. The
/// coarse block restores TWO of the three. It does not restore all three.
/// </para>
/// <para>
/// <b>The heart's Dismissable was the OWNER'S call, and THE OWNER SETTLED IT on 2026-12-07: route (a),
/// record the failure and change nothing.</b> The shipped code is that decision, not an unanswered
/// question - so a reader who wants (b), (c) or (d) is reopening a closed call and needs the owner, not
/// just this file. The accessible default - always visible - is the opposite of the stated requirement,
/// that a wall of sixty hollow hearts is sixty invitations to a feature used on a few dozen titles.
/// The four routes are written out here rather than left to a working note, because the note they were
/// drafted in is not part of this repository and does not reach a clone. (a) IS THE ONE CHOSEN: claim nothing and record it as a
/// reasoned open item - no code, and honest. The other three are kept because the reasoning is why (a) is
/// defensible, not because any of them is pending: (b) a dismiss mechanism - one ancestor class toggled on Escape forcing
/// <c>opacity: 0</c> while hovered, cleared on the next pointermove or focusin, written as
/// <c>:not(:focus-visible)</c> so it can never hide a FOCUSED control; (c) move the heart off the artwork
/// into reserved space, the same white-space ground the chip x and the rating tip already stand on, and the
/// architecturally consistent answer; (d) stop hiding it, which is the opposite of the owner's stated
/// requirement. The mitigation worth weighing against all four: a MARKED heart already covers that same
/// 27px permanently, with no hover involved and 1.4.13 not engaged at all, so the obscuring at issue is a
/// state the design already ships unconditionally. Do not re-settle it here.
/// </para>
/// <para>
/// <b>AND ON 2026-12-20 THE OWNER AGREED TO EXTEND THAT ACCEPTED FAILURE TO A FOURTH SURFACE.</b> The
/// episode page gained the heart and the stars, so <c>.episode-still-frame</c> joined the reveal list in
/// <c>FavoriteButton.razor.css</c> - without it an unstarred episode heart is invisible at rest to a
/// sighted mouse user, because the component has no selector for its own positioned ancestor and each frame
/// is named by hand. <b>Nothing in the ruling above changes.</b> It is the same mechanism, the same
/// criterion, the same <b>F114</b> shape and the same narrowing to a hover-capable machine with no coarse
/// pointer; what moved is the number of frames, from three to four, and the number of record pages carrying
/// the failure, from two to three. The decision was route <b>(a)</b> again and it was asked in those terms
/// rather than assumed from the 2026-12-07 call. Recorded because a reader meeting a fourth frame here must
/// not have to work out from silence whether anyone weighed it.
/// </para>
/// <para>
/// <b>What gates any of this, measured rather than assumed.</b> Nothing in either suite cited 1.4.13
/// anywhere except this paragraph. The three reveals ARE pinned, by
/// <c>StyleContractTests.TheRatingTooltipIsRevealedByHoverByFocusAndByACoarsePointer</c>,
/// <c>AnUnmarkedHeartIsRevealedByEveryPointerAndByFocus</c> and
/// <c>AChipsRemoveControlIsHiddenOnlyWhereAPointerCanHoverAndIsRevealedByHoverFocusAndAFinger</c> - but
/// each of those is written as SC 3.3.2 or SC 2.1.1, and each asserts WHICH SELECTORS reveal, not
/// Dismissable, Hoverable or Persistent. <b>And no assertion anywhere counts test rows.</b> Every numeric
/// floor in both suites was read to check that, and not one of the thirty reads a <c>TheoryData</c> or a
/// row count: they count stylesheets, routable addresses, entries in the gate's own fixture catalog,
/// controls on a rendered page, and tab stops on one walk - which is what the <c>&gt;= 4</c> at the end of
/// this file counts, and <c>ObscuredFocusTests</c>' seven-or-nine as well. No enumeration of CATEGORIES is
/// offered here on purpose: the claim that matters is the one that was measured, which is that nothing
/// counts rows. So this file's eight theory rows and <c>ListChoicesFocusTests</c>' six could all be
/// deleted and both suites would stay green. What now fails when the inventory changes is
/// <c>StyleContractTests.ExactlyThreeThingsAreRevealedByHoverOrFocus</c>, which pins the six declarations
/// behind these three reveals and sends whoever adds a fourth straight back to this paragraph to
/// re-reason it. That is what this paragraph exists to tell the next reader.
/// </para>
/// <para>
/// <b>What satisfies this is a VISIBLE INDICATOR, not an outline.</b> SC 2.4.7 names no mechanism, and
/// <c>box-shadow</c> is the other common way to draw a ring - which is why
/// <see cref="Scripts.FocusRing"/> has always read and printed it. So a non-transparent outline OR a
/// non-transparent box-shadow passes, and a control with neither fails. Gating "an outline specifically"
/// would be a house rule stricter than the criterion while citing the criterion, which is rule T5 and the
/// same class of error as getting a criterion number wrong. This app draws every ring with an outline; the
/// alternative is accepted so that moving one to a shadow is a refactor and not a gate failure.
/// </para>
/// <para>
/// <b>Transparency disqualifies either mechanism</b>, because <c>outline: 3px solid transparent</c>
/// satisfies both of the obvious checks and is invisible. It is a real shape: it is how authors keep an
/// outline in the box model while removing it from the page, and <c>box-shadow</c> has the same shape.
/// <b>A limit, recorded rather than hidden:</b> the shadow test reads the computed value as text, so a
/// shadow LIST mixing a transparent layer with a visible one would read as not drawing. No control in
/// the app carries a box-shadow today, so the limit is not reachable here; the computed value is printed
/// beside every stop for whoever makes it reachable. (This paragraph has been wrong in both directions.
/// It once said no control had a shadow, which stopped being true when the favorite control grew an
/// opaque plate; it then described that plate, which stopped being true when the plate was replaced by
/// a disc drawn with a border -- a border because forced colors computes box-shadow to none.)
/// </para>
/// <para>
/// <b>The subject set covers the two extra states that are known tab stops.</b> Walking <c>/</c> loaded
/// and <c>/zzz</c> leaves out three controls that other tests prove ARE focusable: <c>a.reload</c> and
/// <c>button.dismiss</c> when the error bar is up, which <c>ObscuredFocusTests</c> counts, and
/// <c>.try-again</c> on the failed catalog, which <c>ControlBoundaryTests</c> renders. None of them was
/// ever read for a ring. Two more theory rows cover all three, and each names its own subject afterwards
/// rather than trusting the walk to have reached it.
/// </para>
/// </remarks>
[Collection(BrowserCollection.Name)]
public class FocusVisibleTests(BrowserGate gate, ITestOutputHelper output)
{
    /// <summary>
    /// Both nav layouts, the page types that carry controls of their own, and the two states that add
    /// controls to one.
    /// </summary>
    /// <remarks>
    /// <b>This summary said "both page types" through four additions.</b> It was true while the table held
    /// "/" and the not-found page; the series page, the games wall and a game's own page each joined it
    /// without the sentence moving, which is the stale-summary shape this project keeps finding. The rows
    /// below say what each is in the table FOR, and each of those claims is asserted by name after the walk.
    /// <para>
    /// The nav holds the same controls at both widths; what differs is the layout, with the links on a row
    /// under the brand below 48rem and beside it at or above. A width query can restyle a control at one
    /// width only, which a walk at a single viewport would miss. The not-found page adds the only
    /// anchor in Part A that sits inside running prose, which is the control whose ring is most likely to
    /// differ because it is an inline box rather than a padded one. The last two rows are the states this
    /// file used to miss: the failed catalog, whose Try again button is a tab stop, and the revealed
    /// error bar, whose Reload link and Dismiss button are two more. One viewport each is enough - what is
    /// new in them is the control, not the layout.
    /// </para>
    /// </remarks>
    public static TheoryData<string, int, int, bool, bool> Pages => new()
    {
        { "/", 320, 812, false, false },
        { "/", 1280, 1024, false, false },
        { Site.UnmatchedUrl, 320, 812, false, false },
        { Site.UnmatchedUrl, 1280, 1024, false, false },

        // A SERIES' OWN PAGE, for one control type that exists nowhere else on the site: the browser's
        // <details> disclosure, one per season. Every other keyboard stop in the app is a link, a button,
        // an input or a select, and "/" carries all four -- but a <summary> is none of them, it is the only
        // control here the app does not style itself, and a focus ring the user agent paints is exactly the
        // kind that a reset or a theme token can quietly remove. Both widths, because the ring is painted
        // over a control whose width is the page's.
        { Site.ShowUrl, 320, 812, false, false },
        { Site.ShowUrl, 1280, 1024, false, false },
        // THE GAMES WALL, for its sixty stars, its closed disclosures and its sort, at both widths.
        { "/games", 320, 812, false, false },
        { "/games", 1280, 1024, false, false },
        // A GAME'S OWN PAGE, which is the third record page and the only one of the three whose rating group
        // and heart sit over SQUARE artwork. It is here for the same reason the series page is: not for a
        // control type that exists nowhere else, but because the ring on this page's heart is pulled INSIDE
        // the button's border box by FavoriteButton.razor.css's negative outline-offset, and that offset is
        // computed from a disc whose containing block is named frame by frame. .game-box-frame is the fifth
        // of those names and the newest, so it is the one most likely to have been added to the reveal list
        // and left out of the ring's own reasoning. Both widths, because .game-art is one column below 48rem
        // and two above it, which moves the heart from over a full-width box to over a 15rem one.
        { Site.GameUrl, 320, 812, false, false },
        { Site.GameUrl, 1280, 1024, false, false },
        { "/", 1280, 1024, true, false },
        { "/", 1280, 1024, false, true },
    };

    [BrowserTheory]
    [MemberData(nameof(Pages))]
    public async Task EveryKeyboardStopPaintsAFocusRing(
        string address, int width, int height, bool failed, bool barUp)
    {
        await using var session = await gate.OpenAsync(width, height);

        if (failed)
            await session.FailTheCatalogAsync();

        await session.GotoAsync(address);

        if (failed)
            await session.StateSentenceAsync(PageSession.CouldNotLoad);
        else if (await session.Page.Locator(".catalog-state, .tv-state, .games-state").CountAsync() > 0)
            await session.GridAsync();   // all three tile walls page at Catalog.PageSize
        else if (await session.Page.Locator(".film-state, .show-state").CountAsync() > 0)
            await session.SubjectAsync();   // a record page: wait for the subject, never for a grid
        // A GAME'S OWN PAGE IS ITS OWN ARM AND COULD NOT SHARE EITHER OF THE TWO ABOVE. ".game-state" and
        // ".games-state" are different tokens to a class selector, so the wall's arm never matches it and a
        // walk here would have begun over a page still reading "Loading game" with no control on it but the
        // shell's -- six stops, which clears the floor at the end of this method. And dl.facts is no signal
        // either: the page guards its Details list on there being a fact to put in it. PageSession.GameAsync
        // records the whole reading.
        else if (await session.Page.Locator(".game-state").CountAsync() > 0)
            await session.GameAsync();

        // The bar is revealed with the same inline display: block the Blazor runtime writes.
        // ObscuredFocusTests' remarks set out why that is a simulation and why it is the honest one
        // available here: on a booted page nothing reveals #blazor-error-ui by itself.
        if (barUp)
        {
            Assert.True(await session.Page.EvaluateAsync<bool>(Scripts.RevealErrorBar));
            await session.Page.Locator("#blazor-error-ui .dismiss").WaitForAsync();
        }

        // The games wall's bound is counted from the page; see TabWalk.
        var presses = await TabWalk.PressesAtAsync(session.Page, address);

        var state = failed ? ", catalog failed" : barUp ? ", error bar up" : "";

        for (var press = 0; press < presses; press++)
        {
            if (await OutsideAsync(session)) break;
            await session.Page.Keyboard.PressAsync("Shift+Tab");
        }

        Assert.True(await OutsideAsync(session),
            $"{presses} Shift+Tab presses did not walk focus out of the document, so the forward walk would not "
            + "have started at the first stop. Focus is at " + await session.FocusedDescriptionAsync() + ".");

        var seen = new List<string>();
        output.WriteLine($"=== focus rings at {address} {width}x{height}{state} ===");

        var leftTheDocument = false;

        for (var press = 0; press < presses; press++)
        {
            await session.Page.Keyboard.PressAsync("Tab");

            var ring = await session.Page.EvaluateAsync<string[]>(Scripts.FocusRing);
            var (what, style, thickness, color, offset, shadow) =
                (ring[0], ring[1], ring[2], ring[3], ring[4], ring[5]);

            if (what == "(nothing is focused)")
            {
                leftTheDocument = true;
                break;
            }

            seen.Add(what);
            output.WriteLine($"  {what}: outline {style} {thickness} {color}, offset {offset}, "
                             + $"box-shadow {shadow}");

            // ONE assertion over both mechanisms, for the reason the class remarks give: 2.4.7 asks for a
            // visible indicator by ANY means. It replaced three, of which the first was a bare
            // Assert.NotEqual("none", style) - so the mutation this gate is most likely to meet, a reset
            // landing outline-style: none, failed with
            // `Expected: Not "none" / Actual: "none"` and no context, while the two exotic shapes got full
            // prose. Which of the three shapes was found is now said in the message.
            var outlineDraws = style != "none" && thickness != "0px" && !Scripts.InvisibleRingColours.Contains(color);

            // A shadow counts when it is drawn in something. The computed value serializes its color, so
            // `box-shadow: 0 0 0 3px transparent` - the exact mirror of the transparent outline - reads as
            // rgba(0, 0, 0, 0) and does not count. See the class remarks for the shadow-list limit.
            var shadowDraws = shadow != "none"
                              && !shadow.Contains("rgba(0, 0, 0, 0)", StringComparison.Ordinal);

            var found = style == "none" ? "outline-style is none"
                : thickness == "0px" ? $"its {style} outline in {color} is 0px wide"
                : $"its {thickness} {style} outline is drawn in {color}, which is invisible";

            Assert.True(outlineDraws || shadowDraws,
                $"{what} on {address} at {width}x{height}{state} paints no visible focus indicator when it "
                + $"takes keyboard focus: {found}, and box-shadow reads {shadow}. SC 2.4.7 Focus Visible, "
                + "Level AA, which asks for a visible indicator by ANY means - a non-transparent outline "
                + "or a non-transparent box-shadow each satisfy it, and this control has neither. "
                + "app.css's global :focus-visible rule should have supplied one, so something is overriding "
                + "it for this control: a reset or a more specific rule. The three shapes this catches are a reset "
                + "landing outline-style: none; an outline of zero width; and outline: 3px solid transparent, "
                + "which is how an author keeps an outline in the box model while taking it off the page.");
        }

        // A walk that ran out of presses has checked a PREFIX of the tab order and says nothing about the rest, and
        // until this assertion existed it read as a pass: the loop above simply ended. ObscuredFocusTests fails
        // the same way for the same reason. The bound is TabWalk's, sized for the real library.
        Assert.True(leftTheDocument,
            $"{presses} Tab presses at {address} {width}x{height}{state} never left the document, so the "
            + "walk never completed a cycle and only these stops were checked for a focus ring, a prefix of the "
            + "tab order: " + string.Join(", ", seen));

        // THE SUBJECTS each extra state exists for, named and not counted (rule T1): a count survives one
        // subject being swapped for another, and a walk that never reached the state's own control would
        // leave the loop above reporting on the ordinary page while reading as though it had covered this
        // one. Both sets are proved to be tab stops elsewhere - ObscuredFocusTests walks the movies page with
        // the bar up, ControlBoundaryTests renders Try again on the failed page - so their absence here is
        // a broken walk, not a conformant page.
        if (failed)
            Assert.Contains(seen, s => s.Contains(".try-again", StringComparison.Ordinal));

        if (barUp)
        {
            Assert.Contains(seen, s => s.Contains(".reload", StringComparison.Ordinal));
            Assert.Contains(seen, s => s.Contains(".dismiss", StringComparison.Ordinal));
        }

        // And the control the series page is in this table FOR. A walk that reached the shell and stopped
        // would clear the floor below while saying nothing about the one stop in this app whose ring the
        // user agent paints rather than app.css. ShowDetailTests counts the three disclosures in the
        // markup, so their absence here is a broken walk and not a page without seasons.
        if (address == Site.ShowUrl)
        {
            Assert.Contains(seen, s => s.Contains("summary", StringComparison.OrdinalIgnoreCase));

            // AND THE TWO MARKS IN THE RECORD PAGE'S OWN SECTION. The rating group is the only radio group
            // in the app, and a radio's ring is painted by the user agent over a control the user agent
            // also DRAWS -- the case app.css's own :focus-visible rule is least likely to be reaching, and
            // the one a reset is most likely to flatten. The group is one stop because its ten inputs
            // share a name, so this is also the walk's own check that the grouping survived: ungrouped,
            // ten descriptions would appear here instead of one. RecordPageMarksTests counts both
            // controls in the markup, so an absence here is a broken walk and not a page without marks.
            Assert.Contains(seen, s => s.Contains("[name=your-rating]", StringComparison.Ordinal));
            Assert.Contains(seen, s => s.Contains("tile-fav", StringComparison.Ordinal));
        }

        // AND THE SAME TWO MARKS ON A GAME'S OWN PAGE, named rather than counted for the reason above. The
        // rating group is asserted here as well as on the series page because the ring it paints is the user
        // agent's over a control the user agent draws, and this page is the one where that control sits in
        // .game-art rather than in a poster column -- a different grid, a different stacking context and a
        // different ancestor for a reset to reach it through. GameDetailTests counts both controls in the
        // markup, so an absence here is a broken walk and not a page without marks.
        if (address == Site.GameUrl)
        {
            Assert.Contains(seen, s => s.Contains("[name=your-rating]", StringComparison.Ordinal));
            Assert.Contains(seen, s => s.Contains("tile-fav", StringComparison.Ordinal));
        }

        // AND THE FAVORITE CONTROL ON THE WALL, which is the one control in this app a reader meets sixty
        // copies of -- so it is also the one whose focus ring being invisible would be invisible sixty times.
        // IT IS NOW ABSOLUTELY POSITIONED OVER THE POSTER, and it is still a stop: an absolute position
        // moves where a control is PAINTED and not where it sits in the tab order, which is DOM order -- the
        // heart is the tile's second child, after the link, in both placements. (An earlier note here said
        // this walk reached the control "only because it is IN FLOW", and that an overlay would turn axe's
        // target-size into an INCOMPLETE. Both halves were wrong. Tab order does not read layout, and
        // axe-core consults paint order through hasVisualOverlap, so a target painted ABOVE its neighbour
        // passes rather than going incomplete. What the overlay does cost is the focus ring's own 3:1 over
        // arbitrary artwork, which is why FavoriteButton.razor.css pulls outline-offset to -13.4px and draws
        // the ring over the control's own opaque disc -- the ring this walk reads is therefore INSIDE the
        // button's border box here, which is the one place in the app where that is true.)
        // WHAT THIS ROW CANNOT SEE, recorded because it was learned the hard way: it reads COMPUTED STYLE
        // and not pixels. An inward ring is painted beneath an absolutely positioned descendant, so for a
        // whole redesign this control reported outline: 3px solid var(--accent) while showing the reader
        // nothing, and this row passed. The fix is isolation: isolate on the button with z-index: -1 on
        // the disc, in that file. A ring this row calls present can still be covered by the author's own
        // paint order, and only a look at the rendered page settles it.
        // The failed arm renders no grid at all, so it is excluded rather than left to fail for the wrong
        // reason. CatalogTests counts the tiles in the gate's own fixture, so an absence here is a broken
        // walk and not a wall without tiles.
        if (address is "/" or "/games" && !failed)
            Assert.Contains(seen, s => s.Contains("tile-fav", StringComparison.Ordinal));

        // Rule T1. THE LEANEST BOOTED PAGE OFFERS SEVEN STOPS: the skip link, the brand link, the FOUR nav
        // links - Movies, TV, Games and Lists - and then at least one control of the page's own, which is
        // the in-prose link on the not-found page and Try again on the failed one, each of which has
        // exactly one where other pages have many. This said THREE nav links until the count was
        // re-read against NavMenu.Items; Games made four on 2026-12-28 and the sentence had not moved.
        // The floor stays at SIX rather than being raised to seven, deliberately: it is here to catch a
        // walk that stopped early and left the loop asserting nothing while reading as though it had
        // covered the page, and NavMenuTests is what holds the nav to its four links. A floor that also
        // counted the nav would fail here, in the focus-ring suite, for a change to the navigation.
        Assert.True(seen.Count >= 6,
            $"The tab walk at {address} {width}x{height}{state} found {seen.Count} focusable stop(s) and "
            + "so proved nothing about the focus ring. Every booted page offers at least the skip link, "
            + "the brand link, four nav links and one page control - seven on the leanest of them, against "
            + "a floor of six. Stops: " + string.Join(", ", seen));
    }

    private static Task<bool> OutsideAsync(PageSession session) =>
        session.Page.EvaluateAsync<bool>(
            "() => !document.activeElement || document.activeElement === document.body"
            + " || document.activeElement === document.documentElement");
}
