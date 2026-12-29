using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace MovieLibrary.Web.Tests;

/// <summary>
/// The markup rules of the accessibility gate, as pure functions over a parsed subtree. Each returns one
/// message per violation, naming the element and saying why the rule exists.
/// <para>
/// They are separated from the discovery that feeds them on purpose. The app has two pages, one image and a
/// handful of controls, so several of these rules would otherwise loop over an empty or near-empty set --
/// and a loop over an empty collection PASSES, reading in the output exactly like a rule that checked
/// something. Breaking an assertion to watch it fail does not detect that: the mutation passes too, and the
/// exercise then certifies the vacuous test as proven. Pure functions can be driven against bad markup
/// written by hand (MarkupRuleTests), which proves the logic whatever the app happens to contain today;
/// MarkupContractTests then applies the proven rule to the real app and says, per rule, whether it had
/// anything to look at.
/// </para>
/// <para>
/// Where a rule's shape is a judgement call, it is settled by what axe does, because the browser gate runs axe over
/// the same markup. A rule stricter here than there is a rule that cries wolf, and a gate that cries wolf
/// gets switched off.
/// </para>
/// </summary>
internal static class MarkupRules
{
    private static readonly HtmlParser Parser = new();

    /// <summary>
    /// The naming attribute, spelled once. TWO Ls -- and this file carried THREE independent string literals of
    /// it, all spelled with one, which is how the rule engine came to agree with a bug in the markup it was
    /// grading: <see cref="AccessibleName"/> read it, <c>HasAuthorLabel</c> read it, and
    /// <see cref="IdReferenceAttributes"/> listed it. A const cannot half-land the way three literals did, and
    /// <c>MarkupRuleTests</c> asserts every entry of that array is a real ARIA name, which is the test that
    /// would have caught the array on the day it was written.
    /// </summary>
    private const string LabelledBy = "aria-labelledby";

    /// <summary>Parses a markup fragment into a subtree the rules can be run over.</summary>
    public static IElement Parse(string markup) =>
        Parser.ParseDocument("<!DOCTYPE html><html><body>" + markup + "</body></html>").Body!;

    // ---------------------------------------------------------------- shared vocabulary

    private static IEnumerable<IElement> SelfAndAncestors(IElement element)
    {
        for (IElement? e = element; e is not null; e = e.ParentElement) yield return e;
    }

    private static bool IsHiddenFromEveryone(IElement e) =>
        e.HasAttribute("hidden") || e.GetAttribute("aria-hidden") == "true";

    private static bool InHiddenSubtree(IElement e) => SelfAndAncestors(e).Any(IsHiddenFromEveryone);

    /// <summary>
    /// Text a sighted reader cannot see, which the accessibility tree still carries. app.css's
    /// .visually-hidden-focusable only hides while nothing inside it has focus; parsed markup has no focus
    /// at all, so it counts as hidden here. A browser can tell the two states apart and the browser gate's pass is
    /// where that distinction can actually be made.
    /// </summary>
    private static bool IsVisuallyHidden(IElement e) =>
        e.ClassList.Contains("visually-hidden")
        || e.ClassList.Contains("visually-hidden-focusable")
        || Regex.IsMatch(e.GetAttribute("style") ?? "", @"display\s*:\s*none", RegexOptions.IgnoreCase);

    private static IElement? ById(IElement scope, string id) =>
        scope.QuerySelectorAll("[id]").FirstOrDefault(e => e.Id == id);

    /// <summary>Collapsed whitespace. What a name is compared on before punctuation and case are dropped.</summary>
    private static string Flatten(string s) => Regex.Replace(s, @"\s+", " ").Trim();

    /// <summary>
    /// Case, punctuation and whitespace removed. SC 2.5.3 is about the words a speech user says, so
    /// "Dismiss error" against "Dismiss error." or "DISMISS ERROR" is not a mismatch worth a red build.
    /// </summary>
    public static string Comparable(string s) =>
        Flatten(Regex.Replace(s.ToLowerInvariant(), @"[^\p{L}\p{N}\s]+", " "));

    /// <summary>A short, unambiguous way to point at an element in a failure message.</summary>
    public static string Describe(IElement e)
    {
        var id = string.IsNullOrEmpty(e.Id) ? "" : "#" + e.Id;
        var classes = e.ClassList.Length == 0 ? "" : "." + string.Join(".", e.ClassList);
        var html = Flatten(e.OuterHtml);
        if (html.Length > 140) html = html[..140] + " ...";
        return $"<{e.LocalName}{id}{classes}>  {html}";
    }

    // ---------------------------------------------------------------- focus and roles

    /// <summary>
    /// Whether an element is in the tab order. tabindex="-1" counts as NOT in it: such an element can be
    /// focused programmatically but is not a keyboard stop, so it is not a nesting trap and not a control
    /// the user can reach by tabbing. Using tab-order semantics rather than "focusable at all" is what
    /// keeps the nested-widget rule from flagging MainLayout's own main[tabindex="-1"] skip target.
    /// </summary>
    public static bool IsTabbable(IElement e)
    {
        if (InHiddenSubtree(e) || e.HasAttribute("disabled") || e.HasAttribute("inert")) return false;

        if (e.GetAttribute("tabindex") is { } tabindex)
            return int.TryParse(tabindex, out var value) && value >= 0;

        return e.LocalName switch
        {
            "a" or "area" => e.HasAttribute("href"),
            "button" or "select" or "textarea" or "summary" or "iframe" => true,

            // FLUENT'S THREE, which this walk sees as unknown elements otherwise. They are form-associated
            // custom elements and they put themselves in the tab order from their own code, so nothing in
            // the markup says so: there is no tabindex to read and no native tag to recognise. Measured in
            // Edge on /editor, where Tab reaches each of them in document order. Named one by one rather
            // than by a "fluent-" prefix, because Fluent also renders wrappers that are NOT stops --
            // fluent-field is the one this form renders, and treating it as a stop would report the
            // control inside it as a nested widget.
            "fluent-button" or "fluent-checkbox" or "fluent-text-input" => true,

            "input" => !string.Equals(e.GetAttribute("type"), "hidden", StringComparison.OrdinalIgnoreCase),
            "audio" or "video" => e.HasAttribute("controls"),
            _ => e.GetAttribute("contenteditable") is { } editable
                 && !string.Equals(editable, "false", StringComparison.OrdinalIgnoreCase),
        };
    }

    /// <summary>
    /// The widget roles that are leaves: they are operated as one thing, and a second focusable control
    /// inside one is the nesting SC 4.1.2 breaks on. Composite widgets are deliberately absent -- a
    /// combobox, a listbox, a grid, a tablist and a menu all legitimately own focusable children, and
    /// including them would make this rule fail on correct markup.
    /// </summary>
    private static readonly HashSet<string> LeafWidgetRoles = new(StringComparer.Ordinal)
    {
        "button", "link", "checkbox", "radio", "switch", "tab", "option",
        "menuitem", "menuitemcheckbox", "menuitemradio",
        "textbox", "searchbox", "slider", "spinbutton", "scrollbar",
    };

    /// <summary>
    /// An element's role: the explicit one if it has it, otherwise the implicit one for the handful of HTML
    /// elements this app and anything added after it use. Not a full HTML-AAM mapping; an element whose role is
    /// not known returns null and is simply not a widget for these rules' purposes.
    /// </summary>
    public static string? RoleOf(IElement e) => DeclaredRole(e) ?? ImplicitRole(e);

    /// <summary>
    /// The role the markup states, first token only, LOWERCASED. Null when there is no role attribute, which
    /// is a different answer from "no role" and is why <see cref="RoleForNaming"/> needs it separately: the
    /// violation message has to say whether the role it is refusing was written by hand or inherited from the
    /// tag, and those get different advice.
    /// <para>
    /// LOWERCASED BECAUSE A ROLE TOKEN IS MATCHED WITHOUT REGARD TO CASE, which was measured rather than
    /// assumed: <c>&lt;div role="Group" aria-label&gt;</c> and <c>role="GROUP"</c> both come back from a real
    /// axe run as PASSES, identical to the lowercase spelling. Comparing the token as written would have
    /// made every role set in this file -- the leaf widgets, the prohibited thirteen, the allowlist -- miss
    /// a role spelled in another case, and would have had the rules below call <c>role="Group"</c> both
    /// not-a-role and a dropped name. Invariant lowercase, like the input types above, because this runs
    /// under en-US here and invariant in CI.
    /// </para>
    /// </summary>
    private static string? DeclaredRole(IElement e) =>
        e.GetAttribute("role") is { } declared && !string.IsNullOrWhiteSpace(declared)
            ? declared.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()
            : null;

    private static string? ImplicitRole(IElement e) =>
        e.LocalName switch
        {
            "a" or "area" => e.HasAttribute("href") ? "link" : null,
            "button" => "button",
            "textarea" => "textbox",
            "select" => "combobox",
            "input" => InputRole(e),

            // FLUENT'S THREE. Read out of the 5.1.0 bundle and confirmed in Edge: fluent-button and
            // fluent-checkbox each assign their role on ElementInternals, where it reaches the
            // accessibility tree without appearing as an attribute, so a walk of the markup cannot see it
            // and has to be told. fluent-text-input assigns NO role at all -- its shadow root holds the
            // real <input>, which is the textbox -- and it is mapped here all the same, because what this
            // helper is for is finding the things a user operates and that therefore need a name. Treating
            // it as nameless scenery would take nine controls out of every name rule in this file.
            "fluent-button" => "button",
            "fluent-checkbox" => "checkbox",
            "fluent-text-input" => "textbox",

            _ => null,
        };

    private static string? InputRole(IElement e) =>
        (e.GetAttribute("type") ?? "text").ToLowerInvariant() switch
        {
            "button" or "submit" or "reset" or "image" => "button",
            "checkbox" => "checkbox",
            "radio" => "radio",
            "range" => "slider",
            "number" => "spinbutton",
            "search" => "searchbox",
            "text" or "email" or "tel" or "url" or "password" => "textbox",
            // date, time, color and file have no stable ARIA role mapping, so they claim none.
            _ => null,
        };

    private static bool IsLeafWidget(IElement e) =>
        RoleOf(e) is { } role && LeafWidgetRoles.Contains(role) && !InHiddenSubtree(e);

    // ---------------------------------------------------------------- names

    /// <summary>
    /// The text an element's subtree contributes. <paramref name="visibleOnly"/> additionally drops what a
    /// sighted reader cannot see, which is the whole difference between SC 2.5.3's "label" and its "visible
    /// text": the name in FavoriteButton's &lt;span class="visually-hidden"&gt; is in the accessible name and
    /// is not visible, so a naive rule comparing one against the other fails on a correct pattern.
    /// </summary>
    public static string TextOf(IElement element, bool visibleOnly)
    {
        // The element's own hiding counts, not only its descendants'. MainLayout's skip link is itself a
        // .visually-hidden-focusable, so reading its children alone would report "Skip to main content" as
        // text on the screen when it is off-screen until focused.
        if (IsHiddenFromEveryone(element)) return "";
        if (visibleOnly && IsVisuallyHidden(element)) return "";

        var text = new StringBuilder();
        Walk(element);
        return Flatten(text.ToString());

        void Walk(INode node)
        {
            foreach (var child in node.ChildNodes)
            {
                if (child is IText words)
                {
                    text.Append(words.Data).Append(' ');
                    continue;
                }

                if (child is not IElement e) continue;
                if (e.LocalName is "script" or "style" or "template" or "noscript") continue;
                if (IsHiddenFromEveryone(e)) continue;
                if (visibleOnly && IsVisuallyHidden(e)) continue;

                // An image inside a control contributes its alt text to the control's name.
                if (e.LocalName == "img" && e.GetAttribute("alt") is { Length: > 0 } alt)
                    text.Append(alt).Append(' ');

                Walk(e);
            }
        }
    }

    /// <summary>
    /// An element's accessible name, by the part of the accname algorithm this app can reach:
    /// aria-labelledby, then aria-label, then the native name, then title. aria-hidden subtrees are
    /// excluded throughout; .visually-hidden text is NOT, because it is in the accessibility tree.
    /// Not a conforming accname implementation -- it has no CSS, so it cannot see generated content or a
    /// display:none set by a stylesheet rather than inline. The browser gate computes the real one.
    /// </summary>
    public static string AccessibleName(IElement e)
    {
        var root = SelfAndAncestors(e).Last();

        if (e.GetAttribute(LabelledBy) is { } labelledBy && !string.IsNullOrWhiteSpace(labelledBy))
        {
            var referenced = Ids(labelledBy)
                .Select(id => ById(root, id))
                .Where(target => target is not null)
                .Select(target => TextOf(target!, visibleOnly: false));

            var name = Flatten(string.Join(" ", referenced));
            if (name.Length > 0) return name;
        }

        if (e.GetAttribute("aria-label") is { } label && !string.IsNullOrWhiteSpace(label))
            return Flatten(label);

        var native = NativeName(e, root);
        if (native.Length > 0) return native;

        return Flatten(e.GetAttribute("title") ?? "");
    }

    private static string NativeName(IElement e, IElement root)
    {
        switch (e.LocalName)
        {
            case "input":
                var type = (e.GetAttribute("type") ?? "text").ToLowerInvariant();
                if (type is "button" or "submit" or "reset")
                {
                    var value = Flatten(e.GetAttribute("value") ?? "");
                    // A bare submit or reset button is named by the user agent, not by the page.
                    return value.Length > 0 ? value : type switch { "submit" => "Submit", "reset" => "Reset", _ => "" };
                }

                if (type == "image") return Flatten(e.GetAttribute("alt") ?? "");

                var labeled = LabelTextFor(e, root);
                // placeholder is a legitimate last resort in the HTML accessible name computation, and axe
                // accepts it. Accepting it here too keeps this half from disagreeing with the browser gate's half.
                return labeled.Length > 0 ? labeled : Flatten(e.GetAttribute("placeholder") ?? "");

            case "select":
            case "textarea":

            // FLUENT'S TWO LABELLED CONTROLS, named exactly the way the native controls they replaced were.
            // fluent-text-input renders its caption as a real <label for> inside the fluent-field it wraps
            // itself in, and fluent-checkbox is named by the <label> this form wraps it in -- both are
            // form-associated custom elements, so both associations are the HTML ones and not an
            // approximation. fluent-button is absent on purpose: its name is its own text, which the
            // default branch below already reads.
            case "fluent-text-input":
            case "fluent-checkbox":
                return LabelTextFor(e, root);

            default:
                return TextOf(e, visibleOnly: false);
        }
    }

    /// <summary>The text of a form control's own label: a label[for] pointing at it, or one wrapping it.</summary>
    private static string LabelTextFor(IElement control, IElement root)
    {
        var byFor = string.IsNullOrEmpty(control.Id)
            ? null
            : root.QuerySelectorAll("label[for]").FirstOrDefault(l => l.GetAttribute("for") == control.Id);

        var label = byFor ?? control.Closest("label");
        return label is null ? "" : TextOf(label, visibleOnly: false);
    }

    private static IEnumerable<string> Ids(string value) =>
        value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    // ---------------------------------------------------------------- headings

    public static IReadOnlyList<IElement> Headings(IElement scope) =>
        scope.QuerySelectorAll("h1, h2, h3, h4, h5, h6").Where(e => !InHiddenSubtree(e)).ToList();

    /// <summary>
    /// Every h1, hidden subtrees INCLUDED -- deliberately unlike <see cref="Headings"/>, which filters them
    /// out. The asymmetry is load-bearing rather than an oversight: the rules built on this one exist for
    /// App.razor's FocusOnNavigate selector, "#app h1", which is a querySelector and does not care about
    /// hidden or aria-hidden. An h1 that no screen reader will ever announce still competes for that focus
    /// move, so it has to be counted here while being correctly ignored by the outline rules.
    /// </summary>
    public static IReadOnlyList<IElement> TopLevelHeadings(IElement scope) =>
        scope.QuerySelectorAll("h1").ToList();

    /// <summary>
    /// House rule. One h1 per page is a convention, not a criterion: SC 2.4.10 Section Headings is Level
    /// AAA and does not demand it, and SC 1.3.1 asks that headings be marked up, not counted. What makes it
    /// worth enforcing here is that FocusOnNavigate's selector is "#app h1" -- two of them and the focus
    /// move after a navigation silently lands on whichever comes first in the DOM.
    /// </summary>
    public static IReadOnlyList<string> ExactlyOneTopLevelHeading(IElement scope)
    {
        var headings = TopLevelHeadings(scope);
        if (headings.Count == 1) return Array.Empty<string>();

        return new[]
        {
            headings.Count == 0
                ? "no <h1> at all. FocusOnNavigate's selector is \"#app h1\", so a page without one takes no "
                  + "focus after a navigation and a screen reader user is left wherever the last page put them."
                : $"{headings.Count} <h1> elements, so FocusOnNavigate lands on whichever comes first in the "
                  + "DOM rather than on the page's name: "
                  + string.Join(" | ", headings.Select(Describe)),
        };
    }

    public static IReadOnlyList<(IElement Previous, IElement Next)> AdjacentHeadingPairs(IElement scope)
    {
        var headings = Headings(scope);
        return Enumerable.Range(1, Math.Max(0, headings.Count - 1))
            .Select(i => (headings[i - 1], headings[i]))
            .ToList();
    }

    /// <summary>
    /// SC 1.3.1 Info and Relationships, Level A. A heading level skipped on the way down -- h1 then h3 --
    /// tells a reader navigating by heading that a level exists which does not, so the outline they build
    /// of the page is wrong. Only downward skips are a defect: coming back up from h3 to h2 closes a
    /// section and is correct.
    /// </summary>
    public static IReadOnlyList<string> HeadingLevelsNeverSkipALevel(IElement scope) =>
        AdjacentHeadingPairs(scope)
            .Where(pair => Level(pair.Next) > Level(pair.Previous) + 1)
            .Select(pair =>
                $"<{pair.Previous.LocalName}> \"{TextOf(pair.Previous, visibleOnly: false)}\" is followed by "
                + $"<{pair.Next.LocalName}> \"{TextOf(pair.Next, visibleOnly: false)}\", skipping "
                + $"<h{Level(pair.Previous) + 1}>. Someone navigating by heading is told a level exists that "
                + "does not, so the outline they build of this page is wrong.")
            .ToList();

    private static int Level(IElement heading) => heading.LocalName[1] - '0';

    /// <summary>
    /// House rule, and the reason written down is not the one the plan gave. It is NOT for
    /// FocusOnNavigate: focusBySelector reads "if (!element.hasAttribute('tabindex')) element.tabIndex =
    /// -1" and adds it itself, so for FocusOnNavigate this attribute is redundant. The defensible reason is
    /// ElementReference.FocusAsync(), which does not add it and fails SILENTLY on an element that cannot
    /// take focus -- no exception, no moved focus, nothing red. Anything that replaces FocusOnNavigate
    /// later, and MainLayout's skip link already uses FocusAsync, would break with no test to catch it.
    /// </summary>
    public static IReadOnlyList<string> TopLevelHeadingIsExplicitlyFocusable(IElement scope) =>
        TopLevelHeadings(scope)
            .Where(h => h.GetAttribute("tabindex") != "-1")
            .Select(h =>
                $"{Describe(h)} has no tabindex=\"-1\". FocusOnNavigate adds one at runtime, so nothing looks "
                + "wrong today; ElementReference.FocusAsync() does not, and on an element that cannot take "
                + "focus it fails silently. Declare it so the heading is reachable by any focus mechanism.")
            .ToList();

    // ---------------------------------------------------------------- the document title

    public const string TitleSuffix = " - Aaron's library";

    /// <summary>
    /// SC 2.4.2 Page Titled, Level A. Deliberately not a presence check: index.html carries a static
    /// &lt;title&gt;Aaron's library&lt;/title&gt;, so a page that forgets PageTitle entirely still has
    /// a title and a presence check goes green over a page that does not describe itself at all.
    /// </summary>
    public static IReadOnlyList<string> TitleDescribesTheRouteItself(string title, string hostPageTitle)
    {
        if (string.IsNullOrWhiteSpace(title))
            return new[] { "the document title is empty." };

        var problems = new List<string>();

        if (!title.EndsWith(TitleSuffix, StringComparison.Ordinal))
            problems.Add($"the title \"{title}\" does not end with \"{TitleSuffix}\", so the site it belongs "
                         + "to is not named in the one string a tab, a window list and a history entry show.");

        if (string.Equals(title.Trim(), hostPageTitle.Trim(), StringComparison.Ordinal))
            problems.Add($"the title is still index.html's static \"{hostPageTitle}\", which means this route "
                         + "sets no PageTitle of its own. A presence check would have passed here.");

        return problems;
    }

    // ---------------------------------------------------------------- images

    public static IReadOnlyList<IElement> Images(IElement scope) => scope.QuerySelectorAll("img").ToList();

    /// <summary>
    /// SC 1.1.1 Non-text Content, Level A. alt="" is correct and required for a decorative image: it prunes
    /// it from the accessibility tree, which is exactly what the TMDB logo wants since the sentence beside
    /// it already names TMDB. A MISSING alt is the defect -- a reader then falls back to announcing the file
    /// name. The two cases look identical in a browser and read as opposites to a screen reader.
    /// </summary>
    public static IReadOnlyList<string> EveryImageHasAnAltAttribute(IElement scope) =>
        Images(scope)
            .Where(img => !img.HasAttribute("alt"))
            .Select(img =>
                $"{Describe(img)} has no alt attribute. If the image carries meaning, describe it; if it is "
                + "decorative, write alt=\"\" -- which is not the same as leaving it out, because a reader "
                + "with no alt at all announces the file name instead.")
            .ToList();

    /// <summary>
    /// House rule, and about layout shift rather than accessibility: with valid integer width and height
    /// attributes the user agent derives an aspect ratio and reserves the box before the image loads. It is
    /// in this suite because app.css's .attribution img comment depends on those attributes existing -- it
    /// sets exactly one axis and relies on the UA deriving the other. Not a WCAG criterion; a reflow during
    /// load is unpleasant for everyone and worst for someone tracking a focus ring, but no criterion says so.
    /// </summary>
    public static IReadOnlyList<string> EveryImageHasExplicitWidthAndHeight(IElement scope) =>
        Images(scope)
            .Where(img => !IsNonNegativeInteger(img.GetAttribute("width"))
                          || !IsNonNegativeInteger(img.GetAttribute("height")))
            .Select(img =>
                $"{Describe(img)} is missing a valid integer width or height attribute. Without both, the user "
                + "agent cannot derive an aspect ratio and the page reflows when the image arrives.")
            .ToList();

    private static bool IsNonNegativeInteger(string? value) =>
        value is not null && int.TryParse(value, out var number) && number >= 0;

    // ---------------------------------------------------------------- nested widgets

    public static IReadOnlyList<IElement> LeafWidgets(IElement scope) =>
        scope.QuerySelectorAll("*").Where(IsLeafWidget).ToList();

    /// <summary>
    /// SC 4.1.2 Name, Role, Value, Level A. A focusable control inside another is not reliably announced,
    /// and the inner one is often unreachable or unactivatable; axe calls this nested-interactive.
    /// <para>
    /// Three nestings are correct and are carved out by name. The first matters most:
    /// &lt;label&gt;&lt;input type="checkbox"&gt; Watched&lt;/label&gt; is canonical, HTML permits a
    /// label's own labeled control inside it, and FacetPanel is full of them. It would not be
    /// flagged anyway, because label has no widget role and so is never an outer element here -- the carve
    /// out is explicit so that the rule stays correct if the outer set is ever widened.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> NoFocusableWidgetIsNestedInsideAnother(IElement scope)
    {
        var violations = new List<string>();

        foreach (var outer in LeafWidgets(scope))
        foreach (var inner in outer.QuerySelectorAll("*").Where(IsTabbable))
        {
            if (IsAllowedNesting(outer, inner)) continue;

            violations.Add(
                $"{Describe(inner)} is in the tab order and sits inside {Describe(outer)}, whose role is "
                + $"\"{RoleOf(outer)}\". A control nested inside another control is not reliably announced, "
                + "and the inner one is often unreachable or unactivatable by keyboard.");
        }

        return violations;
    }

    private static bool IsAllowedNesting(IElement outer, IElement inner) =>
        // <label><input type="checkbox"> Watched</label>: the label's own labeled control.
        IsTheLabelsOwnControl(outer, inner)
        // <details><summary>..</summary></details>: summary IS the disclosure's control.
        || (inner.LocalName == "summary" && outer.LocalName == "details")
        // <video controls><a href="..">Download</a></video>: fallback content, only reachable when the
        // element itself is not supported, so the two are never in the tab order together.
        || (inner.LocalName == "a" && outer.LocalName is "audio" or "video");

    private static bool IsTheLabelsOwnControl(IElement outer, IElement inner)
    {
        var label = outer.LocalName == "label" ? outer : inner.Closest("label");
        if (label is null || !(label == outer || outer.Contains(label))) return false;

        var forId = label.GetAttribute("for");
        var owned = string.IsNullOrEmpty(forId)
            ? label.QuerySelectorAll("*").FirstOrDefault(IsLabelable)
            : SelfAndAncestors(label).Last() is { } root ? ById(root, forId) : null;

        return owned == inner;
    }

    /// <remarks>
    /// FLUENT'S THREE ARE LABELABLE, and that is the HTML spec rather than a convenience: a form-associated
    /// custom element is a labelable element, so a &lt;label&gt; that wraps one is a real association with
    /// no <c>for</c> needed. All three declare <c>formAssociated</c> -- read off the 5.1.0 bundle -- and the
    /// record form's override boxes depend on it: they keep the wrapping label they had as native inputs and
    /// nothing else names them. fluent-field is deliberately NOT here: it is a presentational wrapper, and
    /// counting it would make it the label's control and leave the real one unnamed.
    /// </remarks>
    private static bool IsLabelable(IElement e) =>
        e.LocalName is "button" or "meter" or "output" or "progress" or "select" or "textarea"
            or "fluent-button" or "fluent-checkbox" or "fluent-text-input"
        || (e.LocalName == "input"
            && !string.Equals(e.GetAttribute("type"), "hidden", StringComparison.OrdinalIgnoreCase));

    // ---------------------------------------------------------------- names on controls

    /// <summary>
    /// Everything the user can operate: anything in the tab order, plus anything carrying a leaf widget
    /// role. aria-hidden subtrees are excluded -- a focusable element inside one is its own defect (axe
    /// calls it aria-hidden-focus) and belongs to a rule of its own rather than being reported here as a
    /// nameless control.
    /// </summary>
    public static IReadOnlyList<IElement> InteractiveElements(IElement scope) =>
        scope.QuerySelectorAll("*")
            .Where(e => !InHiddenSubtree(e) && (IsTabbable(e) || IsLeafWidget(e)))
            .ToList();

    /// <summary>
    /// SC 4.1.2 Name, Role, Value, Level A. A control with no accessible name is announced by its role
    /// alone, as "button" or "link" and nothing else, which tells the user nothing about what it does. The
    /// commonest way to produce one is an icon-only control, which is why the favorite button carries a
    /// visually-hidden name and the dismiss button in index.html carries aria-label="Dismiss error".
    /// </summary>
    public static IReadOnlyList<string> EveryInteractiveElementHasAnAccessibleName(IElement scope) =>
        InteractiveElements(scope)
            .Where(e => AccessibleName(e).Length == 0)
            .Select(e =>
                Describe(e) + " has no accessible name, so it is announced as \""
                + (RoleOf(e) ?? "an element") + "\" and nothing else. Give it text, an aria-label, a "
                + "label, or an alt on the image inside it.")
            .ToList();

    /// <summary>
    /// The elements SC 2.5.3 Label in Name actually applies to: a control whose accessible name comes from
    /// an author label AND which shows visible text. A control with no visible text is outside the
    /// criterion entirely, because there is nothing a speech user could be reading off the screen.
    /// <para>
    /// Narrower than the criterion, and knowingly so: "author label" here means aria-label or
    /// aria-labelledby only. A control named by title, or by a &lt;label&gt; whose text differs from the
    /// caption beside it, is a 2.5.3 subject and is not collected -- so the rule under-reports rather than
    /// crying wolf. The filter panel's controls are the first that have labels at all, and label[for] is
    /// the case to widen this to.
    /// </para>
    /// </summary>
    /// <remarks>
    /// THE NON-WIDGET EXCLUSION IS LOAD-BEARING, not incidental to how this happens to be written. Worklist's
    /// disclosure panel satisfies both predicates below on its own terms -- it has an author label, and its
    /// visible text is the whole open form -- and the ONLY thing keeping it out is that
    /// <see cref="InteractiveElements"/> reads tab-order semantics, so tabindex="-1" is not interactive.
    /// Widening this set to programmatic focus targets (the note above contemplates widening it to label[for])
    /// would make 2.5.3 fail on that panel at once, on correct markup: its name is the film's title and its
    /// visible text is a form. There is no speech command to match against a container you cannot activate, so
    /// a focusable non-widget is outside the criterion -- widen for label[for] if you like, but not for
    /// tabindex="-1".
    /// </remarks>
    public static IReadOnlyList<IElement> ElementsWhoseLabelReplacesVisibleText(IElement scope) =>
        InteractiveElements(scope)
            .Where(e => HasAuthorLabel(e) && TextOf(e, visibleOnly: true).Length > 0)
            .ToList();

    private static bool HasAuthorLabel(IElement e) =>
        !string.IsNullOrWhiteSpace(e.GetAttribute("aria-label"))
        || !string.IsNullOrWhiteSpace(e.GetAttribute(LabelledBy));

    /// <summary>
    /// SC 2.5.3 Label in Name, Level A -- Level A, not AA. Someone driving the page by voice says the words
    /// they can see; if the accessible name does not contain them, the command does not match the control.
    /// <para>
    /// The implementation is where this rule goes wrong if written naively. 2.5.3 concerns text presented
    /// VISUALLY, and visually-hidden text is in the accessible name while not being visible. Comparing the
    /// full text content against the label therefore fails on the visually-hidden name inside
    /// FavoriteButton the moment that button gains a label, and that pattern is correct. Visible text here
    /// excludes .visually-hidden, unfocused .visually-hidden-focusable and aria-hidden subtrees, while the
    /// accessible name excludes only aria-hidden.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> AnAriaLabelContainsTheVisibleTextItReplaces(IElement scope) =>
        ElementsWhoseLabelReplacesVisibleText(scope)
            .Where(e => !Comparable(AccessibleName(e))
                         .Contains(Comparable(TextOf(e, visibleOnly: true)), StringComparison.Ordinal))
            .Select(e =>
                Describe(e) + " shows \"" + TextOf(e, visibleOnly: true) + "\" but its accessible name is \""
                + AccessibleName(e) + "\", which does not contain it. Someone operating the page by voice "
                + "says the words on the screen, and this control does not answer to them.")
            .ToList();

    // ---------------------------------------------------------------- tab order and id references

    public static IReadOnlyList<IElement> ElementsWithATabIndex(IElement scope) =>
        scope.QuerySelectorAll("[tabindex]").ToList();

    /// <summary>
    /// House rule, and axe classifies it a best practice rather than a violation: no WCAG criterion forbids
    /// a positive tabindex. SC 2.4.3 Focus Order asks only that the order preserve meaning, which a
    /// positive tabindex can technically do. It is banned here because it does not scale: a positive value
    /// jumps the element ahead of everything in document order for the whole page, so the next person to
    /// add a control has to renumber against it, and the nav, the skip link and the page content each
    /// end up with their own idea of what comes first.
    /// </summary>
    public static IReadOnlyList<string> NoElementHasAPositiveTabIndex(IElement scope) =>
        ElementsWithATabIndex(scope)
            .Where(e => int.TryParse(e.GetAttribute("tabindex"), out var value) && value > 0)
            .Select(e =>
                Describe(e) + " has tabindex=\"" + e.GetAttribute("tabindex") + "\". A positive tabindex "
                + "jumps the element ahead of document order for the whole page, so every control added "
                + "afterwards has to be renumbered against it. Use 0, or -1 for a programmatic focus target.")
            .ToList();

    internal static readonly string[] IdReferenceAttributes =
    {
        LabelledBy, "aria-describedby", "aria-owns", "aria-controls", "for",
    };

    /// <summary>
    /// Every id an attribute points at, one entry per id, because all of these attributes take
    /// SPACE-SEPARATED LISTS. Reading such an attribute as a single id makes the first multi-id reference
    /// anyone writes a false failure. "for" is read only on label and output, where it means a control.
    /// </summary>
    public static IReadOnlyList<(IElement Element, string Attribute, string Id)> IdReferences(IElement scope) =>
        scope.QuerySelectorAll("*")
            .SelectMany(e => IdReferenceAttributes
                .Where(a => a != "for" || e.LocalName is "label" or "output")
                .Select(a => (Element: e, Attribute: a, Value: e.GetAttribute(a)))
                .Where(x => !string.IsNullOrWhiteSpace(x.Value))
                .SelectMany(x => Ids(x.Value!).Select(id => (x.Element, x.Attribute, Id: id))))
            .ToList();

    /// <summary>
    /// axe's collapsed-control carve-out, named once so that the rule and anything measuring the rule's
    /// coverage read the same predicate. axe deliberately does NOT fail an aria-controls pointing at an
    /// absent element while the control says aria-expanded="false", because the controlled element may
    /// legitimately not be in the DOM yet. The browser gate runs axe over this same markup, so carving the same case
    /// out here is what keeps the two halves of the gate from disagreeing about correct code.
    /// </summary>
    public static bool IsExemptCollapsedControls(IElement e, string attribute) =>
        attribute == "aria-controls" && e.GetAttribute("aria-expanded") == "false";

    /// <summary>
    /// References this rule can actually fail on: everything except axe's collapsed-control carve-out.
    /// <para>
    /// The distinction is what a coverage count has to use, and it is the one this contract got wrong. The
    /// app's entire id-reference population was then NavMenu's aria-controls="nav-links", once per address, on the
    /// nav drawer's button, since removed, whose first render was always aria-expanded="false".
    /// <see cref="IdReferences"/> therefore reported four subjects for a rule that could not fail on any of them:
    /// renaming the id they pointed at would have left the reference dangling with nothing going red. A subject
    /// set that is entirely carved out is not coverage.
    /// </para>
    /// </summary>
    public static IReadOnlyList<(IElement Element, string Attribute, string Id)> FailableIdReferences(
        IElement scope) =>
        IdReferences(scope).Where(r => !IsExemptCollapsedControls(r.Element, r.Attribute)).ToList();

    /// <summary>
    /// Not a criterion of its own: a dangling reference breaks whichever criterion the attribute was
    /// serving -- 1.3.1 for a label or a description, 4.1.2 for a name -- and it breaks it silently,
    /// because an unresolved IDREF is an error nowhere. The plan named only aria-controls; aria-labelledby,
    /// aria-describedby, aria-owns and for are the ones that cost a control its name or its description.
    /// <para>
    /// One exception, named and shared: <see cref="IsExemptCollapsedControls"/>. The subjects come from
    /// <see cref="FailableIdReferences"/> rather than from <see cref="IdReferences"/>, so the rule and its
    /// contract cannot disagree about which references are in scope.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> EveryIdReferenceResolves(IElement scope) =>
        FailableIdReferences(scope)
            .Where(r => ById(scope, r.Id) is null)
            .Select(r =>
                Describe(r.Element) + " has " + r.Attribute + " pointing at \"" + r.Id + "\", and no "
                + "element with that id is in this render. The attribute is silently ignored, so whatever "
                + "it was providing -- a name, a description, a relationship -- is simply absent.")
            .ToList();

    /// <summary>
    /// Every ARIA attribute name there is, as axe-core 4.14.0 knows them -- 52 of them, and that number is
    /// asserted rather than remembered. This file's own rule for a judgement call is "settle it by what axe
    /// does", because a rule stricter here than there cries wolf; so the authority is the table axe's own
    /// <c>validateAttr</c> consults (<c>standards.ariaAttrs</c>) and not the ARIA spec read by hand. Taken from
    /// the shipped bundle by brace-matching that table, so it is measured and not transcribed from memory.
    /// <para>
    /// WHY A CLOSED LIST AND NOT A SPELLING HEURISTIC. "Within one edit of a real attribute" would have caught
    /// aria-labeledby and nothing else: aria-lablledby and a transposition-plus-drop are two edits away, and a
    /// rule for defects already seen is not worth writing. The usual objection to a closed list -- that it
    /// rejects a legitimate custom attribute -- does not apply to this prefix: ARIA reserves aria-*, and HTML
    /// gives data-* to anyone who wants a convention of their own, so there is no correct markup this refuses.
    /// </para>
    /// <para>
    /// IT FAILS CLOSED, WITH AN ESCAPE HATCH IN THE MESSAGE. The real risk is not a false positive but going
    /// stale: ARIA 1.3 adds names, and axe 4.14.0 already carries four of them (aria-actions, aria-description,
    /// aria-braillelabel, aria-brailleroledescription) while NOT carrying aria-colindextext or
    /// aria-rowindextext. When a newer axe adds a name, <c>AxeBundleTests</c> fails on the table's size and
    /// sends the author here -- that is the lockstep across the two test projects, which cannot reference each
    /// other. Until then a name outside this list is a defect, and the violation message says how to widen it.
    /// </para>
    /// <para>
    /// WHAT THIS DOES NOT CHECK, so nobody reads it as the whole of ARIA validity: whether the attribute is
    /// permitted on this element's role (axe's aria-allowed-attr), whether its VALUE is well formed
    /// (aria-valid-attr-value), and whether a role's required attributes are present (aria-required-attr).
    /// Those need the role model and belong to the browser gate, which has it. This rule answers one question:
    /// is this a real attribute name at all.
    /// </para>
    /// </summary>
    private static readonly HashSet<string> AriaAttributes = new(StringComparer.Ordinal)
    {
        "aria-actions", "aria-activedescendant", "aria-atomic", "aria-autocomplete", "aria-braillelabel",
        "aria-brailleroledescription", "aria-busy", "aria-checked", "aria-colcount", "aria-colindex", "aria-colspan",
        "aria-controls", "aria-current", "aria-describedby", "aria-description", "aria-details", "aria-disabled",
        "aria-dropeffect", "aria-errormessage", "aria-expanded", "aria-flowto", "aria-grabbed", "aria-haspopup",
        "aria-hidden", "aria-invalid", "aria-keyshortcuts", "aria-label", "aria-labelledby", "aria-level",
        "aria-live", "aria-modal", "aria-multiline", "aria-multiselectable", "aria-orientation", "aria-owns",
        "aria-placeholder", "aria-posinset", "aria-pressed", "aria-readonly", "aria-relevant", "aria-required",
        "aria-roledescription", "aria-rowcount", "aria-rowindex", "aria-rowspan", "aria-selected", "aria-setsize",
        "aria-sort", "aria-valuemax", "aria-valuemin", "aria-valuenow", "aria-valuetext",
    };

    /// <summary>
    /// How many names the allowlist holds. HALF OF A LOCKSTEP ACROSS TWO TEST PROJECTS that reference each
    /// other nowhere: <c>AxeBundleTests</c> has the axe bundle and asserts its table holds 52 names; this
    /// project has the mirror, and <c>MarkupRuleTests</c> asserts this count is 52 against the same literal.
    /// Neither can see the other's list, so the number is the only thing they can agree on -- and both
    /// literals have to move together, in whichever direction axe moves.
    /// </summary>
    internal static int AriaAttributeCount => AriaAttributes.Count;

    /// <summary>Whether <paramref name="name"/> is a real ARIA attribute name.</summary>
    internal static bool IsAnAriaAttribute(string name) => AriaAttributes.Contains(name);

    /// <summary>
    /// Elements carrying at least one <c>aria-</c> attribute. THE SUBJECT COUNT FOR THE RULE BELOW, and it
    /// counts what was inspected rather than what was wrong, which is the difference between a contract and a
    /// decoration: a floor over violations is zero the moment the bug is fixed, and the rule then passes over
    /// nothing for ever.
    /// </summary>
    public static IReadOnlyList<IElement> ElementsWithAnAriaAttribute(IElement scope) =>
        scope.QuerySelectorAll("*")
            .Where(e => e.Attributes.Any(a => a.Name.StartsWith("aria-", StringComparison.Ordinal)))
            .ToList();

    /// <summary>
    /// SC 4.1.2 Name, Role, Value, Level A, by way of the thing that silently costs a control its name: an
    /// attribute whose name is not an ARIA attribute at all. Nothing in a browser, a validator or a build
    /// complains -- it is an unknown attribute, which is legal everywhere -- so the name is simply never
    /// computed and the control arrives silent.
    /// <para>
    /// THE DEFECT THIS WAS WRITTEN FOR WAS NOT A TYPO, AND THAT IS THE WHOLE POINT. <c>Worklist.razor</c>'s
    /// disclosure panel was written with the real attribute (<c>716784f</c>) and a hand-run axe scan confirmed
    /// the name computed from it (<c>301087a</c>). Then <c>789bd57</c>, "chore: use American English spelling
    /// throughout", rewrote <c>aria-labelledby</c> to <c>aria-labeledby</c> across 191 files -- treating a W3C
    /// attribute name as a British spelling -- and the panel had no accessible name for the 8 days that
    /// followed. A text substitution cannot tell a word from an identifier: the same commit turned Bootstrap's
    /// <c>.initialism</c> class into <c>.initializm</c>.
    /// <para>
    /// So the rule is a CLOSED LIST OF REAL NAMES rather than a dictionary exemption, and that is also why the
    /// three literals this file used to carry were the real hazard: a substitution pass renames the rule engine
    /// and the markup in one stroke, so the engine goes on agreeing with the bug it is grading. One
    /// <c>const</c> cannot be half-renamed; three literals were.
    /// </para>
    /// <para>
    /// axe's <c>aria-valid-attr</c> would catch this in a browser, and it is a <c>wcag2a</c> rule the gate
    /// asserts (<c>AxeBundleTests</c> pins that). The gate does not reach the editor TODAY -- the editor
    /// assembly is Debug-only (<c>MovieLibrary.Web.csproj</c>) and the gate publishes Release -- but that is a
    /// matter of how the gate is pointed, not a law: <c>A11Y_BASE_URL</c> aims the harness at any running
    /// server, and the editor has in fact been scanned that way twice. What this rule gives that a scan does
    /// not is that it runs on every build, in Release, with no artefact and no server.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> EveryAriaAttributeIsARealOne(IElement scope) =>
        ElementsWithAnAriaAttribute(scope)
            .SelectMany(e => e.Attributes
                .Select(a => a.Name)
                .Where(n => n.StartsWith("aria-", StringComparison.Ordinal) && !IsAnAriaAttribute(n))
                .Select(n => Describe(e) + " has \"" + n + "\", which is not an ARIA attribute. "
                    + NearestAriaAttribute(n) + "Nothing rejects an unknown attribute -- not the browser, not "
                    + "the build -- so whatever it was meant to provide is absent and silent. If it is a real "
                    + "attribute from a newer ARIA version, add it to MarkupRules.AriaAttributes and say which "
                    + "version added it."))
            .ToList();

    /// <summary>
    /// The closest real attribute name, as a HINT inside the message and never as the rule: edit distance is
    /// useful for telling an author what they meant and useless as a gate, because the next misspelling may be
    /// two edits out. Silent when nothing is close, rather than offering a bad guess.
    /// </summary>
    private static string NearestAriaAttribute(string name)
    {
        var nearest = AriaAttributes
            .Select(a => (Name: a, Distance: EditDistance(name, a)))
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .First();

        return nearest.Distance <= 3 ? "Did you mean \"" + nearest.Name + "\"? " : "";
    }

    private static int EditDistance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        var current = new int[b.Length + 1];

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
                current[j] = Math.Min(
                    Math.Min(previous[j] + 1, current[j - 1] + 1),
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
    /// <summary>
    /// The role tokens a role attribute may hold: the 100 names axe-core 4.14.0's role table carries, less
    /// the 12 it marks <c>type:"abstract"</c> -- command, composite, input, landmark, range, roletype,
    /// section, sectionhead, select, structure, widget, window -- which ARIA says an author must never write
    /// on an element. 88 remain. Both numbers were measured by brace-matching that table out of the shipped
    /// bundle, and the list below was generated from the measurement rather than typed.
    /// <para>
    /// WHY A ROLE LIST BELONGS IN THIS FILE. A token that is not a role is not an error anywhere -- ARIA
    /// says to ignore it, the browser ignores it, the build says nothing -- and the element quietly keeps its
    /// implicit role. <c>role="gruop"</c> on the Worklist panel is 301087a with a misspelling in place of an
    /// omission: role generic, the name dropped, nothing reporting it. This file already carries the history
    /// of a repo-wide spelling pass mangling <c>aria-labelledby</c> across 191 files; the same accident
    /// applied to a role token was invisible to every rule here until this list existed.
    /// </para>
    /// </summary>
    private static readonly HashSet<string> Roles = new(StringComparer.Ordinal)
    {
        "alert", "alertdialog", "application", "article", "banner", "blockquote", "button", "caption", "cell",
        "checkbox", "code", "columnheader", "combobox", "comment", "complementary", "contentinfo", "definition",
        "deletion", "dialog", "directory", "document", "emphasis", "feed", "figure", "form", "grid", "gridcell",
        "group", "heading", "image", "img", "insertion", "link", "list", "listbox", "listitem", "log", "main",
        "mark", "marquee", "math", "menu", "menubar", "menuitem", "menuitemcheckbox", "menuitemradio", "meter",
        "navigation", "none", "note", "option", "paragraph", "presentation", "progressbar", "radio", "radiogroup",
        "region", "row", "rowgroup", "rowheader", "scrollbar", "search", "searchbox", "sectionfooter",
        "sectionheader", "separator", "slider", "spinbutton", "status", "strong", "subscript", "suggestion",
        "superscript", "switch", "tab", "table", "tablist", "tabpanel", "term", "text", "textbox", "time", "timer",
        "toolbar", "tooltip", "tree", "treegrid", "treeitem",
    };

    /// <summary>
    /// How many role tokens the allowlist holds. The third lockstep with <c>AxeBundleTests</c>, which has
    /// the bundle and asserts 100 keys of which 12 are abstract. Neither project can see the other's half.
    /// </summary>
    internal static int RoleCount => Roles.Count;

    /// <summary>Whether <paramref name="role"/> is a role an author may write on an element.</summary>
    internal static bool IsARealRole(string role) => Roles.Contains(role);

    /// <summary>Elements carrying a role attribute. The subject count for the rule below.</summary>
    public static IReadOnlyList<IElement> ElementsWithARole(IElement scope) =>
        scope.QuerySelectorAll("[role]")
            .Where(e => (e.GetAttribute("role") ?? "").Trim().Length > 0)
            .ToList();

    /// <summary>
    /// SC 4.1.2 Name, Role, Value, Level A, the ROLE half: a token that is not a role at all. ARIA says to
    /// ignore it, so the element keeps its implicit role and every ARIA attribute written for the role that
    /// was meant silently applies to something else -- or, where the implicit role forbids a name, is
    /// dropped. axe catches this as <c>aria-allowed-role</c> and <c>aria-roles</c>; this runs on every
    /// build, in Release, with no server, over the editor the gate does not reach.
    /// <para>
    /// AN ABSTRACT ROLE COUNTS AS NOT A ROLE, which is not pedantry: ARIA says authors MUST NOT use one,
    /// and a browser resolving <c>role="widget"</c> or <c>role="section"</c> gives the element its implicit
    /// role exactly as it does for a typo. axe's own <c>getExplicitRole</c> rejects them the same way.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> EveryRoleIsARealRole(IElement scope) =>
        ElementsWithARole(scope)
            .SelectMany(e => (e.GetAttribute("role") ?? "")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                // Lowercased to compare and reported AS WRITTEN, so the author can find the token: a role
                // is matched without regard to case (measured -- role="Group" passes axe exactly as
                // role="group" does), and a message naming a token that appears nowhere in the file is a
                // message that wastes the reader's time.
                .Where(token => !IsARealRole(token.ToLowerInvariant()))
                .Select(token => Describe(e) + " has role=\"" + token + "\", which is not a role an author "
                    + "may write. ARIA says to ignore it, so the element keeps its implicit role: nothing "
                    + "reports an error, and whatever the role was for -- the semantics, and any aria- "
                    + "attribute that only means something on it -- is silently absent. If it is a real "
                    + "role from a newer ARIA version, add it to MarkupRules.Roles and say which version "
                    + "added it; if it is abstract, an author may not use it at all."))
            .ToList();

    // ---------------------------------------------------------------- a name the role forbids

    /// <summary>
    /// The two attributes an author names an element with, spelled from the const rather than written out, so
    /// a substitution pass cannot rename one of them and leave the engine agreeing with the bug it grades.
    /// <para>
    /// TWO AND NOT FOUR, and the other two are gaps named rather than hidden. axe's eleven inline entries
    /// prohibit <c>aria-actions</c> beside the two labels: it is ARIA 1.3-only, appears nowhere in this app,
    /// and is not a name. ARIA's prohibited block for generic also lists <c>aria-roledescription</c>, which
    /// is dropped just as silently -- but it is in none of axe's prohibitedAttrs arrays, so adding it here
    /// would make the rule stricter than the table it derives from. If one is ever written in this repo, the
    /// honest fix is to measure what axe does with it rather than to reason about it.
    /// </para>
    private static readonly string[] NamingAttributes = { "aria-label", LabelledBy };

    /// <summary>
    /// The roles axe-core 4.14.0 carries a <c>prohibitedAttrs</c> entry for: thirteen, measured out of the
    /// shipped bundle's role table rather than read off the ARIA spec by hand. Eleven of them name
    /// <c>["aria-actions","aria-label","aria-labelledby"]</c> inline; <c>none</c> and <c>presentation</c> share
    /// one hoisted object naming the two label attributes.
    /// <para>
    /// <c>term</c> and <c>time</c> are absent, and the version this table tracks is why. ARIA 1.2 gives both
    /// <c>Name From: author</c> and no prohibited block at all; it is the ARIA 1.3 editor's draft that makes
    /// them prohibited. axe 4.14.0's table is VERSION-MIXED -- <c>mark</c>, <c>suggestion</c> and
    /// <c>aria-actions</c> are all 1.3-only and all three are in the thirteen above, while term and time sit
    /// at their 1.2 values -- so "ARIA 1.2 against axe" is the wrong axis for the disagreement and an
    /// earlier draft of this paragraph had it backwards. A browser run settles that the table is axe's real
    /// behaviour here and not just its data: <c>&lt;dt aria-label&gt;</c>, which is role term, comes back a
    /// PASS.
    /// </para>
    /// <para>
    /// WHICH ROLES PROHIBIT A NAME IS SETTLED BY AXE, AND THE SEVERITY IS NOT. The standing rule in this
    /// file -- a rule stricter than the browser gate cries wolf -- governs the SET: prohibiting a name where
    /// axe permits one would fail correct markup. It does not govern how loudly this rule reports what axe
    /// also objects to, which is a house decision taken deliberately and recorded against the rule itself.
    /// Keeping those two apart is the difference between a principle and a slogan used to settle whichever
    /// way is convenient.
    /// </para>
    /// <para>
    /// THE TABLE ANSWERS FOR A DECLARED ROLE AND NOTHING ELSE. axe has a second branch for an element with
    /// no role -- its messages are "cannot be used with role X" against "cannot be used on X elements with
    /// no valid role attribute" -- and that branch is wider than the table: measured in Edge,
    /// <c>&lt;time aria-label&gt;</c> is reported through it, because axe maps no implicit role to
    /// &lt;time&gt; at all, while role <c>time</c> itself permits a name. The two branches are the two
    /// <see cref="RoleForNaming"/> has.
    /// </para>
    /// <para>
    /// <c>generic</c> is NOT in axe's table, and that absence is measured too rather than assumed -- axe's
    /// <c>aria-prohibited-attr</c> check handles the no-role case in its own code, not from the table.
    /// <see cref="RolesThatProhibitAName"/> puts it back, because the no-role case is the defect this rule
    /// exists for.
    /// </para>
    /// </summary>
    private static readonly string[] AxeProhibitsANameOn =
    {
        "caption", "code", "deletion", "emphasis", "insertion", "mark", "none", "paragraph", "presentation",
        "strong", "subscript", "superscript", "suggestion",
    };

    /// <summary>
    /// axe's table, for the half of the lockstep that lives in this project. <c>AxeBundleTests</c> holds the
    /// bundle and asserts the table's own size; the two projects reference each other nowhere, so the list
    /// and its size are all they can agree on, and both move together or one of the two tests fails.
    /// </summary>
    internal static IReadOnlyList<string> AxeNameProhibitingRoles => AxeProhibitsANameOn;

    /// <summary>
    /// What the rule actually consults, DERIVED from axe's table so the two cannot drift: axe's thirteen,
    /// less <c>none</c> and <c>presentation</c>, plus <c>generic</c>.
    /// <para>
    /// WHY none AND presentation COME OUT. aria-label and aria-labelledby are global ARIA properties, and
    /// ARIA's presentational role conflict resolution says an element with <c>role="none"</c> or
    /// <c>role="presentation"</c> that carries a global ARIA property does not get that role at all: the
    /// implicit role applies instead. So "presentation prohibits a name" is never the reason a name is
    /// dropped -- the question always devolves to the implicit role, which is what
    /// <see cref="RoleForNaming"/> does. Flagging the declared role would also be WRONG on
    /// <c>&lt;nav role="presentation" aria-label="Main"&gt;</c>, which resolves to navigation and may be
    /// named. axe's own message confirms the resolution and then goes further than this rule does: for
    /// <c>&lt;nav role="presentation" aria-label="n"&gt;</c> it says "not well supported with role
    /// NAVIGATION" -- it names navigation, not presentation -- and still reports it, on support grounds
    /// rather than on permission. This rule allows it, because ARIA permits a name on navigation. Narrower
    /// than axe is the safe direction; stricter is the one that cries wolf.
    /// </para>
    /// <para>
    /// WHY generic GOES IN: commit 301087a. <c>Worklist.razor</c>'s disclosure panel was a bare
    /// <c>&lt;div tabindex="-1" aria-labelledby="..."&gt;</c>. A bare div is role generic, generic prohibits a
    /// name, so the record's title was computed and then discarded -- and <c>EditorFocus.Outright(panel)</c>
    /// (then spelled <c>TryFocus(panel)</c>) does move
    /// focus there, so the confirmation requirement A24 records Aaron choosing, at the price of a keypress,
    /// could not happen. Nothing automated caught it: <c>aria-prohibited-attr</c> is not in
    /// <c>AxeScan.IncompleteIsAFailure</c>, the browser gate does not reach the editor, and this engine had no
    /// equivalent rule. This is that rule, and the fix it asks for is the one that shipped -- a role, not a
    /// deletion.
    /// </para>
    /// </summary>
    private static readonly HashSet<string> RolesThatProhibitAName =
        AxeProhibitsANameOn
            .Except(new[] { "none", "presentation" }, StringComparer.Ordinal)
            .Append("generic")
            .ToHashSet(StringComparer.Ordinal);

    /// <summary>Whether a role forbids an author-supplied name.</summary>
    internal static bool ProhibitsAName(string role) => RolesThatProhibitAName.Contains(role);

    /// <summary>
    /// The implicit role of the HTML elements whose role forbids a name. An OPEN list, and the direction of
    /// its incompleteness is the point: a tag it does not name is simply not flagged.
    /// <para>
    /// Failing closed is right for attribute NAMES -- ARIA reserves the whole <c>aria-</c> prefix, so a name
    /// outside the allowlist is always a defect. It is wrong here, because most of HTML maps to a role that
    /// MAY be named: section, li, td, form, img, nav, table, dialog, figure, every heading. A closed list
    /// would flag correct markup on every tag it had not been told about, which is the crying wolf this file
    /// refuses. The browser gate has the full HTML-AAM mapping; this is the subset a static rule can state
    /// and be right about.
    /// </para>
    /// <para>
    /// b, i, u, small, q, pre, abbr, cite, label, data, samp, bdi and bdo sit here beside div and span,
    /// which is the trap worth naming: they look like semantics and carry none of it into the accessibility
    /// tree. HTML-AAM gives abbr, cite and label no corresponding role at all -- a browser exposes them as
    /// generic, and axe reports every one through its no-role branch -- and maps the rest to generic
    /// outright. <c>s</c> is NOT one of them: HTML-AAM 3.5.110 maps it to <c>deletion</c>, and this table
    /// said generic until that was checked. The flag was right either way and the message named the wrong
    /// role, which is the kind of error only a reader of the output would ever have caught.
    /// </para>
    /// <para>
    /// MEASURED AND LEFT OUT, each for its own reason, so the next reader does not re-measure:
    /// &lt;time&gt; and &lt;dd&gt;, which axe does report -- time through a <c>namingProhibited</c> flag in
    /// its html-elms table, dd as role definition -- because ARIA in HTML maps time to role <c>time</c> and
    /// dd to role <c>definition</c>, and NEITHER role is in axe's prohibited table. Flagging them would
    /// make this table disagree with the set it derives from. &lt;dt&gt;, &lt;li&gt;, &lt;td&gt; and
    /// &lt;section&gt; need no decision at all: axe passes all four, measured.
    /// </para>
    /// <para>
    /// AND ONE DEFECT SHAPE THIS TABLE CANNOT EXPRESS: <c>kbd</c> and <c>var</c> have no corresponding role
    /// in HTML-AAM and are marked Naming Prohibited by ARIA in HTML, so there is no role name to put in a
    /// message about them. They are omitted rather than given a role they do not have.
    /// </para>
    /// </summary>
    private static readonly Dictionary<string, string> ImplicitRolesThatProhibitAName =
        new(StringComparer.Ordinal)
        {
            ["div"] = "generic", ["span"] = "generic", ["b"] = "generic", ["i"] = "generic",
            ["u"] = "generic", ["small"] = "generic", ["q"] = "generic",
            ["pre"] = "generic", ["abbr"] = "generic", ["cite"] = "generic", ["label"] = "generic",
            ["data"] = "generic", ["samp"] = "generic", ["bdi"] = "generic", ["bdo"] = "generic",
            ["p"] = "paragraph", ["em"] = "emphasis", ["strong"] = "strong",
            ["code"] = "code", ["mark"] = "mark", ["sub"] = "subscript", ["sup"] = "superscript",
            ["del"] = "deletion", ["s"] = "deletion", ["ins"] = "insertion",
            ["caption"] = "caption", ["figcaption"] = "caption",
        };

    /// <summary>
    /// The role a NAME is judged against: the declared role, except a token that is not a role at all and
    /// except <c>none</c> and <c>presentation</c>, which a naming attribute resolves away (see
    /// <see cref="RolesThatProhibitAName"/>); otherwise the implicit role, from the table above, then
    /// <c>&lt;a&gt;</c>/<c>&lt;area&gt;</c> without an href, then the widget mapping
    /// <see cref="RoleOf"/> uses.
    /// <para>
    /// A TOKEN THAT IS NOT A ROLE IS NOT A ROLE, which closes the hole a typo would otherwise open:
    /// <c>&lt;div role="gruop" aria-labelledby="t"&gt;</c> is ignored by ARIA, the element is generic, and
    /// the name is dropped. Reading the token as written would have let a misspelling rescue a name that is
    /// not actually exposed -- the Worklist defect with a mangled role in place of a missing one.
    /// <see cref="EveryRoleIsARealRole"/> reports the token itself.
    /// </para>
    /// <para>
    /// IT READS THE DECLARED ROLE, NOT THE COMPUTED ONE, and that is the ceiling on a static rule. There is
    /// no CSS here and no full HTML-AAM mapping, so an element whose role depends on its context -- a td
    /// inside a presentational table, an li outside a list, anything a stylesheet has re-laid -- is not
    /// resolved, and an unknown tag returns null and is left alone. The browser gate computes the real role.
    /// What this gives that a scan does not is that it runs on every build, in Release, with no server.
    /// </para>
    /// </summary>
    public static string? RoleForNaming(IElement e)
    {
        var declared = RealDeclaredRole(e);

        if (declared is not null && declared != "none" && declared != "presentation")
            return declared;

        if (ImplicitRolesThatProhibitAName.TryGetValue(e.LocalName, out var prose))
            return prose;

        // An <a> or <area> with no href is generic -- HTML-AAM 3.5.3 and 3.5.7, and ARIA in HTML marks both
        // Naming Prohibited. It is kept out of the table above because the table is keyed by tag name alone
        // and this one turns on an attribute, and out of ImplicitRole because that answers for RoleOf, whose
        // widget rules read "not a link" from the null it returns today.
        if (e.LocalName is "a" or "area" && !e.HasAttribute("href"))
            return "generic";

        return ImplicitRole(e);
    }

    /// <summary>The declared role if it is a role an author may write, otherwise null.</summary>
    private static string? RealDeclaredRole(IElement e) =>
        DeclaredRole(e) is { } declared && IsARealRole(declared) ? declared : null;

    /// <summary>
    /// Elements carrying aria-label or aria-labelledby. THE SUBJECT COUNT for the rule below: it counts what
    /// was inspected and not what was wrong, which is the difference between a contract and a decoration --
    /// a floor over violations is zero the moment the bug is fixed, and the rule then passes over nothing for
    /// ever.
    /// </summary>
    public static IReadOnlyList<IElement> ElementsWithANamingAttribute(IElement scope) =>
        scope.QuerySelectorAll("*")
            .Where(e => NamingAttributes.Any(e.HasAttribute))
            .ToList();

    /// <summary>
    /// SC 4.1.2 Name, Role, Value, Level A, by way of the OTHER way a name is lost in silence: the attribute
    /// is real and spelled right, and the role it sits on forbids an author-supplied name, so the name is
    /// computed and then thrown away. Its sibling rule
    /// <see cref="EveryAriaAttributeIsARealOne"/> answers "is this a real attribute name"; this one answers
    /// "is a name allowed here at all".
    /// <para>
    /// HIDDEN SUBTREES ARE NOT SKIPPED, unlike the rules about what a reader can perceive today. Being
    /// hidden is not one of the things that could make this markup correct -- the name is dropped whenever
    /// the element is shown -- and the one real instance of this defect was on a panel that is hidden until
    /// a row is expanded, which is to say hidden in exactly the state a scan of a quiet page would catch it
    /// in. Its sibling rule counts hidden elements for the same reason.
    /// </para>
    /// <para>
    /// WHY THIS IS A BUILD FAILURE WHEN THE BROWSER GATE WOULD NOT FAIL ON IT, measured in Edge against
    /// the real bundle over a page carrying thirty of these cases: axe reported every single one as
    /// INCOMPLETE -- "aria-label attribute is not well supported on \"div\" elements with no valid role
    /// attribute" -- and not one as a violation. <c>aria-prohibited-attr</c> is not in
    /// <c>AxeScan.IncompleteIsAFailure</c>, so the gate cannot fail on this class at all, however it is
    /// pointed. That is the gap this rule fills, and it makes it a HOUSE RULE and not an echo of axe: a
    /// name whose support axe itself calls inconsistent is not a name this project relies on, so the
    /// element gets a role instead. 301087a is that decision already taken once, by hand, on the one
    /// instance that reached a user.
    /// </para>
    /// <para>
    /// AN EMPTY VALUE IS NOT FLAGGED. aria-label="" names nothing, so there is no name to drop and nothing
    /// to tell the author that they cannot have; the id-reference rule has the empty aria-labelledby case.
    /// </para>
    /// </summary>
    public static IReadOnlyList<string> EveryNamingAttributeSitsOnARoleThatPermitsOne(IElement scope) =>
        ElementsWithANamingAttribute(scope)
            .Where(e => RoleForNaming(e) is { } role && ProhibitsAName(role) && !AnAncestorTakesTheName(e))
            .SelectMany(e => NamingAttributes
                .Where(a => (e.GetAttribute(a) ?? "").Trim().Length > 0)
                .Select(a => NameTheRoleForbids(e, a)))
            .ToList();

    /// <summary>
    /// The roles whose own name comes FROM THEIR CONTENTS, among the leaf widgets this engine knows. A name
    /// on a generic-role element inside one of these is not dropped -- it is consumed: accname computes the
    /// ancestor's name by recursing into each child and taking that child's own name, so the aria-label on
    /// the span in <c>&lt;button&gt;&lt;span aria-label="Close"&gt;x&lt;/span&gt;&lt;/button&gt;</c> becomes
    /// the BUTTON's name. Without this exemption the rule flags that shape, which is correct markup, and its
    /// message states the opposite of what happens. axe exempts it too, by the closest ancestor's role TYPE
    /// being widget.
    /// <para>
    /// The five leaf widgets whose name comes from the AUTHOR rather than from their contents -- textbox,
    /// searchbox, slider, spinbutton, scrollbar -- are deliberately absent, because inside one of those the
    /// descendant's name really is dropped. axe's exemption is by role type and so covers them; this one
    /// does not, which is the one place this rule is stricter than axe. Stated rather than hidden: no such
    /// markup exists here, and the day it does, the fix is axe's nameFromContent table, measured.
    /// </para>
    /// </summary>
    private static readonly HashSet<string> NamedFromTheirContents = new(StringComparer.Ordinal)
    {
        "button", "link", "checkbox", "radio", "switch", "tab", "option",
        "menuitem", "menuitemcheckbox", "menuitemradio",
    };

    private static bool AnAncestorTakesTheName(IElement e) =>
        e.ParentElement is not null
        && SelfAndAncestors(e.ParentElement)
            .Any(a => RoleForNaming(a) is { } role && NamedFromTheirContents.Contains(role));

    /// <summary>
    /// The violation message: what was written, which role is refusing it, that the name is dropped in
    /// silence, and the fix -- which for the no-role case is a role and NOT a deletion, because deleting the
    /// attribute keeps the markup tidy and discards what the name was for.
    /// </summary>
    private static string NameTheRoleForbids(IElement e, string attribute)
    {
        var role = RoleForNaming(e)!;
        var declared = DeclaredRole(e);

        var cause = declared == role
            ? "its role is declared " + role
            : declared is null
                ? "a bare <" + e.LocalName + "> is role " + role
                : !IsARealRole(declared)
                    ? "role=\"" + declared + "\" is not a role an author may write, so ARIA ignores it and "
                      + "the <" + e.LocalName + "> is role " + role
                    : "role=\"" + declared + "\" is resolved away by the name itself -- ARIA's "
                      + "presentational role conflict -- leaving role " + role;

        var fix = declared == role
            ? "A role that forbids a name cannot carry one, so one of the two is wrong: change the role to "
              + "one that may be named, or take the name off."
            : "Give the element a role that permits a name -- role=\"group\" is what Worklist.razor's "
              + "disclosure panel carries, for exactly this reason -- rather than deleting the attribute, "
              + "which tidies the markup and throws away what the name was for.";

        return Describe(e) + " has \"" + attribute + "\", and " + cause + ", which forbids an "
            + "author-supplied name. The name is computed and then DROPPED: nothing announces it, and no "
            + "browser, no validator and no build says a word. " + fix;
    }

}
