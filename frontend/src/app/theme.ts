import { createTheme } from '@mui/material/styles';

/**
 * Material defaults, light and dark following the operating system. In the light scheme the warning colour is darker
 * than Material's (#ed6c02, 3.1:1 on white): warning chips (pending approval, SLA at risk) carry text, which needs
 * 4.5:1 (WCAG 1.4.3). #b45309 is 5.0:1 on white. Found by axe's colour-contrast rule in a real browser (P7-3).
 */
export const theme = createTheme({
  cssVariables: true,
  colorSchemes: {
    light: { palette: { primary: { main: '#1f4e79' }, warning: { main: '#b45309' } } },
    dark: true,
  },
});
