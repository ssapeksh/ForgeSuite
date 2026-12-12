# ADR-022: UI iconography and theming

- **Status:** Accepted (iconography, UI-1); theming is added in UI-2
- **Date:** 2026-12-12
- **Context slice:** UI enhancement · UI-1 (`feature/ui-lucide-icons`), at the user's request "use Lucide icons, proper Dark and Light themes, a welcome screen for every login, and a sign that a slow transaction is in progress"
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
