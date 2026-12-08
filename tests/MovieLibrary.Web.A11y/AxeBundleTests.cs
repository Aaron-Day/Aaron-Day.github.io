using System.Reflection;
using System.Text.RegularExpressions;
using Deque.AxeCore.Commons;

namespace MovieLibrary.Web.A11y;

/// <summary>
/// The axe-core bundle this project actually runs, and the facts about it that
/// <see cref="Harness.AxeScan"/>'s prose -- and, for the last two, MarkupRules' static ARIA rule in the other
/// test project -- reason from.
/// </summary>
/// <remarks>
/// <para>
/// <b>WHY THIS EXISTS: those facts had already gone stale once, silently.</b> AxeScan's remarks were
/// written against axe-core 4.10.2 and carried a paragraph headed "Two version numbers" explaining that
/// package 4.10.1 bundled library 4.10.2. The package was later moved to 4.14.0 -- which bundles 4.14.0,
/// so the skew the paragraph existed to explain no longer exists -- and nothing failed. Re-reading those
/// claims against the new bundle was a backlog item for weeks. Every claim did hold, but that was luck:
/// a rule's default or tag membership moving between axe versions is exactly how a gate keeps passing
/// over a rule that has stopped running. This test is the failure that paragraph needed.
/// </para>
/// <para>
/// <b>No browser, deliberately.</b> It reads the embedded <c>axe.min.js</c> out of
/// Deque.AxeCore.Commons by reflection, so it is a plain <c>[Fact]</c> and runs on a fresh clone with no
/// Playwright browser and no published site -- unlike every other test in this project. The bundle is
/// what the gate injects, so reading it is reading what runs.
/// </para>
/// <para>
/// <b>Read off the minified source, which bounds what this can claim.</b> The rule objects are matched as
/// <c>{id:"name",...,tags:[...]}</c>. That is a text scan over a minified bundle, not a parse: it could
/// in principle miss a rule declared some other way, and the rule count is asserted as a FLOOR for that
/// reason. What it cannot do is pass while a named claim below is false, which is the job.
/// </para>
/// </remarks>
public class AxeBundleTests
{
    private const string Resource = "Deque.AxeCore.Commons.Resources.axe.min.js";

    /// <summary>The version AxeScan's remarks are written against. Bump BOTH together, never one.</summary>
    private const string PinnedVersion = "4.14.0";

    private static string Bundle()
    {
        var assembly = typeof(AxeResult).Assembly;

        using var stream = assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException(
                "Deque.AxeCore.Commons no longer embeds " + Resource + ". Its manifest holds: "
                + string.Join(", ", assembly.GetManifestResourceNames()) + ". Everything below reads that "
                + "resource, so this is not a test to delete -- find where the bundle moved to.");

        using var reader = new StreamReader(stream);

        return reader.ReadToEnd();
    }

    private static IReadOnlyList<(string Id, string Tags)> Rules(string js) =>
        Regex.Matches(js, @"\{id:""(?<id>[a-z0-9-]+)"",[^{}]*?tags:\[(?<tags>[^\]]*)\]")
            .Select(m => (Id: m.Groups["id"].Value, Tags: m.Groups["tags"].Value))
            .ToList();

    private static IReadOnlyList<string> WithTag(string js, string tag) =>
        Rules(js)
            .Where(r => r.Tags.Contains('"' + tag + '"', StringComparison.Ordinal))
            .Select(r => r.Id)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// The version, from the banner AND from the field the library reports as <c>axe.version</c>. Both,
    /// because a package bump that changed one and not the other is precisely the confusion the old
    /// "Two version numbers" paragraph was written to clear up.
    /// </summary>
    [Fact]
    public void TheBundledLibraryIsTheVersionAxeScansProseIsWrittenAgainst()
    {
        var js = Bundle();

        Assert.Contains("axe v" + PinnedVersion, js, StringComparison.Ordinal);

        var reported = Regex.Match(js, @"version\s*[:=]\s*""(?<v>\d+\.\d+\.\d+)""");

        Assert.True(reported.Success, "The bundle declares no version literal this rule can read.");
        Assert.Equal(PinnedVersion, reported.Groups["v"].Value);
    }

    /// <summary>
    /// The rule scan found the bundle's rules at all. A FLOOR and not a count: axe adds rules between
    /// versions, and the rule claims below are each about a NAMED rule, so a new unrelated rule is not
    /// this test's business. Without the floor, a regex that stopped matching would make every claim
    /// below pass over an empty set -- this project's most repeated defect.
    /// </summary>
    [Fact]
    public void TheRuleScanFindsTheBundlesRules()
    {
        var rules = Rules(Bundle());

        Assert.True(rules.Count >= 100,
            "The rule scan parsed " + rules.Count + " rule objects out of the axe bundle. axe-core "
            + PinnedVersion + " has 105. Far fewer means the minified shape changed under the regex in "
            + nameof(Rules) + " and every claim in this class is now being made over nothing.");

        // The ones the claims below are about, so a rename cannot make this class vacuous either.
        foreach (var id in new[]
                 { "target-size", "color-contrast", "list", "color-contrast-enhanced", "aria-valid-attr" })
            Assert.Contains(id, rules.Select(r => r.Id), StringComparer.Ordinal);
    }

    /// <summary>
    /// <b>Claim 1: wcag22a carries no axe rule.</b> AxeScan asks for the tag anyway, on the stated ground
    /// that it costs nothing and picks up WCAG 2.2's two Level A criteria if axe ever implements them. That
    /// reasoning is only honest while the tag is empty -- the day it is not, the gate silently gains rules
    /// nobody ruled on.
    /// </summary>
    [Fact]
    public void TheWcag22aTagStillCarriesNoRule()
    {
        var rules = WithTag(Bundle(), "wcag22a");

        Assert.True(rules.Count == 0,
            "axe-core " + PinnedVersion + " now carries wcag22a rules: " + string.Join(", ", rules)
            + ". AxeScan's Tags list asks for that tag on the ground that it is empty today. These rules "
            + "are now running in the gate. Rule on each, then update AxeScan's remarks.");
    }

    /// <summary>
    /// <b>Claim 2: target-size is the only wcag22aa rule, and it ships DISABLED.</b> Both halves matter and
    /// they pull in opposite directions. AxeScan's remarks rest SC 2.5.8 Target Size (Minimum) on this one
    /// rule, switched on by one mechanism: axe consults <c>rule.enabled</c> only when the include list is
    /// empty, so a tag match alone is what runs a disabled rule. If the rule ever ships enabled the
    /// mechanism stops being load-bearing and the remarks overstate; if a SECOND wcag22aa rule arrives, the
    /// gate gains a rule nobody ruled on.
    /// </summary>
    [Fact]
    public void TargetSizeIsTheOnlyWcag22aaRuleAndItStillShipsDisabled()
    {
        var js = Bundle();

        Assert.Equal(["target-size"], WithTag(js, "wcag22aa"));

        // `enabled:!1` is the minifier's `enabled: false`. Read inside the rule object, not sheet-wide:
        // the bundle is full of other objects carrying the same pair.
        var rule = Regex.Match(js, @"\{id:""target-size"",(?<body>[^{]*)");

        Assert.True(rule.Success, "The target-size rule object was not found in the bundle.");
        Assert.Contains("enabled:!1", rule.Groups["body"].Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Claim 3: exactly three wcag2aaa rules, and these three.</b> AxeScan leaves every aaa tag out,
    /// which is correct for a Level AA target, and names the three it is thereby declining. A fourth
    /// arriving does not break the gate -- but it makes that paragraph's inventory false, and the
    /// paragraph is the only record of WHY the aaa tags are absent.
    /// </summary>
    [Fact]
    public void TheThreeAaaRulesAreStillTheThreeAxeScanNames()
    {
        Assert.Equal(
            ["color-contrast-enhanced", "identical-links-same-purpose", "meta-refresh-no-exceptions"],
            WithTag(Bundle(), "wcag2aaa"));
    }

    /// <summary>
    /// <b>Claim 4: axe's `list` rule matches on no-role-matches.</b> AxeScan keeps `list` out of its
    /// applicability floors on this ground: both of this app's lists declare <c>role="list"</c> on purpose,
    /// so the rule is inapplicable in every state and correctly so. If the matcher changed, `list` would
    /// start having subjects here and its absence from the floors would be an untested gap rather than a
    /// measured one.
    /// </summary>
    [Fact]
    public void TheListRuleStillMatchesOnNoRoleMatches()
    {
        var rule = Regex.Match(Bundle(), @"\{id:""list"",(?<body>[^{]*)");

        Assert.True(rule.Success, "The list rule object was not found in the bundle.");
        Assert.Contains("matches:\"no-role-matches\"", rule.Groups["body"].Value, StringComparison.Ordinal);
    }

    /// <summary>
    /// <b>Claim 5: aria-valid-attr is a wcag2a rule, so a misspelled ARIA attribute is a HARD failure here.</b>
    /// This is the premise <c>MarkupRules.EveryAriaAttributeIsARealOne</c> rests on when it says it is not a
    /// duplicate of this gate. The static rule exists because the gate cannot REACH the editor -- Debug-only
    /// assembly, Release publish -- not because the gate would let a misspelling through. If the tag ever
    /// leaves this rule, the gate stops failing on one and the static rule becomes the only check for the
    /// whole app rather than for the editor alone, which is worth knowing.
    /// </summary>
    [Fact]
    public void AMisspelledAriaAttributeIsAHardFailureInThisGate()
    {
        Assert.Contains("aria-valid-attr", WithTag(Bundle(), "wcag2a"), StringComparer.Ordinal);
    }

    /// <summary>
    /// <b>Claim 6: axe knows 52 ARIA attribute names.</b> THE ONLY LOCKSTEP AVAILABLE between this project and
    /// MovieLibrary.Web.Tests, which hold the bundle and the static rule respectively and reference each other
    /// nowhere. <c>MarkupRules.AriaAttributes</c> mirrors this table, taken from it by brace-matching, and the
    /// count is the one fact both files can state. When a newer axe adds a name -- ARIA 1.3's
    /// aria-colindextext and aria-rowindextext are the two it does NOT yet carry -- this fails, and the message
    /// says where to go. Deliberately an equality and not a floor: a name REMOVED matters as much as one added,
    /// because the static rule would then be stricter than axe and start crying wolf on markup axe accepts.
    /// </summary>
    [Fact]
    public void AxesAriaAttributeTableIsTheSizeMarkupRulesMirrors()
    {
        var js = Bundle();
        var start = js.IndexOf("{\"aria-actions\":{", StringComparison.Ordinal);

        Assert.True(start >= 0,
            "The ariaAttrs table was not found by its first key. axe's validateAttr reads this table and "
            + "nothing else, so if it has moved or been renamed, find it before trusting MarkupRules.");

        var depth = 0;
        var end = start;
        while (true)
        {
            if (js[end] == '{') depth++;
            else if (js[end] == '}' && --depth == 0) break;
            end++;
        }

        var names = Regex.Matches(js[start..(end + 1)], @"""(aria-[a-z]+)"":\{")
            .Select(m => m.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(52, names.Count);

        // The spelling that shipped wrong, and the one that shipped, so this cannot pass over a table that
        // parsed into something unrelated.
        Assert.Contains("aria-labelledby", names, StringComparer.Ordinal);
        Assert.DoesNotContain("aria-labeledby", names, StringComparer.Ordinal);
    }
    /// <summary>
    /// <b>Claim 7: axe prohibits a name on thirteen roles.</b> THE SECOND LOCKSTEP with
    /// MovieLibrary.Web.Tests, whose <c>MarkupRules.AxeProhibitsANameOn</c> mirrors this table and whose
    /// <c>MarkupRuleTests</c> asserts the same thirteen on that side. Neither project can see the other's
    /// half, so the list and its size are all they can agree on.
    /// <para>
    /// Read in TWO halves because the bundle stores it in two, which is measured and not guessed: eleven
    /// roles carry <c>prohibitedAttrs</c> inline, and <c>none</c> and <c>presentation</c> share one hoisted
    /// object the minifier lifted out, referenced as <c>name:b({},ident)</c>. A rewrite that moved either
    /// half fails here rather than silently reading eleven and calling it the table.
    /// </para>
    /// <para>
    /// <c>generic</c> IS DELIBERATELY ASSERTED ABSENT. axe's aria-prohibited-attr check handles the no-role
    /// case in its own code, not from this table, and the static mirror therefore has to add generic itself
    /// -- which is the one line of that mirror this test cannot cover, so it pins the reason instead.
    /// Equality and not a floor, for the same reason as claim 6: a role REMOVED here would leave the static
    /// rule stricter than axe, crying wolf on markup the browser gate accepts.
    /// </para>
    /// </summary>
    [Fact]
    public void AxeProhibitsANameOnTheThirteenRolesMarkupRulesMirrors()
    {
        var js = Bundle();
        var start = js.IndexOf("{alert:{type:", StringComparison.Ordinal);

        Assert.True(start >= 0,
            "The role table was not found by its first key. Every prohibited-name claim MarkupRules makes "
            + "reads this table, so if it has moved or been renamed, find it before trusting that mirror.");

        var depth = 0;
        var end = start;
        while (true)
        {
            if (js[end] == '{') depth++;
            else if (js[end] == '}' && --depth == 0) break;
            end++;
        }

        var table = js[start..(end + 1)];

        // Half one: the roles that carry the array inline. A role object holds no nested object, so the
        // bounded [^{}]* cannot cross out of the one it started in.
        var inline = Regex.Matches(table, @"(?<role>[a-z]+):\{[^{}]*prohibitedAttrs:\[(?<attrs>[^\]]*)\]")
            .Select(m => (Role: m.Groups["role"].Value, Attrs: m.Groups["attrs"].Value))
            .ToList();

        // Half two: the hoisted object, and the roles that reference it through the minifier's copy helper.
        var hoisted = Regex.Match(
            js,
            @"(?<ident>\w+)=\{type:""structure"",superclassRole:\[""structure""\],"
            + @"prohibitedAttrs:\[(?<attrs>[^\]]*)\]\}");

        Assert.True(hoisted.Success,
            "The hoisted prohibitedAttrs object is gone. If axe now writes every role's array inline, the "
            + "count below is all that has to hold -- but read the table before believing it.");

        var shared = Regex.Matches(table, @"(?<role>[a-z]+):\w+\(\{\}," + hoisted.Groups["ident"].Value + @"\)")
            .Select(m => m.Groups["role"].Value)
            .ToList();

        var roles = inline.Select(x => x.Role).Concat(shared).Order(StringComparer.Ordinal).ToList();

        Assert.Equal(11, inline.Count);
        Assert.Equal(2, shared.Count);
        Assert.Equal(13, roles.Distinct(StringComparer.Ordinal).Count());

        // Named members, so a parse that drifted onto something unrelated cannot pass on the count alone.
        foreach (var role in new[] { "caption", "paragraph", "strong", "suggestion", "none", "presentation" })
            Assert.Contains(role, roles, StringComparer.Ordinal);

        // generic is NOT here, and MarkupRules.RolesThatProhibitAName adds it for that reason. term and time
        // are prohibited by the ARIA 1.3 editor's draft and not by 1.2, and this table leaves them at their
        // 1.2 values while carrying three 1.3-only entries -- mark, suggestion and aria-actions -- so it is
        // version-mixed, and the static rule follows the table rather than a version.
        foreach (var role in new[] { "generic", "term", "time" })
            Assert.DoesNotContain(role, roles, StringComparer.Ordinal);

        // What is prohibited is NAMING, which is the premise the mirror is built on: the two label
        // attributes everywhere, and ARIA 1.3's aria-actions on the eleven.
        Assert.All(inline, x => Assert.Equal("\"aria-actions\",\"aria-label\",\"aria-labelledby\"", x.Attrs));
        Assert.Equal("\"aria-label\",\"aria-labelledby\"", hoisted.Groups["attrs"].Value);
    }

    /// <summary>
    /// <b>Claim 8: axe knows 100 roles, 12 of them abstract.</b> THE THIRD LOCKSTEP with
    /// MovieLibrary.Web.Tests, whose <c>MarkupRules.Roles</c> holds the 88 that remain -- the tokens a role
    /// attribute may actually carry -- and whose <c>MarkupRuleTests</c> asserts that 88 on its own side.
    /// <para>
    /// WHY THE ABSTRACT TWELVE ARE SUBTRACTED RATHER THAN LISTED. ARIA says an author must not write an
    /// abstract role on an element, and a browser resolving <c>role="widget"</c> or <c>role="section"</c>
    /// falls back to the implicit role exactly as it does for a typo -- which is the whole point of the
    /// static rule that consults the list. axe's own getExplicitRole rejects them the same way. Both
    /// numbers are asserted, because 88 could also be reached by a table that lost twelve roles.
    /// </para>
    /// </summary>
    [Fact]
    public void AxesRoleTableIsTheSizeMarkupRulesAllowlistMirrors()
    {
        var js = Bundle();
        var start = js.IndexOf("{alert:{type:", StringComparison.Ordinal);

        Assert.True(start >= 0, "The role table was not found by its first key.");

        var depth = 0;
        var end = start;
        while (true)
        {
            if (js[end] == '{') depth++;
            else if (js[end] == '}' && --depth == 0) break;
            end++;
        }

        var table = js[start..(end + 1)];

        // A role object either opens with a brace or is the minifier's copy of a hoisted one, written
        // name:helper({},ident) -- image, img, none and presentation are all spelled that way.
        var roles = Regex.Matches(table, @"(?:[{,])(?<role>""?[a-zA-Z-]+""?):(?:\{|\w+\(\{\},)")
            .Select(m => m.Groups["role"].Value.Trim('"'))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        var abstractRoles = Regex.Matches(table, @"(?:[{,])(?<role>""?[a-zA-Z-]+""?):\{type:""abstract""")
            .Select(m => m.Groups["role"].Value.Trim('"'))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();

        Assert.Equal(100, roles.Count);
        Assert.Equal(12, abstractRoles.Count);
        Assert.Equal(88, roles.Except(abstractRoles, StringComparer.Ordinal).Count());

        Assert.Equal(
            new[]
            {
                "command", "composite", "input", "landmark", "range", "roletype",
                "section", "sectionhead", "select", "structure", "widget", "window",
            },
            abstractRoles);

        // Named concrete members, so a parse that drifted cannot pass on the counts alone. sectionfooter is
        // ARIA 1.3 and carried here, which is the same version-mixing claim 7 records.
        foreach (var role in new[] { "group", "list", "none", "presentation", "sectionfooter" })
            Assert.Contains(role, roles, StringComparer.Ordinal);
    }

}
