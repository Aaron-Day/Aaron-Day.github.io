namespace MovieLibrary.Web.A11y.Harness;

/// <summary>
/// The page scripts this gate evaluates in the browser.
/// </summary>
/// <remarks>
/// They are gathered here because most of them observe something no .NET-side test can see at all -
/// document.activeElement, a computed style, an element's own rendered box - and because a measurement
/// written out twice is a measurement that can come to disagree with itself. Strings are double-quoted
/// throughout so that each script survives being read as one C# literal.
/// </remarks>
internal static class Scripts
{
    /// <summary>
    /// The two colors a fully transparent outline computes to, for reading the color leg of
    /// <see cref="FocusRing"/>'s output. <c>transparent</c> is defined as <c>rgba(0, 0, 0, 0)</c>, and the
    /// keyword survives in some computed-style readings.
    /// </summary>
    /// <remarks>
    /// It lives beside the script whose output it interprets, and not in the class that first needed it,
    /// because a second caller copying the list is how two readings of one measurement come to disagree --
    /// the reason the class remarks give for gathering the scripts here at all. A ring test that checks
    /// style and thickness but not color passes a fully transparent outline, which draws nothing.
    /// </remarks>
    public static readonly string[] InvisibleRingColours = ["rgba(0, 0, 0, 0)", "transparent"];

    /// <summary>Whether the grid holds exactly this many tiles.</summary>
    public const string TileCountIs =
        "n => document.querySelectorAll(\"ul.grid[role=list] > li\").length === n";

    /// <summary>Whether the rating group's CHECKED option is the one whose NAME reads this.</summary>
    /// <remarks>
    /// Found through the checked input's own wrapping label rather than by index or by value, because the
    /// label is what a reader is told and the value attribute is not. It also survives the group being
    /// reordered, which "the ninth input" would not.
    ///
    /// IT READS THE visually-hidden SPAN AND NOT THE LABEL'S textContent, which is the difference between
    /// this and the version that came before ten stars. The label now holds three children: an aria-hidden
    /// star with no text, the span that IS the radio's accessible name, and an aria-hidden tooltip reading
    /// "7/10". textContent concatenates all of it into "77/10" and would never match a want of "7" --
    /// while the accessible name is "7", because aria-hidden content is excluded from the name and the
    /// span is not. Reading the span is therefore reading what the reader is actually told; reading
    /// textContent would be reading what the page happens to contain.
    /// </remarks>
    public const string RatingChosenIs =
        "want => { const c = document.querySelector(\"fieldset.rating input[type=radio]:checked\"); "
        + "const n = c && c.closest(\"label\")?.querySelector(\".visually-hidden\"); "
        + "return !!n && n.textContent.trim() === want; }";

    /// <summary>Whether a region, by id, holds exactly this text.</summary>
    public const string RegionHolds =
        "a => { const el = document.getElementById(a[0]); return !!el && el.textContent === a[1]; }";

    /// <summary>The id of whatever holds focus, empty when the body or nothing does.</summary>
    public const string FocusedId =
        "() => document.activeElement ? document.activeElement.id : \"\"";

    /// <summary>A short description of whatever holds focus, for a failure message a reader can act on.</summary>
    public const string DescribeFocus = """
        () => {
          const a = document.activeElement;
          if (!a) return "(nothing)";
          const id = a.id ? "#" + a.id : "";
          const cls = typeof a.className === "string" && a.className.trim().length > 0
            ? "." + a.className.trim().split(/\s+/).join(".")
            : "";
          const text = (a.textContent || "").trim().replace(/\s+/g, " ").slice(0, 48);
          return a.tagName.toLowerCase() + id + cls + " [" + text + "]";
        }
        """;

    /// <summary>The document's own horizontal scroll figures: scrollWidth, then clientWidth.</summary>
    public const string DocumentWidths = """
        () => {
          const e = document.scrollingElement || document.documentElement;
          return [e.scrollWidth, e.clientWidth];
        }
        """;

    /// <summary>
    /// Every visible element whose right edge sits past the viewport, described with its overflow in CSS px.
    /// </summary>
    /// <remarks>
    /// The document metric alone is not enough. document.scrollingElement.scrollWidth stays equal to
    /// clientWidth whenever the overflowing child sits inside an overflow: hidden ancestor, and the reader
    /// still cannot see the part that is off-screen. The 1 px tolerance is not slack: subpixel rounding of a
    /// fractional grid track routinely puts a right edge at innerWidth + 0.5, and without the tolerance this
    /// would cry wolf over a layout that is correct.
    /// </remarks>
    public const string Overflowing = """
        () => {
          const limit = window.innerWidth + 1;
          const out = [];
          for (const el of document.querySelectorAll("body *")) {
            const style = getComputedStyle(el);
            if (style.visibility === "hidden" || style.display === "none") continue;
            const box = el.getBoundingClientRect();
            if (box.width === 0 && box.height === 0) continue;
            if (box.right <= limit) continue;
            const id = el.id ? "#" + el.id : "";
            const cls = typeof el.className === "string" && el.className.trim().length > 0
              ? "." + el.className.trim().split(/\s+/)[0]
              : "";
            out.push(el.tagName.toLowerCase() + id + cls
                     + " right=" + box.right.toFixed(1)
                     + " over=" + (box.right - window.innerWidth).toFixed(1));
          }
          return out;
        }
        """;

    /// <summary>
    /// Every visible standalone control, with its rendered box. This feeds the print-only house-rule report
    /// on --touch, which is 44px on the published site and 24px inside the editor's own scope -- one token
    /// with two values since 2026-12-25, so a report taken on /editor is read against 24 and one taken on a
    /// public page against 44 (RecordEditor.razor.css records that trade). The conformance question belongs
    /// to axe's own target-size rule, which the tag list enables; nothing here asserts a size.
    /// </summary>
    public const string Controls = """
        () => {
          const selector = "a[href], button, [role=button], input:not([type=hidden]), select, textarea, summary";
          const out = [];
          for (const el of document.querySelectorAll(selector)) {
            const style = getComputedStyle(el);
            if (style.visibility === "hidden" || style.display === "none") continue;
            const box = el.getBoundingClientRect();
            if (box.width === 0 || box.height === 0) continue;
            const id = el.id ? "#" + el.id : "";
            const cls = typeof el.className === "string" && el.className.trim().length > 0
              ? "." + el.className.trim().split(/\s+/).join(".")
              : "";
            out.push({
              what: el.tagName.toLowerCase() + id + cls,
              name: (el.getAttribute("aria-label") || el.textContent || "").trim()
                      .replace(/\s+/g, " ").slice(0, 40),
              width: Math.round(box.width * 10) / 10,
              height: Math.round(box.height * 10) / 10
            });
          }
          return out;
        }
        """;

    /// <summary>
    /// Takes a selector. Returns the number of RENDERED elements it matched, then one entry per rendered
    /// element whose box is under the <c>--touch</c> token on either axis: its text and the very box that was
    /// judged.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>THE VISIBILITY FILTER IS THE WHOLE POINT, and it is here rather than in each caller because a
    /// measurement written out twice is a measurement that can come to disagree with itself</b> -- the reason
    /// the class remarks give for gathering the scripts here. Both callers ask the same question of a
    /// different selector, and the version each wrote for itself measured controls that are not on the page.
    /// </para>
    /// <para>
    /// <b>A closed <c>details</c> is not laid out</b>: Chromium gives <c>::details-content</c>
    /// <c>content-visibility: hidden</c>, so a control behind a shut disclosure has no box at all, and a
    /// predicate that reads one anyway judges a phantom. The games panel keeps four of its five groups shut on
    /// a filtered arrival -- each group's <c>open</c> is a derived latch -- so an unfiltered query over that
    /// page reaches four first option labels nobody can see or press, which is not what a target-size row is
    /// about. The guard is the one <see cref="Controls"/> already makes, with <c>getClientRects()</c> added
    /// because that is the reading a skipped subtree answers emptily.
    /// </para>
    /// <para>
    /// <b>One read per element, used for both decisions.</b> Rendered-ness and size are judged from the SAME
    /// <c>getClientRect</c> call, and the entry prints that call's own numbers. Reading the box a second time
    /// to describe it is how the CI failure came to report four boxes of 44px height under a 44px floor:
    /// arithmetically impossible at face value, because the box printed was never the box judged.
    /// </para>
    /// </remarks>
    public const string UnderTheTouchToken = """
        selector => {
          const touch = parseFloat(getComputedStyle(document.documentElement).getPropertyValue("--touch"));
          const read = [...document.querySelectorAll(selector)].map(el => {
            const rects = el.getClientRects().length;
            const style = getComputedStyle(el);
            const box = el.getBoundingClientRect();
            return {
              text: el.textContent.trim(),
              box: box,
              rendered: rects > 0 && style.visibility !== "hidden" && style.display !== "none"
                        && box.width > 0 && box.height > 0
            };
          });
          const shown = read.filter(r => r.rendered);
          const small = shown.filter(r => r.box.width < touch - .5 || r.box.height < touch - .5)
            .map(r => (r.text + " " + r.box.width + "x" + r.box.height).trim());
          return [String(shown.length), ...small];
        }
        """;

    /// <summary>
    /// The resolved scroll-padding-bottom on the root in CSS px, beside the two values it is the maximum of
    /// and the viewport height that decides between them: [resolved, 6rem, --bar-max, viewport]. app.css
    /// reserves max(6rem, var(--bar-max)) so that a control scrolled into view is never left under the fixed
    /// error bar.
    /// </summary>
    /// <remarks>
    /// An array and not an object, because Playwright's .NET binding deserializes a returned object only
    /// into a type it can construct with no arguments and fill by property, and it rejects a record outright
    /// with "Return type mismatch ... got Object". Four doubles in a known order cost one comment.
    /// </remarks>
    public const string ScrollReserve = """
        () => {
          const root = getComputedStyle(document.documentElement);
          const rem = parseFloat(root.fontSize);
          return [
            parseFloat(root.scrollPaddingBottom),
            6 * rem,
            0.4 * window.innerHeight,
            window.innerHeight
          ];
        }
        """;

    /// <summary>
    /// The number of grid columns the layout actually produced, read off the resolved template rather than
    /// counted from tile positions, so a wrapped row cannot be mistaken for a column.
    /// </summary>
    public const string GridColumns = """
        () => {
          const grid = document.querySelector("ul.grid");
          if (!grid) return 0;
          return getComputedStyle(grid).gridTemplateColumns.split(" ").filter(v => v.length > 0).length;
        }
        """;

    /// <summary>
    /// Every caption fact on every tile, measured against the column it has to fit in: its own rendered
    /// width, how many lines its text took, the width of the tile's list item, and how far past that item's
    /// right edge it reaches.
    /// </summary>
    /// <remarks>
    /// <b>A fact is measured against its LIST ITEM, which is the grid's track.</b> Not against the caption:
    /// the tile's own column is sized from what is in it, so a fact that may not break widens the caption
    /// along with itself and reads as fitting it exactly while the pair stand out of the track. Not against
    /// the viewport either, because the grid clips nothing: a fact wider than its track pushes its own right
    /// edge out long before the document's <c>scrollWidth</c> moves, and on a left-hand column it never
    /// reaches the viewport edge at all. <see cref="Overflowing"/> is the viewport half of the same question.
    /// <para>
    /// <b>The line count is read off the text and not off the span.</b> The span is a flex item, so it has
    /// one box however its words break. Two lines is not a defect but the wrap rule working, which is why
    /// the count is printed rather than asserted.
    /// </para>
    /// <para>
    /// Hidden facts are skipped for <see cref="Overflowing"/>'s reason: an element with no box cannot
    /// overflow anything. An absent fact is not in the list at all -- the tile renders nothing for one --
    /// so a caller that needs a particular fact to have been measured has to say so by name.
    /// </para>
    /// </remarks>
    public const string CaptionFacts = """
        () => {
          const out = [];
          for (const el of document.querySelectorAll(".tile-meta > span")) {
            const style = getComputedStyle(el);
            if (style.visibility === "hidden" || style.display === "none") continue;
            const box = el.getBoundingClientRect();
            if (box.width === 0 && box.height === 0) continue;
            const cell = el.closest("li").getBoundingClientRect();
            // Counted off the TEXT: the span is a flex item, so it has one box however its words break, and
            // that box can be stretched taller than its text.
            const range = document.createRange();
            range.selectNodeContents(el);
            const lines = new Set([...range.getClientRects()].map(r => Math.round(r.top))).size;
            const cls = typeof el.className === "string" && el.className.trim().length > 0
              ? el.className.trim().split(/\s+/)[0]
              : "(no class)";
            out.push(cls
                     + "|" + el.textContent.trim()
                     + "|w=" + box.width.toFixed(1)
                     + "|lines=" + lines
                     + "|column=" + cell.width.toFixed(1)
                     + "|over=" + (box.right - cell.right).toFixed(1)
                     + "|wrap=" + style.overflowWrap
                     + "|space=" + style.whiteSpace);
          }
          return out;
        }
        """;

    /// <summary>
    /// The width the widest element matching a selector would take if it were not allowed to break, in CSS px.
    /// </summary>
    /// <remarks>
    /// Read off a copy taken out of flow, so the page's own layout is left as it was. The copy keeps the
    /// element's classes and scope attributes, so it is set in the same type.
    /// </remarks>
    public const string WidestUnbroken = """
        selector => {
          let widest = 0;
          for (const el of document.querySelectorAll(selector)) {
            const copy = el.cloneNode(true);
            copy.style.position = "absolute";
            copy.style.whiteSpace = "nowrap";
            el.parentElement.appendChild(copy);
            widest = Math.max(widest, copy.getBoundingClientRect().width);
            copy.remove();
          }
          return Math.round(widest * 10) / 10;
        }
        """;

    /// <summary>The computed display of an element, by id.</summary>
    public const string DisplayOf = """
        id => {
          const el = document.getElementById(id);
          return el ? getComputedStyle(el).display : "(absent)";
        }
        """;

    /// <summary>The computed display of the first element matching a selector.</summary>
    public const string DisplayOfSelector = """
        selector => {
          const el = document.querySelector(selector);
          return el ? getComputedStyle(el).display : "(absent)";
        }
        """;

    /// <summary>
    /// Reveals #blazor-error-ui the way the Blazor runtime itself does, with an inline display: block. A
    /// stylesheet cannot override that inline style, which is exactly why app.css puts the bar's layout rules
    /// on .error-ui-inner instead.
    /// </summary>
    public const string RevealErrorBar = """
        () => {
          const bar = document.getElementById("blazor-error-ui");
          if (!bar) return false;
          bar.style.display = "block";
          return true;
        }
        """;

    /// <summary>Every element in the document that claims an assertive announcement channel.</summary>
    public const string AssertiveChannels = """
        () => Array.from(document.querySelectorAll("[role=alert], [aria-live=assertive]"))
                   .map(el => el.tagName.toLowerCase() + (el.id ? "#" + el.id : ""))
        """;

    /// <summary>Whether an element has an attribute at all, which is not the same as its value being empty.</summary>
    public const string HasAttribute =
        "a => { const el = document.getElementById(a[0]); return !!el && el.hasAttribute(a[1]); }";

    /// <summary>
    /// Whether the pager button with this label carries no real disabled state and still takes focus.
    /// Asserted against the DOM because Playwright's own Locator.IsDisabledAsync reports an aria-disabled
    /// button as disabled, which is its actionability heuristic and not what the markup says.
    /// </summary>
    /// <remarks>
    /// It RESTORES focus afterwards. ExpectPagerAsync runs this immediately before every Ready-state scan,
    /// so without the restore a probe named "stays focusable" would be the thing deciding where focus is
    /// for the scan that follows. Harmless for axe, which reads no focus, but a measurement that quietly
    /// changes the state it measures is not one to leave lying about.
    /// </remarks>
    /// <remarks>
    /// <b>It takes the PAGER as well as the label</b>, because a wall has two of them -- above the tiles
    /// and below them -- and a probe that searched the document would have answered for the first one
    /// twice, reporting the pager below as focusable without ever having touched it.
    /// </remarks>
    public const string TakesFocusAndIsNotDisabled = """
        ({ pager, label }) => {
          const buttons = Array.from(document.querySelectorAll(pager + " button"));
          const el = buttons.find(b => (b.textContent || "").trim() === label);
          if (!el) return false;
          if (el.hasAttribute("disabled") || el.disabled) return false;
          const was = document.activeElement;
          el.focus();
          const took = document.activeElement === el;
          if (was instanceof HTMLElement) was.focus(); else el.blur();
          return took;
        }
        """;

    /// <summary>
    /// How this document was navigated to, from its Navigation Timing entry: "reload", "navigate",
    /// "back_forward" or "prerender". A document replaced by following a link reports "navigate"; only
    /// location.reload(), or the browser's own reload control, reports "reload".
    /// </summary>
    public const string NavigationType = """
        () => {
          const entry = performance.getEntriesByType("navigation")[0];
          return entry ? entry.type : "(no navigation entry)";
        }
        """;

    /// <summary>Marks the window, so that a reload can be detected by the mark having gone.</summary>
    public const string Mark = "() => { window.a11yReloadMark = true; }";

    /// <summary>Whether the mark survives, which is to say whether this is still the same document.</summary>
    public const string MarkSurvives = "() => window.a11yReloadMark === true";


    /// <summary>
    /// The focused element's own box, hit-tested at its centre, its four corners, and the centre of
    /// whatever part of it is on the viewport.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The corners are taken ONE PIXEL INSIDE each edge.</b> A rect's right and bottom are exclusive, so
    /// <c>elementFromPoint(box.right, box.bottom)</c> asks about the pixel AFTER the element and answers
    /// about whatever is next to it. Probing the literal corners reports a correct layout as obscured at
    /// two of its four corners, every time.
    /// </para>
    /// <para>
    /// A probe point outside the viewport is counted separately and is NOT a blocker:
    /// <c>elementFromPoint</c> is defined to return null there, and "scrolled out of view" is not "hidden
    /// by author-created content". Counting it as a blocker would be the hit test crying wolf.
    /// </para>
    /// <para>
    /// Which count belongs to which criterion is <c>ObscuredFocusTests</c>'s business and is written out
    /// there: one clear point is SC 2.4.11 Focus Not Obscured (Minimum), Level AA; all of them is the shape
    /// of SC 2.4.12 (Enhanced), which is Level AAA and is reported rather than asserted.
    /// </para>
    /// <para>
    /// <b>THE CLIPPED CENTRE IS THE SIXTH POINT, AND IT EXISTS BECAUSE FIVE WERE NOT ENOUGH FOR A CONTROL
    /// TALLER THAN THE SPACE THE BAR LEAVES CLEAR.</b> A tile's body link is 359px tall; at 320x256 with
    /// the bar up the clear region is about 153px, so once the browser has scrolled the row to put a
    /// control at its foot in view, that link spans the whole clear region and beyond it in BOTH
    /// directions -- three of its five points are then above the viewport and the other two sit exactly on
    /// the bar's top edge, while a third of the element is plainly on screen between them. Five points
    /// reported that as ENTIRELY HIDDEN, which is the wrong answer to SC 2.4.11's actual question: the
    /// criterion asks whether the component is entirely hidden, and this one is not. The sixth point is
    /// the centre of the element's box CLIPPED to the viewport, which is the only probe that can land in a
    /// visible middle. It cannot excuse a real failure: a control genuinely under the bar has its clipped
    /// centre inside the bar as well, so that point is blocked like the others. For a box wholly inside
    /// the viewport it duplicates the plain centre, which costs one hit test and keeps the five-point
    /// geometry unchanged.
    /// </para>
    /// </remarks>
    public const string FocusObscuration = """
        () => {
          const out = { what: "(nothing)", exists: false, visible: false, width: 0, height: 0,
                        points: 0, clear: 0, offscreen: 0, blockers: [] };
          const a = document.activeElement;
          if (!a || a === document.body || a === document.documentElement) return out;

          out.exists = true;
          const id = a.id ? "#" + a.id : "";
          const cls = typeof a.className === "string" && a.className.trim().length > 0
            ? "." + a.className.trim().split(/\s+/).join(".") : "";
          out.what = a.tagName.toLowerCase() + id + cls;

          const style = getComputedStyle(a);
          const box = a.getBoundingClientRect();
          out.width = Math.round(box.width * 10) / 10;
          out.height = Math.round(box.height * 10) / 10;
          out.visible = style.display !== "none" && style.visibility !== "hidden"
                        && box.width > 0 && box.height > 0;
          if (!out.visible) return out;

          const left = box.left + 1, right = box.right - 1;
          const top = box.top + 1, bottom = box.bottom - 1;
          const probes = [[box.left + box.width / 2, box.top + box.height / 2],
                          [left, top], [right, top], [left, bottom], [right, bottom]];

          // The centre of the part of the box that is ON the viewport. See the remarks: without it a
          // control taller than the clear region reads as entirely hidden while a third of it is on
          // screen. Added only when that part has area, so an element scrolled wholly out of view keeps
          // five points and is diagnosed as off-viewport rather than as obscured.
          const cx0 = Math.max(left, 1), cx1 = Math.min(right, window.innerWidth - 1);
          const cy0 = Math.max(top, 1), cy1 = Math.min(bottom, window.innerHeight - 1);
          if (cx1 > cx0 && cy1 > cy0) probes.push([(cx0 + cx1) / 2, (cy0 + cy1) / 2]);

          for (const point of probes) {
            const x = point[0], y = point[1];
            out.points++;
            if (x < 0 || y < 0 || x > window.innerWidth || y > window.innerHeight) {
              out.offscreen++;
              continue;
            }
            const hit = document.elementFromPoint(x, y);
            if (hit === a || a.contains(hit)) { out.clear++; continue; }
            const hid = hit && hit.id ? "#" + hit.id : "";
            const hcls = hit && typeof hit.className === "string" && hit.className.trim().length > 0
              ? "." + hit.className.trim().split(/\s+/)[0] : "";
            out.blockers.push((hit ? hit.tagName.toLowerCase() + hid + hcls : "(nothing)")
                              + " at " + Math.round(x) + "," + Math.round(y));
          }
          return out;
        }
        """;


    /// <summary>
    /// Whether the page has stopped scrolling: true once six consecutive animation frames report the same
    /// <c>scrollY</c>. <see cref="ForgetScroll"/> resets the sample before each wait.
    /// </summary>
    /// <remarks>
    /// <b>This exists because app.css sets <c>scroll-behavior: smooth</c> on the root</b>, inside
    /// <c>@media (prefers-reduced-motion: no-preference)</c> (the rule is Bootstrap's reboot, taken over). A
    /// browser moving focus to a control that is off the optimal viewing region therefore ANIMATES the
    /// scroll, and a hit test taken straight after the keypress measures a transient position rather than
    /// where the control comes to rest. That is not a theory: measured on this project, the pager buttons read as entirely hidden under the error bar at
    /// 320x256 when probed immediately, and entirely clear of it when probed after the scroll settled. A
    /// gate that reported the first would be reporting a conformance failure that does not exist.
    /// <para>
    /// A condition and not a sleep, which is this harness's rule. The condition is "the position has
    /// stopped changing", which is the only honest signal: the duration of a smooth scroll is the
    /// browser's business and depends on the distance.
    /// </para>
    /// </remarks>
    public const string ScrollSettled = """
        () => {
          const y = Math.round(window.scrollY * 100);
          const was = window.a11yScroll;
          window.a11yScroll = (was && was.y === y) ? { y: y, still: was.still + 1 } : { y: y, still: 0 };
          return window.a11yScroll.still >= 6;
        }
        """;


    /// <summary>Forgets the last scroll sample, so a settle wait cannot pass on a stale one.</summary>
    public const string ForgetScroll = "() => { window.a11yScroll = null; }";


    /// <summary>
    /// Whether the first element matching a selector can actually be reached where it is drawn: "ok", or a
    /// sentence saying why not.
    /// </summary>
    /// <remarks>
    /// A string rather than a bool, because every way this can answer "no" is a different defect and one
    /// word loses which. "(no element matches ...)" is the case a bool would turn into a silent pass the
    /// day a selector stops matching - a hit test against an element that is not there is exactly the
    /// trivially-passing assertion this project keeps catching - so it is a distinct answer and not a
    /// false. <c>display: none</c> comes back verbatim too, so that a failure says the control was hidden
    /// rather than merely missed.
    /// </remarks>
    public const string HitTestableCentre = """
        selector => {
          const el = document.querySelector(selector);
          if (!el) return "(no element matches " + selector + ")";
          const style = getComputedStyle(el);
          if (style.display === "none") return "display: none";
          if (style.visibility === "hidden") return "visibility: hidden";
          const box = el.getBoundingClientRect();
          if (box.width === 0 || box.height === 0)
            return "a zero-sized box, " + box.width + "x" + box.height;
          const x = box.left + box.width / 2, y = box.top + box.height / 2;
          if (x < 0 || y < 0 || x > window.innerWidth || y > window.innerHeight)
            return "its centre is outside the viewport, at " + Math.round(x) + "," + Math.round(y);
          const hit = document.elementFromPoint(x, y);
          if (hit === el || el.contains(hit)) return "ok";
          const id = hit && hit.id ? "#" + hit.id : "";
          const cls = hit && typeof hit.className === "string" && hit.className.trim().length > 0
            ? "." + hit.className.trim().split(/\s+/)[0] : "";
          return "its centre at " + Math.round(x) + "," + Math.round(y) + " hits "
                 + (hit ? hit.tagName.toLowerCase() + id + cls : "nothing");
        }
        """;


    /// <summary>
    /// The traversal filter and the describe helper that <see cref="ClippedContent"/> and
    /// <see cref="ClippingContainers"/> share, spliced into the body of each.
    /// </summary>
    /// <remarks>
    /// <b>They are shared because a bad-list and its T1 floor that disagree about their own subject set is
    /// a gate measuring nothing.</b> The two scripts used to carry copies of the exemption, so narrowing it
    /// in one and not the other would have left a floor counting elements the scan beside it no longer
    /// looked at - and that drift is invisible from the outside, because both halves still answer.
    /// <para>
    /// <c>Exempt</c> is where the carve-out lives. <c>.visually-hidden</c> is a 1x1 clipped box by design
    /// and is always exempt; <c>.visually-hidden-focusable</c> is the same box only while it is unfocused,
    /// which is what the <c>.visually-hidden-focusable:not(:focus):not(:focus-within)</c> selector in app.css
    /// says. Focused, the skip link is an ordinary visible control, and a control that clips its own label
    /// is what this scan is for.
    /// </para>
    /// </remarks>
    private const string ClipHelpers = """
          function Exempt(el) {
            if (el.closest(".visually-hidden")) return true;
            const focusable = el.closest(".visually-hidden-focusable");
            return !!focusable && !focusable.contains(document.activeElement);
          }
          function Describe(el) {
            const id = el.id ? "#" + el.id : "";
            const cls = typeof el.className === "string" && el.className.trim().length > 0
              ? "." + el.className.trim().split(/\s+/)[0] : "";
            return el.tagName.toLowerCase() + id + cls;
          }
        """;


    /// <summary>
    /// Every visible element that clips its own overflow and holds more content than fits, with the axis
    /// and the overflow in CSS px.
    /// </summary>
    /// <remarks>
    /// <b>The visually-hidden pattern is exempt, and that carve-out is the reason this needs a comment.</b>
    /// app.css's <c>.visually-hidden</c> is a 1x1 box with <c>overflow: hidden</c> and a clip rect, so
    /// EVERY element carrying it clips content by design - the skip link, the boot shell's heading and
    /// all three announcer regions among them. Without the carve-out this reports them as clipped
    /// elements on a correct page and can never go green. Rule T1 then applies to the carve-out in turn,
    /// which is what <see cref="ClippingContainers"/> is for: the caller has to be told how many subjects
    /// survive it rather than assume any did. The carve-out itself is in <see cref="ClipHelpers"/>, and it
    /// no longer covers the skip link while that link is focused and visible.
    /// </remarks>
    public const string ClippedContent = "() => {\n" + ClipHelpers + "\n" + """
          const out = [];
          for (const el of document.querySelectorAll("body *")) {
            if (Exempt(el)) continue;
            const s = getComputedStyle(el);
            if (s.display === "none" || s.visibility === "hidden") continue;
            const clipsY = s.overflowY === "hidden" || s.overflowY === "clip";
            const clipsX = s.overflowX === "hidden" || s.overflowX === "clip";
            if (!clipsY && !clipsX) continue;
            const overY = clipsY ? el.scrollHeight - el.clientHeight : 0;
            const overX = clipsX ? el.scrollWidth - el.clientWidth : 0;
            const what = Describe(el);
            if (overY > 1) out.push(what + " clips " + overY + "px of its content vertically");
            if (overX > 1) out.push(what + " clips " + overX + "px of its content horizontally");
          }
          return out;
        }
        """;


    /// <summary>
    /// Every element that clips its own overflow, the exempt pattern aside, whether or not it is
    /// overflowing. The subjects <see cref="ClippedContent"/> looks at, listed so a failure can say what was in
    /// play.
    /// </summary>
    /// <remarks>
    /// <b>This is printed, not asserted, and it is not a rule T1 floor.</b> Nothing fails if it finds nothing,
    /// and today it finds only two boxes that cannot lose text (see TextOverrideTests). The call that uses
    /// it says so rather than claiming coverage.
    /// It takes its traversal filter and its describe helper from <see cref="ClipHelpers"/>, which is the
    /// whole point of that constant: this listing and the scan it describes must agree about which elements
    /// they are talking about.
    /// </remarks>
    public const string ClippingContainers = "() => {\n" + ClipHelpers + "\n" + """
          const out = [];
          for (const el of document.querySelectorAll("body *")) {
            if (Exempt(el)) continue;
            const s = getComputedStyle(el);
            if (s.display === "none" || s.visibility === "hidden") continue;
            const clips = ["hidden", "clip"];
            if (!clips.includes(s.overflowY) && !clips.includes(s.overflowX)) continue;
            out.push(Describe(el) + " overflow " + s.overflowX + "/" + s.overflowY);
          }
          return out;
        }
        """;

    /// <summary>
    /// How an element's text is actually spaced, in a fixed order: what it is, font-size, line-height,
    /// letter-spacing, word-spacing, margin-bottom.
    /// </summary>
    /// <remarks>
    /// Two jobs. On a plain page it is where app.css's <b>unitless</b> <c>line-height: 1.5</c> can be seen
    /// to have survived to the computed style, which is the promise SC 1.4.12 Text Spacing (Level AA) rests
    /// on - a unitless value computes to font-size times 1.5 and so grows with a reader's own override,
    /// where <c>line-height: 21px</c> would not. With the overrides injected it is how a test proves the
    /// injection TOOK, which matters more than it sounds: a style tag that silently failed to apply would
    /// leave every assertion afterwards measuring the ordinary page and passing.
    /// <para>
    /// <c>margin-bottom</c> is here for 1.4.12's fourth leg, <c>p { margin-bottom: 2em }</c>, which is the
    /// one of the four that nothing read. It is last in the array so that adding it could not renumber the
    /// four values that were already being indexed.
    /// </para>
    /// </remarks>
    public const string TextMetrics = """
        selector => {
          const el = document.querySelector(selector);
          if (!el) return ["(no element matches " + selector + ")", "", "", "", "", ""];
          const s = getComputedStyle(el);
          const cls = typeof el.className === "string" && el.className.trim().length > 0
            ? "." + el.className.trim().split(/\s+/)[0] : "";
          return [el.tagName.toLowerCase() + cls,
                  s.fontSize, s.lineHeight, s.letterSpacing, s.wordSpacing, s.marginBottom];
        }
        """;


    /// <summary>
    /// The focus ring the browser actually painted on <c>document.activeElement</c>, in a fixed order:
    /// what it is, outline-style, outline-width, outline-color, outline-offset, box-shadow.
    /// </summary>
    /// <remarks>
    /// An array in a documented order rather than an object, for the reason <see cref="ScrollReserve"/>
    /// gives. box-shadow is read but not asserted on: it is the other common way to draw a ring, so a
    /// failure message that printed only the outline would send a reader looking for the wrong thing.
    /// </remarks>
    public const string FocusRing = """
        () => {
          const a = document.activeElement;
          if (!a || a === document.body || a === document.documentElement)
            return ["(nothing is focused)", "", "", "", "", ""];
          const id = a.id ? "#" + a.id : "";
          const cls = typeof a.className === "string" && a.className.trim().length > 0
            ? "." + a.className.trim().split(/\s+/).join(".") : "";
          // The NAME attribute is in the description because a grouped radio carries nothing else: the
          // rating group's ten inputs have no id and no class of their own - their wrapping label is
          // what names them - so without this they all describe as a bare "input" and a walk could not
          // say which group it had reached.
          const nm = a.getAttribute("name") ? "[name=" + a.getAttribute("name") + "]" : "";
          const s = getComputedStyle(a);
          return [a.tagName.toLowerCase() + id + cls + nm,
                  s.outlineStyle, s.outlineWidth, s.outlineColor, s.outlineOffset, s.boxShadow];
        }
        """;


    /// <summary>
    /// An in-prose link's non-color cue and the two colors it sits between, in a fixed order: what it
    /// is, text-decoration-line, the link's own color, the surrounding prose's color.
    /// </summary>
    /// <remarks>
    /// The two colors are read so that a failure message can say what the underline is carrying. The
    /// measured ratio between them is 2.18:1, far below the 3:1 that technique G183 asks for
    /// (SC 1.4.1 Use of Color, Level A, has no numeric threshold of its own) before color alone may
    /// distinguish a link inside running text, and that is the whole reason the
    /// decoration rather than the color is the thing under test.
    /// </remarks>
    public const string InProseLink = """
        selector => {
          const el = document.querySelector(selector);
          if (!el) return ["(no element matches " + selector + ")", "", "", ""];
          const prose = el.parentElement;
          return [el.tagName.toLowerCase() + "[" + (el.textContent || "").trim().slice(0, 32) + "]",
                  getComputedStyle(el).textDecorationLine,
                  getComputedStyle(el).color,
                  prose ? getComputedStyle(prose).color : "(no parent)"];
        }
        """;


    /// <summary>
    /// The control selector, the rendered-and-visible filter, the describe helper and the painted-side
    /// walk that <see cref="BorderedControls"/> and <see cref="DecorationBorderedControls"/> share,
    /// spliced into the body of each.
    /// </summary>
    /// <remarks>
    /// <b>Shared for the same reason <see cref="ClipHelpers"/> is: a bad-list and the T1 floor beneath it
    /// must agree about their own subject set.</b> The two scripts carried copies of all four pieces, so a
    /// change to the selector or to the visibility filter in one and not the other would have left a floor
    /// counting controls the scan beside it no longer looked at - and both halves still answer, so that
    /// drift is invisible from outside.
    /// <para>
    /// <c>Name</c> joins ALL of an element's classes where <see cref="ClipHelpers"/>'s <c>Describe</c>
    /// takes only the first, and that difference is why there are two rather than one. A control is named
    /// by the class a reader of the failure has to go and find in the stylesheets - <c>.try-again</c>,
    /// <c>.visually-hidden-focusable</c> - while a clipping box is one line in an
    /// inventory that can run to dozens.
    /// </para>
    /// </remarks>
    private const string ControlHelpers = """
          const Selector =
            "a[href], button, [role=button], input:not([type=hidden]), select, textarea, summary";
          function Rendered(el) {
            const s = getComputedStyle(el);
            if (s.display === "none" || s.visibility === "hidden") return null;
            const box = el.getBoundingClientRect();
            if (box.width === 0 || box.height === 0) return null;
            return s;
          }
          function Name(el) {
            const id = el.id ? "#" + el.id : "";
            const cls = typeof el.className === "string" && el.className.trim().length > 0
              ? "." + el.className.trim().split(/\s+/).join(".") : "";
            return el.tagName.toLowerCase() + id + cls;
          }
          function PaintedSides(s) {
            const sides = [];
            for (const side of ["Top", "Right", "Bottom", "Left"]) {
              if (s["border" + side + "Style"] === "none") continue;
              if (parseFloat(s["border" + side + "Width"]) === 0) continue;
              sides.push(side);
            }
            return sides;
          }
        """;


    /// <summary>
    /// Every visible control that paints a border at all, with that border's width and resolved color per
    /// side. One string per control, so there is nothing to deserialize.
    /// </summary>
    /// <remarks>
    /// This exists to put a floor under <see cref="DecorationBorderedControls"/>, which returns only the
    /// WRONG ones: an empty bad-list reads identically whether every boundary is correct or no control has
    /// a boundary at all, and the second is the trivially-passing shape rule T1 is about. A control whose
    /// border goes away is a 1.4.11 question in its own right - <c>.try-again</c>
    /// sets <c>background: transparent</c>, so for it the border is the whole control. It takes
    /// its subject set from <see cref="ControlHelpers"/>, which is what keeps this floor and the scan it
    /// floors talking about the same controls.
    /// </remarks>
    public const string BorderedControls = "() => {\n" + ControlHelpers + "\n" + """
          const out = [];
          for (const el of document.querySelectorAll(Selector)) {
            const s = Rendered(el);
            if (!s) continue;
            const sides = PaintedSides(s).map(side =>
              side.toLowerCase() + " " + s["border" + side + "Width"]
              + " " + s["border" + side + "Color"]);
            if (sides.length === 0) continue;
            out.push(Name(el) + ": " + sides.join(", "));
          }
          return out;
        }
        """;


    /// <summary>
    /// The decoration token's own color, the color an unresolved token would fall back to, and every
    /// visible control whose only boundary is drawn in that token - which app.css measures at 1.37:1 and
    /// records as failing SC 1.4.11 Non-text Contrast (Level AA).
    /// </summary>
    /// <remarks>
    /// <b>The color is read off the page rather than retyped here.</b> A hidden probe element is given
    /// <c>color: var(--line)</c> and its computed color is what the comparison uses, so a change to the
    /// token moves this check with it instead of leaving a stale hex in a test. Retyping
    /// <c>rgb(38, 43, 56)</c> would be a second copy of a measurement, which is the thing this file's
    /// header warns about.
    /// <para>
    /// <b>And that probe is why the inherited color comes back too: without it the whole gate FAILS OPEN
    /// on a token rename, which was demonstrated rather than argued.</b> Rename <c>--line</c> to
    /// <c>--edge</c> consistently through the stylesheets - a behavior-preserving refactor - and
    /// <c>color: var(--line)</c> becomes invalid at computed-value time. <c>color</c> is an inherited
    /// property, so the declaration is thrown away and the probe resolves to the color it inherits from
    /// <c>body</c>: the body TEXT color, which no border in this project uses. Every comparison below
    /// then misses, the bad-list comes back empty, and a gate whose whole job is to catch
    /// <c>.try-again</c> dropping to the decoration token reports a clean page. A probe that resolved to
    /// the body text color has told the caller nothing, so the caller is given both values and asserts
    /// they differ.
    /// </para>
    /// <para>
    /// The comparison is against <c>body</c>'s color and not against the string "rgb(0, 0, 0)" or an
    /// empty value, because an unresolved inherited property does not read as a sentinel - it reads as
    /// whatever was inherited, which is a perfectly ordinary color. If the decoration token were ever
    /// retuned to exactly the body text color this guard would cry wolf, and it should: a border drawn
    /// in the body text color is a different 1.4.11 question and this scan could no longer tell the two
    /// apart.
    /// </para>
    /// <para>
    /// The control selector is the one <see cref="Controls"/> uses, so the subject set is the same set
    /// <c>TouchTargetReportTests</c> already puts a floor under. It is the SELECTOR half that the source
    /// scan in <c>StyleContractTests</c> cannot do: <c>.try-again</c>, <c>.clear-filters</c> and
    /// <c>.dismiss</c> are buttons chosen by class, so no text scan for a control's element name
    /// reaches a rule written under one of those, while this reaches every control the page actually
    /// renders.
    /// </para>
    /// </remarks>
    public const string DecorationBorderedControls = "() => {\n" + ControlHelpers + "\n" + """
          const probe = document.createElement("span");
          probe.style.display = "none";
          probe.style.color = "var(--line)";
          document.body.appendChild(probe);
          const decoration = getComputedStyle(probe).color;
          probe.remove();
          const inherited = getComputedStyle(document.body).color;

          const out = [];
          for (const el of document.querySelectorAll(Selector)) {
            const s = Rendered(el);
            if (!s) continue;
            const bad = PaintedSides(s)
              .filter(side => s["border" + side + "Color"] === decoration)
              .map(side => side.toLowerCase());
            if (bad.length === 0) continue;
            out.push(Name(el)
                     + " [" + (el.textContent || "").trim().replace(/\s+/g, " ").slice(0, 24) + "] "
                     + bad.join("+") + " drawn in " + decoration);
          }
          return { decoration: decoration, inherited: inherited, bad: out };
        }
        """;


    /// <summary>
    /// Which orientation the page believes it is in, in a fixed order: the orientation CSS would act on,
    /// the viewport as "WxH", and what <c>screen.orientation</c> claims.
    /// </summary>
    /// <remarks>
    /// <b>The first value comes from <c>matchMedia</c>, and that is a measured decision, not a preference.</b>
    /// <c>screen.orientation.type</c> reports <c>landscape-primary</c> in this harness even at 360x640,
    /// because the real display behind the headless browser never rotates - so a test that trusted it would
    /// compare two viewports it believed were both landscape and pass without ever testing a rotation. The
    /// media query tracks the emulated viewport correctly, and it is also the thing a stylesheet would use
    /// to hide content, which is the mechanism SC 1.3.4 Orientation is about. The third value is carried so
    /// that the disagreement is printed in the log rather than remembered in a comment.
    /// </remarks>
    public const string OrientationFacts = """
        () => {
          const landscape = matchMedia("(orientation: landscape)").matches;
          const portrait = matchMedia("(orientation: portrait)").matches;
          return [
            landscape && !portrait ? "landscape"
              : portrait && !landscape ? "portrait"
              : "(matchMedia says both or neither)",
            window.innerWidth + "x" + window.innerHeight,
            screen.orientation ? screen.orientation.type : "(no screen.orientation)"
          ];
        }
        """;


    /// <summary>How many tiles the grid holds, as a number.</summary>
    /// <remarks>
    /// <see cref="TileCountIs"/> is a PREDICATE taking the expected count, for
    /// <c>WaitForFunctionAsync</c>. Evaluating it with no argument returns false, which deserializes into
    /// an int as zero - a tile count of zero that is really a misuse. This returns the count itself, for
    /// the places that have to compare two counts rather than wait for one.
    /// </remarks>
    public const string TileCount =
        "() => document.querySelectorAll(\"ul.grid[role=list] > li\").length";


    /// <summary>Whether focus is on, or inside, the first element matching a selector.</summary>
    public const string FocusIsInside = """
        selector => {
          const scope = document.querySelector(selector);
          const a = document.activeElement;
          return !!scope && !!a && (scope === a || scope.contains(a));
        }
        """;


    /// <summary>
    /// Whether any element in the document claims <c>role="dialog"</c>, <c>role="alertdialog"</c> or
    /// <c>aria-modal</c> inside a selector's subtree, listed so a failure can name what gained it.
    /// </summary>
    public const string ModalClaimsInside = """
        selector => {
          const scope = document.querySelector(selector);
          if (!scope) return ["(no element matches " + selector + ")"];
          const claims = [];
          const all = [scope].concat(Array.from(scope.querySelectorAll("*")));
          for (const el of all) {
            const role = el.getAttribute("role");
            const modal = el.getAttribute("aria-modal");
            if (role === "dialog" || role === "alertdialog" || modal !== null)
              claims.push(el.tagName.toLowerCase() + (el.id ? "#" + el.id : "")
                          + " [role=" + (role || "none") + " aria-modal=" + (modal || "none") + "]");
          }
          return claims;
        }
        """;


    /// <summary>
    /// Every live region in the document, each as tag#id with the attributes that make it one.
    /// </summary>
    /// <remarks>
    /// Both mechanisms, because markup can use either: an explicit <c>aria-live</c>, and the four roles
    /// that carry an implicit one - <c>status</c> and <c>timer</c> are polite, <c>alert</c> and
    /// <c>marquee</c> assertive. A scan for <c>aria-live</c> alone would miss <c>#status-announcer</c>,
    /// <c>#alert-region</c> and <c>#blazor-error-ui</c>, which is three of this project's four.
    /// </remarks>
    public const string LiveRegions = """
        () => Array.from(document.querySelectorAll(
                "[aria-live], [role=status], [role=alert], [role=log], [role=timer], [role=marquee]"))
               .map(el => el.tagName.toLowerCase() + (el.id ? "#" + el.id : "")
                          + " [" + (el.getAttribute("role") || "no role")
                          + "/" + (el.getAttribute("aria-live") || "no aria-live") + "]")
        """;

    /// <summary>
    /// What the pointer media features say, in a fixed order: <c>(hover: hover)</c>, then
    /// <c>(any-pointer: coarse)</c>.
    /// </summary>
    /// <remarks>
    /// Read from <c>matchMedia</c> and not inferred from the context's own options, for the reason
    /// <see cref="OrientationFacts"/> gives about <c>screen.orientation</c>: a harness flag and the media
    /// feature a stylesheet branches on are two different things, and the controls in this project ask the
    /// second. A touchscreen LAPTOP matches both, and it is the machine the chip's reveal and the heart's
    /// are written for; a phone matches only the second, and under a phone the <c>(hover: hover)</c> block
    /// never applies -- so a test that did not read this would pass with the restore deleted.
    /// </remarks>
    public const string PointerFacts = """
        () => [matchMedia("(hover: hover)").matches, matchMedia("(any-pointer: coarse)").matches]
        """;
}
