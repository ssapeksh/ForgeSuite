import { createTheme } from '@mui/material/styles';

/** Material defaults, light and dark following the operating system. */
export const theme = createTheme({
  cssVariables: true,
  colorSchemes: { light: true, dark: true },
  palette: { primary: { main: '#1f4e79' } },
});
