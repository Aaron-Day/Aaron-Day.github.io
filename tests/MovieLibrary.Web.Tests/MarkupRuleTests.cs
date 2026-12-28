using AngleSharp.Dom;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The markup rules driven against markup written here by hand, good and bad. This file is the reason
/// MarkupContractTests is worth anything.
/// <para>
/// The app has two pages, one image and four controls, so most of these rules loop over an element set
/// that is empty or has one member in it. A loop over an empty collection PASSES, and in the output it
/// reads exactly like a loop that checked something -- and the usual proof, breaking an assertion to watch
/// it fail, cannot detect the difference, because the mutation passes too and the exercise then certifies
/// a vacuous test as proven. Separating the rule from the discovery is what fixes that: here the rule
/// meets markup chosen to exercise it, so its logic is proven whatever the app currently contains.
/// </para>
/// <para>
/// The negative cases matter as much as the positive ones. Every rule below has at least one test for
/// correct markup it must NOT flag, because the failure mode of an accessibility gate is not missing a
/// defect: it is crying wolf once too often and being switched off.
/// </para>
/// </summary>
public class MarkupRuleTests
{
    private static IElement Markup(string html) => MarkupRules.Parse(html);

    private static void Flags(IReadOnlyList<string> violations, string mustMention)
    {
        var message = Assert.Single(violations);
        Assert.Contains(mustMention, message, StringComparison.OrdinalIgnoreCase);
    }

    private static void Allows(IReadOnlyList<string> violations) =>
        Assert.True(violations.Count == 0,
            "the rule flagged markup that is correct:\n" + string.Join("\n", violations));

    // ------------------------------------------------------------------ headings

    [Theory]
    [InlineData("<p>no heading here</p>", "no <h1> at all")]
    [InlineData("<h1>One</h1><h1>Two</h1>", "2 <h1> elements")]
    public void TheOneHeadingRuleCatchesBothNoneAndTwo(string html, string mentions) =>
        Flags(MarkupRules.ExactlyOneTopLevelHeading(Markup(html)), mentions);

    [Fact]
    public void TheOneHeadingRuleAllowsExactlyOne() =>
        Allows(MarkupRules.ExactlyOneTopLevelHeading(Markup("<h1>Films</h1><h2>Recent</h2>")));

    [Fact]
    public void TheHeadingOrderRuleCatchesASkippedLevel() =>
        Flags(MarkupRules.HeadingLevelsNeverSkipALevel(Markup("<h1>Films</h1><h3>Recent</h3>")), "skipping <h2>");

    [Fact]
    public void TheHeadingOrderRuleAllowsComingBackUpALevel()
    {
        // h1 h2 h3 h2 is a correct outline: the second h2 closes the h3's section and opens a sibling of
        // the first h2. Only a downward jump of more than one invents a level that does not exist.
        Allows(MarkupRules.HeadingLevelsNeverSkipALevel(
            Markup("<h1>A</h1><h2>B</h2><h3>C</h3><h2>D</h2>")));
    }

    [Fact]
    public void TheHeadingOrderRuleIgnoresAHeadingNoReaderCanReach() =>
        Allows(MarkupRules.HeadingLevelsNeverSkipALevel(
            Markup("<h1>A</h1><div aria-hidden=\"true\"><h4>decorative</h4></div>")));

    [Fact]
    public void TheFocusableHeadingRuleCatchesABareH1() =>
        Flags(MarkupRules.TopLevelHeadingIsExplicitlyFocusable(Markup("<h1>Films</h1>")), "tabindex");

    [Fact]
    public void TheFocusableHeadingRuleIsSatisfiedByMinusOneAndNotByZero()
    {
        Allows(MarkupRules.TopLevelHeadingIsExplicitlyFocusable(Markup("<h1 tabindex=\"-1\">Films</h1>")));
        // tabindex="0" would put a heading in the tab order, which is a Tab stop that does nothing.
        Flags(MarkupRules.TopLevelHeadingIsExplicitlyFocusable(Markup("<h1 tabindex=\"0\">Films</h1>")), "tabindex");
    }

    // ------------------------------------------------------------------ the document title

    [Theory]
    [InlineData("", "empty")]
    [InlineData("   ", "empty")]
    [InlineData("Films", "does not end with")]
    public void TheTitleRuleCatchesATitleThatDoesNotNameTheSite(string title, string mentions) =>
        Assert.Contains(mentions,
            string.Join(" ", MarkupRules.TitleDescribesTheRouteItself(title, "Film and TV library")),
            StringComparison.OrdinalIgnoreCase);

    [Fact]
    public void TheTitleRuleCatchesTheHostPageTitleShowingThrough()
    {
        // This is the case a presence check cannot see, and the reason the rule is not a presence check:
        // index.html has a static title, so a page that forgets PageTitle still HAS one.
        var violations = MarkupRules.TitleDescribesTheRouteItself("Film and TV library", "Film and TV library");

        Assert.Contains(violations, v => v.Contains("sets no PageTitle of its own", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTitleRuleAllowsARouteThatNamesItselfAndTheSite() =>
        Allows(MarkupRules.TitleDescribesTheRouteItself("Films - Film and TV library", "Film and TV library"));

    // ------------------------------------------------------------------ images

    [Fact]
    public void TheAltRuleCatchesAMissingAttribute() =>
        Flags(MarkupRules.EveryImageHasAnAltAttribute(Markup("<img src=\"poster.jpg\" width=\"1\" height=\"1\">")),
              "no alt attribute");

    [Fact]
    public void TheAltRuleAcceptsAnEmptyAltBecauseThatIsHowADecorativeImageIsMarked()
    {
        // alt="" and a missing alt look identical in a browser and read as opposites to a screen reader:
        // one prunes the image from the tree, the other makes the reader announce the file name.
        Allows(MarkupRules.EveryImageHasAnAltAttribute(
            Markup("<img src=\"tmdb-logo.svg\" alt=\"\" width=\"489\" height=\"35\">")));
    }

    [Theory]
    [InlineData("<img src=\"a.png\" alt=\"\">")]
    [InlineData("<img src=\"a.png\" alt=\"\" width=\"489\">")]
    [InlineData("<img src=\"a.png\" alt=\"\" width=\"100%\" height=\"35\">")]
    [InlineData("<img src=\"a.png\" alt=\"\" width=\"-1\" height=\"35\">")]
    public void TheImageSizeRuleNeedsTwoValidIntegersAndNotAPercentage(string html) =>
        Flags(MarkupRules.EveryImageHasExplicitWidthAndHeight(Markup(html)), "width or height");

    [Fact]
    public void TheImageSizeRuleAllowsTwoIntegers() =>
        Allows(MarkupRules.EveryImageHasExplicitWidthAndHeight(
            Markup("<img src=\"a.svg\" alt=\"\" width=\"489\" height=\"35\">")));

    // ------------------------------------------------------------------ nested widgets

    [Theory]
    [InlineData("<button type=\"button\">Save <a href=\"/help\">help</a></button>")]
    [InlineData("<a href=\"/x\">Open <button type=\"button\">Close</button></a>")]
    [InlineData("<div role=\"checkbox\" tabindex=\"0\"><input type=\"text\"></div>")]
    public void TheNestedWidgetRuleCatchesAControlInsideAControl(string html) =>
        Flags(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(Markup(html)), "nested inside another");

    [Fact]
    public void TheNestedWidgetRuleAllowsTheImplicitLabelPattern()
    {
        // The canonical form, and Task 8's filters will be full of it. HTML permits a label's own labeled
        // control inside it; a rule that flagged this would be unusable from the first filter onwards.
        Allows(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(
            Markup("<label><input type=\"checkbox\"> Watched</label>")));
    }

    [Theory]
    [InlineData("<details><summary>More</summary><p>Detail</p></details>")]
    [InlineData("<video controls><a href=\"film.mp4\">Download the film</a></video>")]
    [InlineData("<audio controls><a href=\"t.mp3\">Download</a></audio>")]
    [InlineData("<main tabindex=\"-1\"><button type=\"button\">Save</button></main>")]
    [InlineData("<button type=\"button\"><span tabindex=\"-1\">x</span> Dismiss</button>")]
    [InlineData("<button type=\"button\"><span aria-hidden=\"true\">x</span> Dismiss</button>")]
    public void TheNestedWidgetRuleAllowsTheNestingsThatAreCorrect(string html) =>
        Allows(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(Markup(html)));

    [Fact]
    public void TheNestedWidgetRuleLeavesCompositeWidgetsAlone()
    {
        // A composite widget legitimately owns focusable children. Putting listbox, grid, tablist or menu
        // in the outer set would make the rule fail on correct ARIA, which is the one thing it must not do.
        Allows(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(
            Markup("<div role=\"tablist\"><button type=\"button\" role=\"tab\">One</button></div>")));
        Allows(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(
            Markup("<select><option>One</option></select>")));
    }

    // ------------------------------------------------------------------ accessible names

    [Theory]
    [InlineData("<button type=\"button\"><svg aria-hidden=\"true\"></svg></button>")]
    [InlineData("<a href=\"/x\"><img src=\"i.png\" alt=\"\" width=\"1\" height=\"1\"></a>")]
    [InlineData("<button type=\"button\"><span aria-hidden=\"true\">x</span></button>")]
    [InlineData("<input type=\"text\">")]
    public void TheAccessibleNameRuleCatchesAControlWithNothingToAnnounce(string html) =>
        Flags(MarkupRules.EveryInteractiveElementHasAnAccessibleName(Markup(html)), "no accessible name");

    [Theory]
    [InlineData("<button type=\"button\" aria-label=\"Dismiss error\"><span aria-hidden=\"true\">x</span></button>")]
    [InlineData("<button type=\"button\"><svg aria-hidden=\"true\"></svg><span class=\"visually-hidden\">Menu</span></button>")]
    [InlineData("<a href=\"/x\">Back to the library</a>")]
    [InlineData("<a href=\"/x\"><img src=\"i.png\" alt=\"Open the film\" width=\"1\" height=\"1\"></a>")]
    [InlineData("<label for=\"q\">Search</label><input type=\"text\" id=\"q\">")]
    [InlineData("<label>Search <input type=\"text\"></label>")]
    [InlineData("<span id=\"lbl\">Search</span><input type=\"text\" aria-labelledby=\"lbl\">")]
    [InlineData("<input type=\"submit\" value=\"Apply\">")]
    [InlineData("<input type=\"submit\">")]
    [InlineData("<button type=\"button\" title=\"Dismiss\"></button>")]
    [InlineData("<input type=\"text\" placeholder=\"Title or director\">")]
    public void TheAccessibleNameRuleFindsANameEveryWayTheAlgorithmOffersOne(string html) =>
        Allows(MarkupRules.EveryInteractiveElementHasAnAccessibleName(Markup(html)));

    [Fact]
    public void TheAccessibleNameRuleCountsVisuallyHiddenTextBecauseAReaderDoes()
    {
        // An icon button's whole name can be its visually-hidden span, as FavoriteButton's is beside its
        // aria-hidden heart. A name computation that dropped it would report the real app's own correct
        // markup as a nameless button.
        var toggle = Markup("<button type=\"button\"><span class=\"visually-hidden\">Menu</span></button>")
            .QuerySelector("button")!;

        Assert.Equal("Menu", MarkupRules.AccessibleName(toggle));
        Assert.Equal("", MarkupRules.TextOf(toggle, visibleOnly: true));
    }

    [Fact]
    public void TheAccessibleNameRulePrefersAriaLabeledByOverEverythingElse()
    {
        var control = Markup("<span id=\"real\">Director</span>"
                             + "<input type=\"text\" id=\"q\" aria-labelledby=\"real\" aria-label=\"ignored\" "
                             + "placeholder=\"also ignored\">")
            .QuerySelector("input")!;

        Assert.Equal("Director", MarkupRules.AccessibleName(control));
    }

    // ------------------------------------------------------------------ label in name

    [Theory]
    [InlineData("<button type=\"button\" aria-label=\"Submit\">Send</button>")]
    [InlineData("<a href=\"/x\" aria-label=\"Films\">Back to the library</a>")]
    public void TheLabelInNameRuleCatchesALabelThatDropsTheVisibleWords(string html) =>
        Flags(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(Markup(html)), "does not contain it");

    [Fact]
    public void TheLabelInNameRuleIgnoresTextThatIsNotVisible()
    {
        // The pattern this rule is most likely to be wrong about. SC 2.5.3 is about text presented
        // VISUALLY: a visually-hidden span is in the accessible name and is not on the screen, so a naive
        // "the visible text must appear in the label" rule reports this correct button as a defect the
        // moment it gains a label. The dismiss button is the same shape with an aria-hidden glyph.
        Allows(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(Markup(
            "<button type=\"button\" aria-label=\"Open the menu\">"
            + "<span class=\"visually-hidden\">Menu</span></button>")));

        Allows(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(Markup(
            "<button type=\"button\" aria-label=\"Dismiss error\">"
            + "<span aria-hidden=\"true\">x</span></button>")));
    }

    [Theory]
    [InlineData("<button type=\"button\" aria-label=\"apply filters\">Apply filters</button>")]
    [InlineData("<button type=\"button\" aria-label=\"Apply filters now\">Apply filters:</button>")]
    [InlineData("<button type=\"button\" aria-label=\"Apply  filters\">Apply\n filters</button>")]
    public void TheLabelInNameRuleNormalizesCasePunctuationAndWhitespace(string html) =>
        Allows(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(Markup(html)));

    [Fact]
    public void TheLabelInNameRuleComparesOnlyTheVisibleHalfOfAMixedControl()
    {
        // Visible text AND a visually-hidden clarification on the same control -- a common idiom, and the
        // case that proves the COMPARISON has to use the visible half and not merely the subject filter.
        // The accessible name contains the words on the screen; it does not contain the hidden ones and is
        // not required to. Without this test, changing visibleOnly to false in the comparison survives,
        // because every other labeled control in the suite has no visible text at all and so never
        // reaches the comparison. Found by mutating the rule, which is the only way it could be found.
        Allows(MarkupRules.AnAriaLabelContainsTheVisibleTextItReplaces(MarkupRules.Parse(
            "<button type=\"button\" aria-label=\"Apply filters\">Apply filters"
            + "<span class=\"visually-hidden\">to the film list</span></button>")));
    }

    [Fact]
    public void TheNestedWidgetCarveOutAppliesToALabelThatIsAlsoDeclaredAWidget()
    {
        // The implicit-label carve-out is not reachable through a plain <label>, which has no widget role
        // and so is never an outer element. This is the case that makes it live: an explicit role turns the
        // label into a leaf widget, and its own labeled control inside it is still correct markup.
        Allows(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(
            Markup("<label role=\"button\"><input type=\"checkbox\"> Watched</label>")));

        // ...and the carve-out is its own control only. A second control in there is a real nesting.
        Flags(MarkupRules.NoFocusableWidgetIsNestedInsideAnother(
                  Markup("<label role=\"button\"><input type=\"checkbox\"> Watched "
                         + "<a href=\"/help\">help</a></label>")),
              "nested inside another");
    }

    [Fact]
    public void TheSkipLinkIsNotTreatedAsVisibleTextWhileItIsOffScreen()
    {
        // The skip link carries .visually-hidden-focusable on itself rather than on a child, so a rule that
        // only inspected descendants would read "Skip to main content" as text on the screen. Nothing in
        // parsed markup has focus, so the unfocused state is the only one this half can see; the focused
        // state, where the text really is visible, is Task 4b's.
        var skip = MarkupRules.Parse(
                "<a class=\"skip-link visually-hidden-focusable\" href=\"#main-content\">Skip to main content</a>")
            .QuerySelector("a")!;

        Assert.Equal("Skip to main content", MarkupRules.AccessibleName(skip));
        Assert.Equal("", MarkupRules.TextOf(skip, visibleOnly: true));
    }

    [Fact]
    public void TheLabelInNameRuleDoesNotApplyToAControlWithNoLabelAtAll() =>
        Assert.Empty(MarkupRules.ElementsWhoseLabelReplacesVisibleText(
            Markup("<button type=\"button\">Apply filters</button>")));

    // ------------------------------------------------------------------ tab order

    [Theory]
    [InlineData("1")]   // the value people actually write, and the boundary: > 0, not > 1
    [InlineData("3")]
    [InlineData("32767")]
    public void ThePositiveTabIndexRuleCatchesEveryPositiveValueIncludingOne(string tabindex) =>
        Flags(MarkupRules.NoElementHasAPositiveTabIndex(
                  Markup("<button type=\"button\" tabindex=\"" + tabindex + "\">Go</button>")),
              "positive tabindex");

    [Theory]
    [InlineData("<main tabindex=\"-1\">content</main>")]
    [InlineData("<div tabindex=\"0\">widget</div>")]
    public void ThePositiveTabIndexRuleAllowsZeroAndMinusOne(string html) =>
        Allows(MarkupRules.NoElementHasAPositiveTabIndex(Markup(html)));

    // ------------------------------------------------------------------ id references

    [Theory]
    [InlineData("<input type=\"text\" aria-labelledby=\"gone\">")]
    [InlineData("<input type=\"text\" aria-describedby=\"gone\">")]
    [InlineData("<div role=\"group\" aria-owns=\"gone\"></div>")]
    [InlineData("<label for=\"gone\">Search</label>")]
    public void TheIdReferenceRuleCatchesADanglingReference(string html) =>
        Flags(MarkupRules.EveryIdReferenceResolves(Markup(html)), "no element with that id");

    [Fact]
    public void TheIdReferenceRuleSplitsTheSpaceSeparatedListInsteadOfReadingItAsOneId()
    {
        // The trap. Every one of these attributes takes a list, so an implementation that looked up the
        // whole attribute value as a single id would report correct markup as broken on its first use --
        // and would also miss the real case below, where only the second id is missing.
        Allows(MarkupRules.EveryIdReferenceResolves(Markup(
            "<span id=\"a\">Title</span><span id=\"b\">required</span>"
            + "<input type=\"text\" aria-labelledby=\"a b\">")));

        Flags(MarkupRules.EveryIdReferenceResolves(Markup(
                  "<span id=\"a\">Title</span><input type=\"text\" aria-labelledby=\"a gone\">")),
              "gone");
    }

    [Fact]
    public void TheIdReferenceRuleAllowsACollapsedControlToPointAtSomethingNotYetInTheDom()
    {
        // axe deliberately passes this: when aria-expanded="false" the controlled element may legitimately
        // not have been rendered yet. Task 4b runs axe over the same markup, so this half carves out the
        // same case -- a rule stricter here than there is a rule that disagrees with the other half of its
        // own gate.
        Allows(MarkupRules.EveryIdReferenceResolves(Markup(
            "<button type=\"button\" aria-expanded=\"false\" aria-controls=\"drawer\">Menu</button>")));
    }

    [Fact]
    public void TheIdReferenceRuleStillFailsAnExpandedControlPointingNowhere()
    {
        // The other side of the exception: once the control says it is expanded, the thing it controls has
        // to be there. Without this the carve out above would amount to never checking aria-controls.
        Flags(MarkupRules.EveryIdReferenceResolves(Markup(
                  "<button type=\"button\" aria-expanded=\"true\" aria-controls=\"drawer\">Menu</button>")),
              "drawer");
    }

    [Fact]
    public void TheIdReferenceRuleResolvesAnExpandedDisclosureAgainstItsList() =>
        Allows(MarkupRules.EveryIdReferenceResolves(Markup(
            "<button type=\"button\" aria-expanded=\"true\" aria-controls=\"nav-links\">Menu</button>"
            + "<ul class=\"nav-links\" id=\"nav-links\" role=\"list\"><li><a href=\"movies\">Films</a></li></ul>")));

    [Fact]
    public void TheFailableReferenceCountLeavesOutTheOneTheRuleCanNeverFailOn()
    {
        // The difference the contract's coverage count has to be built on. This markup is a closed
        // disclosure on a first render, and it is one id reference the rule is incapable of failing: counting it
        // reported the contract as covered over a subject set that was entirely carved out.
        var markup = Markup(
            "<button type=\"button\" aria-expanded=\"false\" aria-controls=\"drawer\">Menu</button>");

        Assert.Single(MarkupRules.IdReferences(markup));
        Assert.Empty(MarkupRules.FailableIdReferences(markup));
    }

    [Fact]
    public void TheFailableReferenceCountKeepsEveryReferenceTheRuleCanStillFailOn()
    {
        // The other side: the carve-out is narrow -- one attribute, one state. An expanded control, a
        // label's for and a description are all failable, which is what makes the skip expire when Task 8
        // adds the filter controls rather than being permanent.
        var markup = Markup(
            "<button type=\"button\" aria-expanded=\"true\" aria-controls=\"drawer\">Menu</button>"
            + "<label for=\"q\">Search</label>"
            + "<input type=\"text\" id=\"q\" aria-describedby=\"hint\">");

        Assert.Equal(3, MarkupRules.FailableIdReferences(markup).Count);
    }

    // ------------------------------------------------------------------ real ARIA attribute names

    [Theory]
    [InlineData("<div role=\"group\" aria-labeledby=\"t\"></div>", "aria-labelledby")]      // the one that shipped
    [InlineData("<div role=\"group\" aria-lablledby=\"t\"></div>", "aria-labelledby")]      // two edits out
    [InlineData("<input aria-decribedby=\"h\">", "aria-describedby")]
    [InlineData("<input aria-require=\"true\">", "aria-required")]
    [InlineData("<div aria-role=\"button\"></div>", "not an ARIA attribute")]                // role is not aria-role
    [InlineData("<div aria-hidden-focus=\"true\"></div>", "not an ARIA attribute")]           // an axe RULE name
    [InlineData("<div aria-=\"\"></div>", "not an ARIA attribute")]
    public void AMisspelledAriaAttributeIsFlaggedAndTheMessagePointsAtTheRealName(string html, string mustMention)
        => Flags(MarkupRules.EveryAriaAttributeIsARealOne(Markup(html)), mustMention);

    /// <remarks>
    /// The near-misses matter more than the hits. aria-describedat was a real ARIA 1.1 PROPOSAL and axe carries
    /// it in a separate table marked unsupported, so it is exactly the shape of name a reader would wave
    /// through; data-* is the convention the closed list is accused of blocking and does not touch; and
    /// aria-braillelabel is an ARIA 1.3 name axe 4.14.0 already knows, which pins that this list tracks axe
    /// rather than a hand-read of ARIA 1.2.
    /// </remarks>
    [Theory]
    [InlineData("<div role=\"group\" aria-labelledby=\"t\"></div>")]
    [InlineData("<input aria-describedby=\"h\" aria-invalid=\"true\" aria-required=\"true\">")]
    [InlineData("<div aria-braillelabel=\"x\" aria-description=\"y\" aria-actions=\"z\"></div>")]
    [InlineData("<div aria-grabbed=\"false\" aria-dropeffect=\"none\"></div>")]
    [InlineData("<div data-labeledby=\"t\" data-whatever=\"x\" role=\"group\"></div>")]
    [InlineData("<div class=\"aria-ish\" id=\"aria-labeledby\"></div>")]
    public void EveryRealAriaAttributeIsAllowedAndNothingOutsideThePrefixIsTouched(string html)
        => Allows(MarkupRules.EveryAriaAttributeIsARealOne(Markup(html)));

    [Theory]
    [InlineData("<div aria-describedat=\"u\"></div>", "aria-describedby")]
    [InlineData("<div aria-colindextext=\"x\"></div>", "aria-colindex")]
    public void AnAriaNameAxeDoesNotCarryIsFlagged(string html, string mustMention)
        => Flags(MarkupRules.EveryAriaAttributeIsARealOne(Markup(html)), mustMention);

    /// <remarks>
    /// The rule above catches a misspelling in MARKUP. It cannot catch one in a string literal inside
    /// MarkupRules itself, which is where three of the four instances of this bug actually lived --
    /// AccessibleName, HasAuthorLabel and this array all read "aria-labeledby", so the engine agreed with the
    /// defect it was grading. This is the eight lines that would have caught the array on the day it was
    /// written. "for" is in it on purpose: it is a host-language IDREF attribute, not an ARIA one.
    /// </remarks>
    /// <remarks>
    /// The other half of the lockstep with <c>AxeBundleTests</c>, which has the axe bundle and asserts that
    /// axe's own table holds 52 names. This project has the mirror and cannot see that bundle; that project
    /// cannot see this list. The count is the one fact both can state, so both literals move together or one
    /// of the two tests fails. Without this half, the mirror could be edited freely and only axe moving would
    /// ever be noticed.
    /// </remarks>
    [Fact]
    public void TheAriaAllowlistHoldsEveryNameAxeCarriesAndTheCountIsPinnedOnThisSideToo()
    {
        Assert.Equal(52, MarkupRules.AriaAttributeCount);

        // Spot members rather than the whole list: enough that a list which parsed into something unrelated,
        // or lost its ARIA 1.3 names, cannot pass on the count alone.
        foreach (var name in new[]
                 { "aria-labelledby", "aria-describedby", "aria-braillelabel", "aria-actions", "aria-grabbed" })
            Assert.True(MarkupRules.IsAnAriaAttribute(name), name + " left the allowlist.");

        Assert.False(MarkupRules.IsAnAriaAttribute("aria-labeledby"));
    }

    [Fact]
    public void EveryIdReferenceAttributeIsARealAriaAttributeOrTheHostLanguageFor()
    {
        var notReal = MarkupRules.IdReferenceAttributes
            .Where(a => a != "for" && !MarkupRules.IsAnAriaAttribute(a))
            .ToList();

        Assert.True(notReal.Count == 0,
            "MarkupRules.IdReferenceAttributes names attributes that do not exist, so the id-reference rule "
            + "silently reads nothing for them: " + string.Join(", ", notReal));

        Assert.Contains("for", MarkupRules.IdReferenceAttributes);
        Assert.True(MarkupRules.IdReferenceAttributes.Length >= 5,
            "The array lost an attribute, so whatever it pointed at is no longer checked to resolve.");
    }
    // ------------------------------------------------------------------ a name the role forbids

    /// <remarks>
    /// The first case is the defect verbatim, as Worklist.razor shipped it for eight days: a bare div with a
    /// tabindex and an aria-labelledby, which a hand-run axe scan reported and nothing in the build did.
    /// </remarks>
    [Theory]
    [InlineData("<div class=\"worklist-panel\" tabindex=\"-1\" aria-labelledby=\"t\"></div>", "role generic")]
    [InlineData("<div class=\"worklist-panel\" tabindex=\"-1\" aria-labelledby=\"t\"></div>", "role=\"group\"")]
    [InlineData("<span aria-label=\"Close\"></span>", "role generic")]
    [InlineData("<pre aria-label=\"Output\">x</pre>", "role generic")]
    [InlineData("<b aria-label=\"x\">y</b>", "role generic")]
    [InlineData("<p aria-label=\"Summary\">x</p>", "role paragraph")]
    [InlineData("<em aria-label=\"x\">y</em>", "role emphasis")]
    [InlineData("<strong aria-label=\"x\">y</strong>", "role strong")]
    [InlineData("<code aria-label=\"x\">y</code>", "role code")]
    [InlineData("<sup aria-label=\"x\">y</sup>", "role superscript")]
    // The three HTML-AAM gives no role to at all, so a browser exposes them as generic and axe reports
    // every one of them through its no-role branch. Measured, not assumed.
    [InlineData("<abbr aria-label=\"WCAG\">x</abbr>", "role generic")]
    [InlineData("<cite aria-label=\"x\">y</cite>", "role generic")]
    [InlineData("<label aria-label=\"x\">y</label>", "role generic")]
    public void ANameOnARoleThatForbidsOneIsFlagged(string html, string mustMention)
        => Flags(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)), mustMention);

    /// <remarks>
    /// A role written by hand gets different advice from one inherited from the tag: there is nothing to add,
    /// so the author is told that the role and the name cannot both be right.
    /// </remarks>
    [Theory]
    [InlineData("<div role=\"paragraph\" aria-label=\"x\"></div>", "declared paragraph")]
    [InlineData("<div role=\"paragraph\" aria-label=\"x\"></div>", "one of the two is wrong")]
    [InlineData("<div role=\"mark\" aria-labelledby=\"t\"></div>", "declared mark")]
    public void ANameOnADeclaredRoleThatForbidsOneSaysSoAndDoesNotAskForAnotherRole(string html, string mustMention)
        => Flags(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)), mustMention);

    /// <remarks>
    /// role="presentation" plus a name is the case where the DECLARED role is not the one that decides: the
    /// name is a global ARIA property, so ARIA's presentational role conflict throws the role away and the
    /// implicit one applies. On a div that is generic, which still forbids the name; on a nav it is
    /// navigation, which permits it, and the test below keeps that from being flagged.
    /// </remarks>
    [Theory]
    [InlineData("<div role=\"presentation\" aria-label=\"x\"></div>", "presentational")]
    [InlineData("<div role=\"none\" aria-label=\"x\"></div>", "leaving role generic")]
    public void APresentationRoleIsResolvedAwayByTheNameAndTheImplicitRoleDecides(string html, string mustMention)
        => Flags(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)), mustMention);

    /// <remarks>
    /// The allowed cases are where this rule earns its keep or cries wolf. The first is the fix that shipped
    /// at 301087a, so a rule that flagged it would be demanding the defect back. The rest are the tags an
    /// open list protects: li, td, dt, section, nav and table all map to roles that MAY be named, and a
    /// closed list of "tags I know about" would have failed every one of them. td and dt arrive inside the
    /// elements that own them, because the parser drops a bare one -- see
    /// <see cref="TheAllowedCasesThatNeedAWrapperActuallyReachTheTree"/>, which is there because this very
    /// list was covering nothing for td.
    /// </remarks>
    [Theory]
    [InlineData("<div role=\"group\" tabindex=\"-1\" aria-labelledby=\"t\"></div>")]
    [InlineData("<div role=\"Group\" aria-label=\"Mixed case is still group\"></div>")]
    [InlineData("<nav aria-label=\"Main\"></nav>")]
    [InlineData("<nav role=\"presentation\" aria-label=\"Main\"></nav>")]
    [InlineData("<ul role=\"list\" aria-label=\"Lists this title is on\"></ul>")]
    [InlineData("<li aria-label=\"x\"></li><section aria-label=\"z\"></section>")]
    [InlineData("<table aria-label=\"Films\"><tr><td aria-label=\"y\">c</td></tr></table>"
                + "<dl><dt aria-label=\"t\">term</dt></dl>")]
    // Measured: axe passes dt (role term) and reports time and dd through roles its own prohibited table
    // does not carry. Flagging any of the three would make this rule stricter than its authority.
    [InlineData("<dl><dt aria-label=\"x\">t</dt><dd aria-label=\"y\">d</dd></dl>")]
    [InlineData("<time aria-label=\"2026\">last year</time>")]
    [InlineData("<button type=\"button\" aria-label=\"Close\"></button>")]
    [InlineData("<input type=\"text\" aria-label=\"Search\">")]
    [InlineData("<div aria-label=\"\"></div><span aria-labelledby=\"   \"></span>")]
    [InlineData("<div class=\"panel\"><p>Prose with no attribute at all.</p></div>")]
    public void ANamePermittedByTheRoleIsNotFlagged(string html)
        => Allows(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)));

    /// <remarks>
    /// Hidden is not skipped, and the one real instance of this defect is why: the panel it was on is hidden
    /// until a row is expanded, so a rule that waved hidden subtrees through would have waved that one
    /// through too.
    /// </remarks>
    [Fact]
    public void ANameTheRoleForbidsIsFlaggedInsideAHiddenSubtreeToo()
        => Flags(
            MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(
                Markup("<div aria-hidden=\"true\"><div aria-label=\"Dropped anyway\"></div></div>")),
            "role generic");

    [Fact]
    public void BothNamingAttributesOnOneForbiddenElementAreReportedSeparately()
    {
        var violations = MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(
            Markup("<div aria-label=\"a\" aria-labelledby=\"t\"></div>"));

        Assert.Equal(2, violations.Count);
        Assert.Contains(violations, v => v.Contains("\"aria-label\"", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("\"aria-labelledby\"", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNamingSubjectCountCountsEveryElementOnceIncludingHiddenOnes()
    {
        var markup = Markup(
            "<div role=\"group\" aria-label=\"a\" aria-labelledby=\"t\"></div>"
            + "<nav aria-label=\"Main\"></nav>"
            + "<div aria-hidden=\"true\"><span aria-label=\"x\"></span></div>"
            + "<p>no attribute here</p>");

        Assert.Equal(3, MarkupRules.ElementsWithANamingAttribute(markup).Count);
    }

    /// <remarks>
    /// The other half of the second lockstep with <c>AxeBundleTests</c>, which holds the bundle and asserts
    /// axe's role table carries thirteen prohibitedAttrs entries. This project has the mirror and cannot see
    /// that bundle; that project cannot see this list. Both literals move together, in whichever direction
    /// axe moves, or one of the two tests fails.
    /// </remarks>
    [Fact]
    public void TheNameProhibitingRolesMirrorAxesTableAndTheCountIsPinnedOnThisSideToo()
    {
        Assert.Equal(13, MarkupRules.AxeNameProhibitingRoles.Count);
        Assert.Equal(13, MarkupRules.AxeNameProhibitingRoles.Distinct(StringComparer.Ordinal).Count());

        foreach (var role in new[] { "paragraph", "code", "emphasis", "none", "presentation", "suggestion" })
            Assert.Contains(role, MarkupRules.AxeNameProhibitingRoles, StringComparer.Ordinal);

        // Three measured ABSENCES, all load-bearing. generic is not in axe's table at all -- its
        // aria-prohibited-attr check handles the no-role case in code -- which is why the set the rule
        // consults has to add it. term and time are prohibited by the ARIA 1.3 editor's draft -- NOT by 1.2,
        // which gives both Name From: author -- and axe 4.14.0's table leaves them at their 1.2 values while
        // carrying three 1.3-only entries (mark, suggestion, aria-actions). This engine follows the table,
        // because prohibiting a name where axe permits one fails correct markup.
        foreach (var role in new[] { "generic", "term", "time" })
            Assert.DoesNotContain(role, MarkupRules.AxeNameProhibitingRoles, StringComparer.Ordinal);

        // What the rule consults: axe's table, less the two a name resolves away, plus generic.
        Assert.True(MarkupRules.ProhibitsAName("generic"), "the no-role case is the defect this rule is for.");
        Assert.True(MarkupRules.ProhibitsAName("paragraph"));
        Assert.False(MarkupRules.ProhibitsAName("none"), "a name resolves role=none away; see RoleForNaming.");
        Assert.False(MarkupRules.ProhibitsAName("presentation"));
        Assert.False(MarkupRules.ProhibitsAName("term"));
        Assert.False(MarkupRules.ProhibitsAName("group"), "role=group is the fix the message recommends.");
    }

    /// <remarks>
    /// The tags HTML-AAM maps to a naming-prohibited role that are NOT generic, and the two that only exist
    /// inside another element -- which is the whole reason they are here and not in the theory above:
    /// <c>Parse</c> wraps a fragment in a body, and the HTML5 "in body" insertion mode DROPS a bare
    /// &lt;td&gt; or &lt;caption&gt; on the floor. A Flags case that vanishes fails loudly; an Allows case
    /// that vanishes passes in silence, which is how the td in this file's own allow-list was covering
    /// nothing for its first hour.
    /// </remarks>
    [Theory]
    [InlineData("<s aria-label=\"x\">y</s>", "role deletion")]
    [InlineData("<del aria-label=\"x\">y</del>", "role deletion")]
    [InlineData("<ins aria-label=\"x\">y</ins>", "role insertion")]
    [InlineData("<data aria-label=\"x\">y</data>", "role generic")]
    [InlineData("<samp aria-label=\"x\">y</samp>", "role generic")]
    [InlineData("<bdi aria-label=\"x\">y</bdi>", "role generic")]
    [InlineData("<bdo aria-label=\"x\">y</bdo>", "role generic")]
    [InlineData("<table><caption aria-label=\"x\">y</caption></table>", "role caption")]
    [InlineData("<figure><figcaption aria-label=\"x\">y</figcaption></figure>", "role caption")]
    [InlineData("<a aria-label=\"Close\">x</a>", "role generic")]
    public void ANameOnATagWhoseImplicitRoleForbidsOneIsFlaggedWithThatRolesName(string html, string mustMention)
        => Flags(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)), mustMention);

    /// <remarks>
    /// An &lt;a&gt; WITH an href is a link and may be named, which is the pair that keeps the href condition
    /// from being a free win: the rule has to read the attribute, not the tag.
    /// </remarks>
    [Fact]
    public void AnAnchorWithAnHrefMayBeNamedAndOneWithoutMayNot()
    {
        Assert.Empty(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(
            Markup("<a href=\"/films\" aria-label=\"All films\">Films</a>")));

        Assert.Single(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(
            Markup("<a aria-label=\"All films\">Films</a>")));
    }

    /// <remarks>
    /// THE FALSE POSITIVE THIS RULE WOULD OTHERWISE PRODUCE, and the icon-control pattern it would have
    /// flagged: accname computes a button's name by recursing into its children and taking each child's own
    /// name, so the span's aria-label becomes the BUTTON's name. It is consumed, not dropped, and the
    /// message would have said the opposite. The third case is the documented limit of the exemption: a
    /// textbox's name comes from its author, not from its contents, so the descendant's name really is lost.
    /// </remarks>
    [Theory]
    [InlineData("<button type=\"button\"><span aria-label=\"Close\">x</span></button>", 0)]
    [InlineData("<a href=\"/x\"><span aria-label=\"Open the thing\">&gt;</span></a>", 0)]
    [InlineData("<div role=\"option\"><em aria-label=\"Chosen\">y</em></div>", 0)]
    [InlineData("<div role=\"textbox\"><span aria-label=\"Note\">y</span></div>", 1)]
    public void ANameInsideAControlNamedFromItsContentsIsConsumedAndNotFlagged(string html, int expected)
        => Assert.Equal(expected,
            MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)).Count);

    // ------------------------------------------------------------------ a role that is not a role

    /// <remarks>
    /// THE WORKLIST DEFECT WITH A MISSPELLING INSTEAD OF AN OMISSION. role="gruop" is ignored by ARIA, the
    /// div is generic, the name is dropped -- and the rule above read the token as written until this one
    /// existed, so a typo rescued a name that is not exposed. An abstract role is the same case: ARIA says
    /// an author must not write one, so a browser falls back to the implicit role exactly as for a typo.
    /// </remarks>
    [Theory]
    [InlineData("<div role=\"gruop\" tabindex=\"-1\" aria-labelledby=\"t\"></div>", "not a role an author may write")]
    [InlineData("<div role=\"gruop\" tabindex=\"-1\" aria-labelledby=\"t\"></div>", "role generic")]
    [InlineData("<div role=\"widget\" aria-label=\"x\"></div>", "role generic")]
    [InlineData("<div role=\"section\" aria-label=\"x\"></div>", "role generic")]
    public void ATypoedOrAbstractRoleCannotRescueANameTheImplicitRoleForbids(string html, string mustMention)
        => Flags(MarkupRules.EveryNamingAttributeSitsOnARoleThatPermitsOne(Markup(html)), mustMention);

    [Theory]
    [InlineData("<div role=\"gruop\"></div>", "gruop")]
    [InlineData("<div role=\"widget\"></div>", "widget")]           // abstract: an author may not use it
    [InlineData("<div role=\"section\"></div>", "section")]          // abstract, and looks entirely plausible
    [InlineData("<div role=\"banana group\"></div>", "banana")]      // one bad token in a valid list
    public void ARoleThatIsNotARoleIsFlagged(string html, string mustMention)
        => Flags(MarkupRules.EveryRoleIsARealRole(Markup(html)), mustMention);

    [Theory]
    [InlineData("<div role=\"group\"></div><ul role=\"list\"></ul><div role=\"presentation\"></div>")]
    [InlineData("<div role=\"none\"></div><div role=\"sectionfooter\"></div><div role=\"suggestion\"></div>")]
    [InlineData("<div role=\"switch button\"></div>")]
    [InlineData("<div role=\"  group  \"></div>")]
    // MEASURED, not assumed: role="Group" and role="GROUP" both come back from a real axe run as passes,
    // identical to the lowercase spelling, so a role is matched without regard to case. Flagging either
    // would be a false positive, and judging a NAME against "Group" would be a second one.
    [InlineData("<div role=\"Group\" aria-label=\"x\"></div><div role=\"GROUP\" aria-label=\"y\"></div>")]
    [InlineData("<div class=\"role\" data-role=\"nonsense\"></div>")]
    public void ARealRoleIsNotFlagged(string html)
        => Allows(MarkupRules.EveryRoleIsARealRole(Markup(html)));

    /// <remarks>
    /// The third lockstep with <c>AxeBundleTests</c>, which has the bundle and asserts its role table holds
    /// 100 keys of which 12 are abstract. This project holds the 88 that remain.
    /// </remarks>
    [Fact]
    public void TheRoleAllowlistIsAxesTableLessItsAbstractRolesAndTheCountIsPinnedHereToo()
    {
        Assert.Equal(88, MarkupRules.RoleCount);

        foreach (var role in new[] { "group", "list", "none", "presentation", "sectionfooter", "suggestion" })
            Assert.True(MarkupRules.IsARealRole(role), role + " left the role allowlist.");

        // The twelve axe marks abstract. ARIA says an author must not write one, so none of them belongs in
        // a list of tokens a role attribute may hold -- and "section" and "landmark" are the two that read
        // like obvious everyday roles while being exactly as invalid as a typo.
        foreach (var role in new[]
                 {
                     "command", "composite", "input", "landmark", "range", "roletype",
                     "section", "sectionhead", "select", "structure", "widget", "window",
                 })
            Assert.False(MarkupRules.IsARealRole(role), role + " is abstract and is in the allowlist.");

        Assert.False(MarkupRules.IsARealRole("gruop"));
    }

    [Fact]
    public void TheRoleSubjectCountCountsElementsAndNotTokens()
    {
        var markup = Markup(
            "<div role=\"group\"></div><ul role=\"list\"><li role=\"listitem\"></li></ul>"
            + "<div role=\"\"></div><div></div>");

        Assert.Equal(3, MarkupRules.ElementsWithARole(markup).Count);
    }

    /// <remarks>
    /// A dropped fragment makes an Allows case pass over nothing, which is exactly what happened to the td
    /// in the list above: <c>Parse</c> wraps in a body, the HTML5 body insertion mode ignores a bare
    /// &lt;td&gt;, and the case was covering li and section alone. This asserts the wrapped markup reaches
    /// the tree rather than trusting that it does.
    /// </remarks>
    [Fact]
    public void TheAllowedCasesThatNeedAWrapperActuallyReachTheTree()
    {
        Assert.Equal(3, MarkupRules.ElementsWithANamingAttribute(
            Markup("<table aria-label=\"Films\"><tr><td aria-label=\"y\">c</td></tr></table>"
                   + "<dl><dt aria-label=\"t\">term</dt></dl>")).Count);

        Assert.Equal(2, MarkupRules.ElementsWithANamingAttribute(
            Markup("<table><caption aria-label=\"x\">y</caption></table>"
                   + "<figure><figcaption aria-label=\"z\">c</figcaption></figure>")).Count);
    }

}
