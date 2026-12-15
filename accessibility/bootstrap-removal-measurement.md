# What was measured before Bootstrap was deleted

Bootstrap 5.3.3 was vendored at `wwwroot/lib/bootstrap/bootstrap.min.css` and linked from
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
9. `button`, `input`, `select`, `option`: `font-family: inherit` (measured falling to Arial)
   and `font-size: inherit` (16px to 13.3333px). Every control in the app.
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
17. `[hidden] { display: none !important }`.
18. `:root { scroll-behavior: smooth }` under `prefers-reduced-motion: no-preference` --
    measured on `html` as `smooth -> auto`.

`a { text-decoration: underline }` produced no diff on any element, because `app.css`
already declared it. It is not in the base section for that reason.

## Pseudo-element rules, closed by enumeration

A per-element `getComputedStyle(el)` probe cannot see pseudo-element rules, and that blind
spot cost a real miss: `::file-selector-button` moved the `/lists` file input 2.6px, found
by eye rather than by the instrument. The rest were enumerated instead of measured.

Bootstrap 5.3.3 holds 76 pseudo-element rules. Seven have a base selector matching anything
here, all resolving to `*`. Three of those need `type=number`, `type=date` or `type=color`
inputs, and the app's only input types across all seven routes are search, checkbox, radio,
text and file. Two are the file-button rules now in the base section. One is the `*`
box-sizing rule. The last, `::-webkit-search-decoration`, measured no difference against a
live search input in Edge, which is a known and accepted no-op.

## After: what the deletion changed

**0 property diffs and 0 rect moves**, measured with the base section in place and Bootstrap
toggled off, over 3037 and then 3140 elements on separate runs. Deleting only the `body` rule
from the CSSOM as a control gave 824 property diffs and 149 rect moves, which is how we know
the zero is a real comparison and not a dead one.

After the file itself was deleted, a snapshot compared against the pre-deletion snapshot gave
0 diffs over 3133 elements -- seven fewer than 3140, being the removed `<link>`, one per route.

## What none of this covers

- Hover, active, focus and disabled states. The probe reads one state per route plus every
  disclosure forced open.
- The boot and boot-failure shells.
- Widths below 1200px, so only the `min-width: 1200px` branch of the `h1`, `h2` and `legend`
  sizes was ever computed. The `calc()` branches rest on the verbatim copy and a string test
  in `StyleContractTests`.
- Edge only. Firefox and Safari UA defaults that the reboot normalised were never measured,
  including `::-moz-focus-inner`.
- Forced colors and print.
