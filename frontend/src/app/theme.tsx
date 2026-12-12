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
 * Material defaults, light and dark following the operating system. In the light scheme the warning colour is darker
 * than Material's (#ed6c02, 3.1:1 on white): warning chips (pending approval, SLA at risk) carry text, which needs
 * 4.5:1 (WCAG 1.4.3). #b45309 is 5.0:1 on white. Found by axe's colour-contrast rule in a real browser (P7-3).
 *
 * The icons MUI and MUI X draw themselves (alerts, grid headers and menus, tree arrows, select arrows, chip delete) are
 * swapped for the app's Lucide set here, once, so every page matches the icons it uses itself (ADR-022).
 */
export const theme = createTheme({
  cssVariables: true,
  colorSchemes: {
    light: { palette: { primary: { main: '#1f4e79' }, warning: { main: '#b45309' } } },
    dark: true,
  },
  components: {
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
