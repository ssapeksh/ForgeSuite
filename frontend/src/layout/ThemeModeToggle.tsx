import { IconButton, ListItemIcon, ListItemText, Menu, MenuItem, Tooltip } from '@mui/material';
import { useColorScheme } from '@mui/material/styles';
import { useState, type ComponentType } from 'react';
import { CheckIcon, DarkModeIcon, LightModeIcon, SystemModeIcon, type AppIconProps } from './icons';

type Mode = 'light' | 'dark' | 'system';

interface ModeOption {
  mode: Mode;
  label: string;
  Icon: ComponentType<AppIconProps>;
}

const matchSystem: ModeOption = { mode: 'system', label: 'Match system', Icon: SystemModeIcon };
const modes: readonly ModeOption[] = [
  { mode: 'light', label: 'Light', Icon: LightModeIcon },
  { mode: 'dark', label: 'Dark', Icon: DarkModeIcon },
  matchSystem,
];

/**
 * Light, Dark or Match system (ADR-022). MUI keeps the choice in this browser's localStorage and sets the scheme on
 * <html>; public/color-scheme-init.js applies it before the next first paint. The button shows the current choice; the
 * menu is a group of radio items, so a screen reader hears which one is on.
 */
export function ThemeModeToggle() {
  const { mode, setMode } = useColorScheme();
  const [anchor, setAnchor] = useState<HTMLElement | null>(null);
  // Undefined only before MUI has read storage; treat it as the default.
  const current = modes.find((m) => m.mode === mode) ?? matchSystem;

  return (
    <>
      <Tooltip title="Theme">
        <IconButton
          color="inherit"
          aria-label={`Theme: ${current.label}`}
          aria-controls={anchor ? 'theme-menu' : undefined}
          aria-haspopup="true"
          aria-expanded={anchor ? 'true' : undefined}
          onClick={(event) => {
            setAnchor(event.currentTarget);
          }}
          sx={{ mr: 1 }}
        >
          <current.Icon />
        </IconButton>
      </Tooltip>
      <Menu
        id="theme-menu"
        anchorEl={anchor}
        open={anchor !== null}
        onClose={() => {
          setAnchor(null);
        }}
      >
        {modes.map(({ mode: option, label, Icon }) => (
          <MenuItem
            key={option}
            role="menuitemradio"
            aria-checked={option === current.mode}
            selected={option === current.mode}
            onClick={() => {
              setMode(option);
              setAnchor(null);
            }}
          >
            <ListItemIcon>
              <Icon fontSize="small" />
            </ListItemIcon>
            <ListItemText>{label}</ListItemText>
            {option === current.mode && <CheckIcon fontSize="small" style={{ marginLeft: 16 }} />}
          </MenuItem>
        ))}
      </Menu>
    </>
  );
}
