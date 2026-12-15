# What was measured before Bootstrap was deleted

Bootstrap 5.3.3 was vendored at `wwwroot/lib/bootstrap/dist/css/bootstrap.min.css` and linked from
`index.html`. It is gone. The app's own CSS now declares everything the app relied on it
for, and the base section at the top of `wwwroot/css/app.css` is where those declarations
live. This file is the record behind that section's claim to be Bootstrap's own text.

It is committed on purpose. The working notes this was derived from live under
`.superpowers/`, which is gitignored, so on any clone a comment citing them would name a
document that is not there -- worse than citing nothing. `RepositoryFileTests` learned the
same lesson about `docs/` and reached the same conclusion.

## Method

Load the app in Edge (dev server on `:5255`, **Debug**), snapshot `getComputedStyle` over 37
properties plus a bounding rect for every element, set `sheet.disabled = true` on the
Bootstrap stylesheet, snapshot again, diff. Seven routes -- `/`, `/tv`, `/lists`,
`/not-found`, `/editor`, `/tv/24`, `/movies/4951-97` -- each with every `<details>` forced
open. No tree change between snapshots, so the comparison is exact and repeatable.

The script is `bootstrap-toggle-diff.js` beside this file.

**Two runs at two viewports, which together cover more than either alone.** The BEFORE run in
the next section was at **768px**: its fluid heading figures (items 5 and 13) each solve to a
768px viewport, which is how the width is known at all, since nothing recorded it directly.
The AFTER run that returned the zero was at **1280x900**. Those two figures are not equally
checkable and should not be read as if they were: 768px is derivable from the measurements in
this document, while 1280x900 was recorded only in the run's working notes, which are not
committed, so from here it is a reported figure and nothing in the repository can confirm it.
Taking it as reported, and keeping the two runs' purposes apart, because they are not
interchangeable: the before run computed BOOTSTRAP'S `calc()` values at 768px, against a tree
where nothing had replaced them. The after run computed the COPY'S fixed
`2.5rem`/`2rem`/`1.5rem` values at 1280px, against Bootstrap. **So the copy's `calc()` branch -
what this file now serves below 1200px - was never compared with Bootstrap's at any width.**
It rests on the verbatim copy and on the exact-token pin in `StyleContractTests`, which pins
both branches of all three sizes. The legend figure is also the loosest of the three: 22.7px
is rounded, and brackets roughly 750-783px rather than fixing 768px the way the h1 and h2
figures do.

**Debug, not Release.** A Release publish cannot contain `/editor` at all:
`MovieLibrary.Web.csproj:17-22` puts the Editor project reference behind
`Condition="'$(Configuration)' == 'Debug'"`. Measuring only on Release would report the
editor clean while measuring none of it, and `/editor` matched 26 Bootstrap selectors. The
Release publish is for the axe gate, which answers a different question.

**Read the element count before believing a zero.** A stale dev server that 404s on its
`_framework` hash never boots the app, so the script walks the boot shell alone and returns
a clean zero over roughly 259 elements -- indistinguishable from a real pass. That happened
during this work. Expect about 3140 elements over the seven routes. The script now throws
rather than return a zero it cannot stand behind.

## Before: what broke when Bootstrap stopped applying

**3140 elements compared, 543 property-diff groups, 111 selectors whose rect moved.**

The failure worth the most care was not a layout one. With Bootstrap disabled and nothing
replacing it:

| element | with Bootstrap | without |
|---|---|---|
| `a.skip-link.visually-hidden-focusable` | `1x1`, `position: absolute`, `clip: rect(0,0,0,0)` | `737x22`, `position: static`, `clip: auto` |
| `span.visually-hidden` | `1px` wide | `102px`, `display: inline` |
| `h2.visually-hidden` | `1px` | `240px`, `font-weight: 700` |
| `legend.visually-hidden` | `1px` | `146px` |

Every screen-reader-only label becomes visible text and the skip link becomes a permanent
line across the top of every page. Nothing errors, and **axe passes it** -- a shown element
is a valid element. No scanner would have caught this.

## The reliance classes the base section answers

1. `box-sizing: border-box` on `*`.
2. `body { margin: 0 }` -- otherwise an 8px margin on four sides.
3. `body { line-height: 1.5 }` -- `24px -> normal`, inherited by nearly everything, and the
   single largest source of the 111 rect moves.
4. `-webkit-text-size-adjust: 100%` on body.
5. `h1`/`h2` margins, `font-weight: 500`, `line-height: 1.2` and the fluid `font-size`.
   Measured h1 `33.52px/500 -> 32px/700`, h2 `28.112px/500 -> 24px/700`.
6. `p { margin-top: 0; margin-bottom: 1rem }` -- measured `margin-top: 0 -> 16px`.
7. `img`, `svg { vertical-align: middle }`.
8. `label { display: inline-block }` -- measured `inline-block -> inline`.
9. `button`, `input`, `optgroup`, `select`, `textarea` (Bootstrap's own selector list):
   `font-family: inherit` (measured falling to Arial) and `font-size: inherit` (16px to
   13.3333px). Every control in the app.
10. `button { cursor: pointer }` and `appearance: button`.
11. `[type=search] { appearance: textfield; outline-offset: -2px }` -- measured
    `outline-offset: -1.6px -> 0px` on the facet search input.
12. `fieldset { min-width: 0; padding: 0; margin: 0; border: 0 }` -- `min-width: 0 -> auto`.
13. `legend` padding, the fluid font-size (`22.7px -> 16px`), `float: left`, `width: 100%`,
    `margin-bottom: .5rem`, and `legend + * { clear: left }`.
14. `summary { display: list-item; cursor: pointer }` -- the disclosure marker.
15. `dl`, `dt`, `dd` on both detail routes.
16. `.badge` line-height, text-align, white-space and vertical-align -- measured
    `center -> start` and `nowrap -> normal`. These moved into `PosterTile.razor.css`.
17. `:root { scroll-behavior: smooth }` under `prefers-reduced-motion: no-preference` --
    measured on `html` as `smooth -> auto`.

`[hidden] { display: none !important }` is in the base section but is not one of the reliance
classes. Deleting it from the live stylesheet measured zero difference, because
`ListChoices.razor.css` re-asserts `display: none` on the one element in `src/` that takes the
attribute. `app.css` files it under rules kept for parity, and keeps it so that an element that
takes the attribute later is not left to the browser's own rule, which any author `display`
value outranks.

`a { text-decoration: underline }` produced no diff on any element, because `app.css`
already declared it. It is not in the base section for that reason.

## Pseudo-element rules, closed by enumeration

A per-element `getComputedStyle(el)` probe cannot see pseudo-element rules, and that blind
spot cost a real miss: `::file-selector-button` moved the `/lists` file input 2.6px, found
by eye rather than by the instrument. The rest were enumerated instead of measured.

No total is given for how many pseudo-element rules Bootstrap 5.3.3 holds. An earlier draft of
this file said 76, which no way of counting reproduced: rule blocks whose selector list
contains `::` come to different totals depending on how selector lists and `@media` nesting
are read, and none of them was 76. The argument does not depend on a total. Seven have a base
selector matching anything
here, all resolving to `*`. Three of those need `type=number`, `type=date` or `type=color`
inputs, and the app's only input types across all seven routes are search, checkbox, radio,
text and file. Two are the file-button rules now in the base section. One is the `*`
box-sizing rule. The last, `::-webkit-search-decoration`, measured no difference against a
live search input in Edge, which is a known and accepted no-op.

## After: what the deletion changed

**0 property diffs and 0 rect moves**, measured with the base section in place and Bootstrap
toggled off, over 3037 and then 3140 elements on separate runs. The two runs disagree by 103
elements and the record cannot say why: the walker that produced 3037 was not kept, and the
7-route counts that sum to 3140 were recorded only on the later run -- so that sum is not a
third witness, it is the same run counted a second way. Two independent runs give 3140: the
baseline and the pre-deletion run. 3037 is the outlier against those two, and the zero it
carried is superseded by the 3140-element run rather than resting on it. A control, deleting
only the `body` rule from the CSSOM, gave 824 property diffs and 149 rect moves.

**What shows the zero is a live comparison and not a dead one is the 543 property-diff groups
and 111 rect-moved selectors recorded above**, from removing all of Bootstrap with nothing
replacing it. Those came from this script, but reproducing them is not a matter of running it
here: at the branch tip it throws, because there is no Bootstrap sheet left to disable. It
needs a checkout at `94023a7`, the last commit with Bootstrap present and nothing replacing it
(`6e898da`, its child, opened the base section). Take the script from the tip when you do: it
was added in `0d6bcfd` and does not exist at that checkout. Earlier commits than `94023a7`
would also predate the base section but differ in app code and data, so they are not
equivalent. The grounds are better than the control's, but they are conditional.

The 824/149 control is reported here for completeness and bounds nothing. A strictly smaller
change should not produce more than 543, and the record cannot say why it did. The two figures
may not even be in the same unit: the committed script reports groups, one per property per
tag-and-first-two-classes key, and keeps no raw count, so 824 and 149 cannot be regenerated
from it and there is no way to tell from here what they counted. A unit mismatch is the
likeliest explanation and it is untested. Do not read the control as a size to compare
against, and do not rest the zero on it.

After the file itself was deleted, a snapshot compared against the pre-deletion snapshot gave
0 diffs over 3133 elements -- seven fewer than 3140, being the removed `<link>`, one per route.

## Reboot rules that match a rendered element and are not copied

The base section copies a rule when Bootstrap's rule matched an element the app renders. Three
rules that do match were left out on purpose, each because leaving it out changes nothing the app
renders. The first rests on one element the probe never rendered, so it was read from the
stylesheets and not measured:

- `dl, ol, ul { margin-top: 0; margin-bottom: 1rem }`. The app renders eight `<ul>` and four
  `<dl>`. Eleven of the twelve set their own margin (the four `dl.facts` share one rule with
  `margin: 0`). The twelfth is `.hidden-records ul` in `RecordEditor.razor.css`, which sets no
  margin and so takes the browser's `margin-block: 1em`. Its top margin collapses with the
  copied `p` bottom margin of 16px above it, and `1em` is `1rem` there, so the gap is 16px
  with Bootstrap or without it, and the bottom margin is 16px either way.
- `select { word-wrap: normal }`. It only matters where a `select` inherits a non-`normal`
  `overflow-wrap`, and no ancestor of any `<select>` in the app sets one.
- `select:disabled { opacity: 1 }`. No `<select>` in the app is ever disabled.

The margin reasoning is by reading the stylesheets, not by measurement. If a later list leaves
its margin to the browser, or a select is disabled, copy the rule then.

## What none of this covers

- Hover, active, focus and disabled states. The probe reads one state per route plus every
  disclosure forced open.
- The boot and boot-failure shells.
- Any width but 768px and 1280px, and -- more precisely -- the COPY below 1200px at any width
  at all. The before run exercised the `calc()` branch, but it was measuring Bootstrap's own
  values with nothing replacing them; every run with the base section in place was at 1280px,
  where the fixed sizes apply. So the copy's narrow-width `calc()` branch has never been
  compared with Bootstrap's, and the `StyleContractTests` theory's exact-token pin on both
  branches is the whole of what guards it. The post-deletion 3133-element run's width was not
  recorded, so even "two widths" is as much as this record can say.
- Conditionally rendered content. The probe saw what each route rendered on the run and no
  more. The one element that depends on a reboot rule the base section does not copy sits
  behind `@if (Local && state is { HiddenRecords.Count: > 0 })` in the Debug-only editor, which
  the run never rendered. See the section above.
- Edge only. Firefox and Safari UA defaults that the reboot normalised were never measured,
  including `::-moz-focus-inner`.
- Forced colors and print.
