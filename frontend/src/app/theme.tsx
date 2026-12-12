import { createTheme } from '@mui/material/styles';
import type {} from '@mui/x-data-grid/themeAugmentation';
import type {} from '@mui/x-tree-view/themeAugmentation';
import {
  AddIcon,
  CheckIcon,
  ChevronDownIcon,
  ChevronRightIcon,
  CloseIcon,
  ColumnsIcon,
  DeleteIcon,
  ErrorIcon,
  FilterIcon,
  HideIcon,
  InfoIcon,
  MoreIcon,
  MoveDownIcon,
  MoveUpIcon,
  RejectIcon,
  SearchIcon,
  SuccessIcon,
  WarningIcon,
} from '../layout/icons';

/**
 * The attribute on `<html>` that carries the active scheme (`light` / `dark`), and where MUI keeps the person's choice
 * (`light`, `dark` or `system`). `public/color-scheme-init.js` sets the attribute before React loads, so it must use the
 * same two names (a test checks).
 */
export const colorSchemeAttribute = 'data-mui-color-scheme';
export const modeStorageKey = 'mui-mode';

/**
 * Light and dark schemes, chosen by the person (Light / Dark / Match system, `ThemeModeToggle`) and following the
 * operating system until they choose (ADR-022).
 *
 * Contrast (WCAG 1.4.3, 4.5:1 for text):
 * - Light: the warning colour is darker than Material's (#ed6c02, 3.1:1 on white), because warning chips carry text.
 *   #b45309 is 5.0:1 on white. Found by axe's colour-contrast rule in a real browser (P7-3).
 * - Dark: the brand blue lightened to #8ab4e8 (8.0:1 on paper); Material's dark error red (#f44336, 4.65:1 on paper)
 *   is too close to the line, so #f77066 (6.1:1). Surfaces are a cool near-black rather than Material's neutral #121212.
 *
 * The icons MUI and MUI X draw themselves (alerts, grid headers and menus, tree arrows, select arrows, chip delete) are
 * swapped for the app's Lucide set here, once, so every page matches the icons it uses itself (ADR-022).
 */
export const theme = createTheme({
  cssVariables: { colorSchemeSelector: colorSchemeAttribute },
  colorSchemes: {
    light: {
      palette: {
        primary: { main: '#1f4e79' },
        warning: { main: '#b45309' },
        background: { default: '#f6f8fb', paper: '#ffffff' },
      },
    },
    dark: {
      palette: {
        primary: { main: '#8ab4e8' },
        error: { main: '#f77066' },
        background: { default: '#0f141a', paper: '#161c24' },
        divider: 'rgba(255, 255, 255, 0.10)',
      },
    },
  },
  shape: { borderRadius: 10 },
  typography: { button: { textTransform: 'none', fontWeight: 600 } },
  components: {
    // Dark: a surface-coloured bar with a hairline, not a saturated primary block.
    MuiAppBar: {
      styleOverrides: {
        root: ({ theme }) =>
          theme.applyStyles('dark', {
            backgroundColor: theme.vars.palette.background.paper,
            color: theme.vars.palette.text.primary,
            backgroundImage: 'none',
            borderBottom: `1px solid ${theme.vars.palette.divider}`,
          }),
      },
    },
    MuiAlert: {
      defaultProps: {
        iconMapping: {
          success: <SuccessIcon fontSize="inherit" />,
          info: <InfoIcon fontSize="inherit" />,
          warning: <WarningIcon fontSize="inherit" />,
          error: <ErrorIcon fontSize="inherit" />,
        },
      },
    },
    MuiSelect: { defaultProps: { IconComponent: ChevronDownIcon } },
    MuiChip: { defaultProps: { deleteIcon: <RejectIcon /> } },
    MuiTreeItem: { defaultProps: { slots: { expandIcon: ChevronRightIcon, collapseIcon: ChevronDownIcon } } },
    MuiDataGrid: {
      defaultProps: {
        slots: {
          columnSortedAscendingIcon: MoveUpIcon,
          columnSortedDescendingIcon: MoveDownIcon,
          columnMenuIcon: MoreIcon,
          moreActionsIcon: MoreIcon,
          openFilterButtonIcon: FilterIcon,
          columnFilteredIcon: FilterIcon,
          columnSelectorIcon: ColumnsIcon,
          columnMenuSortAscendingIcon: MoveUpIcon,
          columnMenuSortDescendingIcon: MoveDownIcon,
          columnMenuFilterIcon: FilterIcon,
          columnMenuHideIcon: HideIcon,
          columnMenuManageColumnsIcon: ColumnsIcon,
          columnMenuClearIcon: CloseIcon,
          filterPanelAddIcon: AddIcon,
          filterPanelDeleteIcon: CloseIcon,
          filterPanelRemoveAllIcon: DeleteIcon,
          quickFilterIcon: SearchIcon,
          quickFilterClearIcon: CloseIcon,
          booleanCellTrueIcon: CheckIcon,
          booleanCellFalseIcon: CloseIcon,
          menuItemCheckIcon: CheckIcon,
        },
      },
    },
  },
});
