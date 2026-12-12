import { styled, type Theme } from '@mui/material/styles';
import {
  ArrowDown,
  ArrowUp,
  Ban,
  Boxes,
  Check,
  ChevronDown,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  ClipboardCheck,
  CircleUserRound,
  CircleX,
  Columns3,
  Copy,
  EllipsisVertical,
  EyeOff,
  FileText,
  Info,
  KeyRound,
  LayoutDashboard,
  ListFilter,
  LogOut,
  Monitor,
  Moon,
  Package,
  Plus,
  RefreshCw,
  Search,
  Settings,
  ShieldCheck,
  Siren,
  Sun,
  Trash2,
  TriangleAlert,
  UserPlus,
  Workflow,
  X,
  type LucideIcon,
  type LucideProps,
} from 'lucide-react';

/**
 * The app's icons: Lucide glyphs behind one module (ADR-022), so no page imports `lucide-react` itself and a glyph can be
 * swapped here once. Each icon takes the props of a Material `SvgIcon` (`fontSize`, `color`, `titleAccess`), because MUI
 * and MUI X hand those to the icons they render (DataGrid slots, Alert, Select), and pages already speak that language.
 *
 * Size follows the surrounding font like `SvgIcon` (1em of a 1.5rem default), so a Button's start icon or an Alert's icon
 * box can resize it with CSS. Without `titleAccess` an icon is decorative and Lucide marks it `aria-hidden`; the control
 * around it carries the name.
 */
export interface AppIconProps extends Omit<LucideProps, 'color' | 'size' | 'ref'> {
  fontSize?: 'small' | 'medium' | 'large' | 'inherit';
  color?: IconColor;
  /** Makes the icon meaningful on its own: announced with this name instead of hidden. */
  titleAccess?: string;
}

type PaletteColor = 'primary' | 'secondary' | 'error' | 'warning' | 'info' | 'success';
type IconColor = 'inherit' | 'action' | 'disabled' | PaletteColor | (string & {});

const fontSizes = { small: '1.25rem', medium: '1.5rem', large: '2.1875rem', inherit: 'inherit' } as const;
const paletteColors: ReadonlySet<string> = new Set(['primary', 'secondary', 'error', 'warning', 'info', 'success']);

/** A palette name becomes the theme's CSS variable (so it follows light and dark); anything else is used as given. */
function cssColor(theme: Theme, color: IconColor | undefined): string | undefined {
  const palette = (theme.vars ?? theme).palette;
  if (color === undefined || color === 'inherit') return undefined;
  if (color === 'action') return palette.action.active;
  if (color === 'disabled') return palette.action.disabled;
  if (paletteColors.has(color)) return palette[color as PaletteColor].main;
  return color;
}

const ownProps = new Set<PropertyKey>(['fontSize', 'color', 'titleAccess', 'theme', 'sx', 'as']);

function appIcon(glyph: LucideIcon, displayName: string) {
  const Styled = styled(glyph, { shouldForwardProp: (prop) => !ownProps.has(prop) })<{
    fontSize?: AppIconProps['fontSize'];
    color?: IconColor;
  }>(({ theme, fontSize = 'medium', color }) => ({
    fontSize: fontSizes[fontSize],
    flexShrink: 0,
    color: cssColor(theme, color),
  }));

  function AppIcon({ titleAccess, ...props }: Readonly<AppIconProps>) {
    return (
      <Styled
        size="1em"
        strokeWidth={1.75}
        {...(titleAccess === undefined ? {} : { role: 'img', 'aria-label': titleAccess })}
        {...props}
      />
    );
  }
  AppIcon.displayName = displayName;
  return AppIcon;
}

// Actions
export const AddIcon = appIcon(Plus, 'AddIcon');
export const CopyIcon = appIcon(Copy, 'CopyIcon');
export const DeleteIcon = appIcon(Trash2, 'DeleteIcon');
export const MoveUpIcon = appIcon(ArrowUp, 'MoveUpIcon');
export const MoveDownIcon = appIcon(ArrowDown, 'MoveDownIcon');
export const RotateKeyIcon = appIcon(RefreshCw, 'RotateKeyIcon');
export const RevokeIcon = appIcon(Ban, 'RevokeIcon');
export const KeyIcon = appIcon(KeyRound, 'KeyIcon');
export const ApproveIcon = appIcon(CircleCheck, 'ApproveIcon');
export const RejectIcon = appIcon(CircleX, 'RejectIcon');
export const StockIcon = appIcon(Package, 'StockIcon');
export const SearchIcon = appIcon(Search, 'SearchIcon');
export const CloseIcon = appIcon(X, 'CloseIcon');
export const CheckIcon = appIcon(Check, 'CheckIcon');
export const FilterIcon = appIcon(ListFilter, 'FilterIcon');
export const MoreIcon = appIcon(EllipsisVertical, 'MoreIcon');
export const HideIcon = appIcon(EyeOff, 'HideIcon');
export const ColumnsIcon = appIcon(Columns3, 'ColumnsIcon');
export const ChevronDownIcon = appIcon(ChevronDown, 'ChevronDownIcon');
export const ChevronRightIcon = appIcon(ChevronRight, 'ChevronRightIcon');

// Status (also the Alert icons, set in the theme)
export const SuccessIcon = appIcon(CircleCheck, 'SuccessIcon');
export const InfoIcon = appIcon(Info, 'InfoIcon');
export const WarningIcon = appIcon(TriangleAlert, 'WarningIcon');
export const ErrorIcon = appIcon(CircleAlert, 'ErrorIcon');

// Places and the account
export const DashboardIcon = appIcon(LayoutDashboard, 'DashboardIcon');
export const RequestsIcon = appIcon(FileText, 'RequestsIcon');
export const ApprovalsIcon = appIcon(ClipboardCheck, 'ApprovalsIcon');
export const FlowsIcon = appIcon(Workflow, 'FlowsIcon');
export const RegistrationsIcon = appIcon(UserPlus, 'RegistrationsIcon');
export const InventoryIcon = appIcon(Boxes, 'InventoryIcon');
export const IncidentsIcon = appIcon(Siren, 'IncidentsIcon');
export const AdminIcon = appIcon(ShieldCheck, 'AdminIcon');
export const AccountIcon = appIcon(CircleUserRound, 'AccountIcon');
export const SettingsIcon = appIcon(Settings, 'SettingsIcon');
export const SignOutIcon = appIcon(LogOut, 'SignOutIcon');

// Colour scheme
export const LightModeIcon = appIcon(Sun, 'LightModeIcon');
export const DarkModeIcon = appIcon(Moon, 'DarkModeIcon');
export const SystemModeIcon = appIcon(Monitor, 'SystemModeIcon');
