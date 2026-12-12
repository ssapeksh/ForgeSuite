# ADR-022: UI iconography and theming

- **Status:** Accepted (iconography: UI-1; theming: UI-2)
- **Date:** 2026-12-12
- **Context slices:** UI enhancement · UI-1 (`feature/ui-lucide-icons`) and UI-2 (`feature/ui-theme-modes`), at the user's request "use Lucide icons, proper Dark and Light themes, a welcome screen for every login, and a sign that a slow transaction is in progress"
- **Relates to:** [ADR-020](ADR-020-gateway-one-origin-security-headers.md) (CSP), [ADR-021](ADR-021-end-to-end-tests.md) (axe in a real browser)

## Context

The web app used Material icons from `@mui/icons-material`:
- 14 distinct icons, in 13 feature files and the app shell;
- each page picked its own icon and size;
- MUI and MUI X also draw their own Material icons (alert icons, grid sort and menu icons, tree arrows, select arrows, the chip delete icon).

The user asked for Lucide icons across the app, and chose to replace Material icons completely rather than mix the two styles.

## Decision

1. **`lucide-react`**, pinned exactly (1.79.0, ISC licence), chosen as a release at least two weeks old. `@mui/icons-material` is removed.
2. **One module:** `frontend/src/layout/icons.tsx` is the only file that imports `lucide-react`. Pages import app-named icons from it:
   - action names such as `AddIcon`, `RotateKeyIcon` and `ApproveIcon`;
   - place names such as `RequestsIcon` and `InventoryIcon`.

   Changing a glyph, a stroke width or a size is a one-file change.
3. **Material-compatible props:** each icon takes `fontSize` (`small`/`medium`/`large`/`inherit`), `color` (`action`, a palette name, or any CSS colour) and `titleAccess`, like `SvgIcon`. The reasons:
   - MUI X passes exactly those props to icon slots;
   - the pages' existing usage (`color="success"`, `fontSize="small"`) carries over unchanged.

   Size is `1em` of a `1.5rem` default, so containers (Button start icons, the Alert icon box) can resize icons with CSS, as they do for `SvgIcon`. Palette colours resolve to the theme's CSS variables, so they follow the colour scheme.
4. **Decorative by default:** without `titleAccess`, Lucide renders `aria-hidden="true"`, and the control around the icon carries the name (`aria-label`, a visible label, or a tooltip with a label). With `titleAccess`, the icon gets `role="img"` and that name.
5. **MUI's own icons are swapped in the theme** (`app/theme.tsx`, `components.*.defaultProps`), not per page:
   - Alert `iconMapping`;
   - DataGrid icon `slots` (sort, column menu, filter, columns, quick filter, boolean cells);
   - TreeItem expand/collapse;
   - Select `IconComponent`;
   - Chip `deleteIcon`.

   MUI merges `slots` from the theme with each instance's own.

## Consequences

- One visual style: stroke icons at a consistent weight (1.75). New icons appear in the top-bar menus, the user menu, dashboard tiles and the Home page's module cards. They are all decorative, so no accessible name changed and no test needed updating.
- Not swapped: icons MUI draws from inside components that neither the theme nor MUI X slots reach, mainly the table-pagination arrows and the checkbox/radio glyphs. The app uses no checkboxes or radios yet; the pagination arrows remain Material.
- Bundle: Lucide is tree-shaken per icon, so only the roughly 40 icons in `icons.tsx` ship.

## Alternatives considered

- **Keep Material icons and add Lucide only in new UI:** rejected by the user, because it mixes two icon styles.
- **Wrap each Lucide path in MUI `SvgIcon`:** this reuses MUI's sizing, but it fights Lucide's stroke-based drawing (SvgIcon fills paths) and needs a wrapper per glyph.
- **Import `lucide-react` directly in each page:** the simplest option, but every page would choose sizes and strokes itself, and a later swap would touch every file.

---

# Part 2 · Theming (UI-2)

## Context

The theme already defined a light and a dark scheme, with the selector at its default (`media`):
- the app followed the operating system, and nobody could choose;
- the dark scheme was Material's untouched default, and no test had ever checked its contrast;
- in dark mode the top bar stayed a saturated primary block (`enableColorOnDark`), which became light blue in the dark palette.

The user chose a **Light / Dark / Match system** toggle, saved in the browser (no backend change), following the OS until a choice is made.

## Decision

1. **The scheme is an attribute on `<html>`**: `cssVariables.colorSchemeSelector = 'data-mui-color-scheme'`, giving `[data-mui-color-scheme="dark"]` selectors. The `media` selector can't be overridden by a person's choice. An attribute, rather than a class, is easy to read in DevTools and to target in tests.
2. **MUI's own mode store:**
   - `useColorScheme()` gives `mode` / `setMode`;
   - the choice lives in `localStorage['mui-mode']` (`light`, `dark` or `system`), per browser;
   - with `system`, MUI listens to `prefers-color-scheme` and switches live.
3. **No flash before React: an external script, not an inline one.**
   - MUI's `<InitColorSchemeScript>` is inline, and the gateway CSP is `script-src 'self'` (ADR-020).
   - Instead, `public/color-scheme-init.js` (about 15 lines, the same logic) is loaded synchronously in `index.html`'s `<head>`, before the app bundle. It is copied as-is by Vite, served under `no-cache` by nginx, and allowed by `'self'`. The CSP is unchanged.
   - Its two names (attribute and storage key) are exported from `app/theme.tsx`, and a unit test checks that the script uses the same ones.
4. **Toggle:** `layout/ThemeModeToggle.tsx`, an icon button in the top bar for everyone (signed in or not).
   - Its name is "Theme: Dark" (and so on), with a tooltip.
   - It opens a menu of three `menuitemradio` items with `aria-checked`, opening on the current choice.
5. **Palette, with contrast measured** (WCAG 1.4.3):

   | Scheme | Colour | Value | Contrast |
   |---|---|---|---|
   | Light | primary | `#1f4e79` | unchanged |
   | Light | warning | `#b45309` | 5.0:1 on white (ISSUE-108) |
   | Light | background | `#f6f8fb` | white paper |
   | Dark | primary | `#8ab4e8` (the brand blue, lightened) | 8.0:1 on paper |
   | Dark | error | `#f77066` | 6.1:1; Material's `#f44336` is only 4.65:1 on paper |
   | Dark | background / paper | `#0f141a` / `#161c24` | divider at 10 % white |

6. **Dark top bar:** a paper-coloured bar with a hairline border (`MuiAppBar` style override under `applyStyles('dark')`; `enableColorOnDark` removed).
7. **Light polish for both schemes:** `shape.borderRadius` 10, and buttons in sentence case (`textTransform: none`, weight 600).
8. **Tests:**
   - unit: toggle, keyboard, saved choice, and the init script run in jsdom (saved choice wins, follows the system, blocked storage);
   - end to end: every accessibility page runs in **both** schemes (`emulateMedia`), so a real browser checks dark contrast too.

## Consequences

- One click to change the scheme; it survives reloads in that browser. It doesn't follow the person to another device, which would need a profile column and an API (not chosen).
- Dark mode is now contrast-checked in a real browser, and the e2e accessibility suite doubles (9 → 18 tests).
- Button labels are no longer upper case. Accessible names never depended on `text-transform`, so locators are unaffected.

## Alternatives considered (theming)

- **Save on the user profile (server):** follows the person across devices, but needs a migration, an endpoint and tests; the user chose per browser.
- **An inline init script with a CSP nonce:** needs per-response nonces from nginx/the gateway for a static SPA. A `'sha256-…'` hash would have to change with every edit of the script. The external file needs neither.
- **No init script:** the page would paint light, then flip to dark once React mounts, a visible flash on every load for dark users.
- **The `class` selector (`.dark`):** works equally well; the data attribute was chosen to match MUI's own default attribute name and to keep the class list free.
