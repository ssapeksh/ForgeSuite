import AccountCircle from '@mui/icons-material/AccountCircle';
import {
  Alert,
  AppBar,
  Box,
  Button,
  Container,
  Divider,
  IconButton,
  Link,
  ListItemText,
  Menu,
  MenuItem,
  Toolbar,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { useAuth } from 'react-oidc-context';
import { Outlet, Link as RouterLink } from 'react-router';
import { paths } from '../auth/accountRouting';
import { accountConsoleUrl } from '../auth/oidc';
import { useSignOut } from '../auth/useSignOut';

/** The frame around every page: skip link, top bar (sign in / register, or the user menu), and the page itself. */
export function AppShell() {
  const auth = useAuth();

  return (
    <>
      <Link
        href="#main"
        sx={{
          position: 'absolute',
          left: 8,
          top: -48,
          zIndex: (theme) => theme.zIndex.tooltip,
          p: 1,
          bgcolor: 'background.paper',
          '&:focus': { top: 8 },
        }}
      >
        Skip to content
      </Link>
      <AppBar position="static" color="primary" enableColorOnDark>
        <Toolbar>
          <Typography
            variant="h6"
            component={RouterLink}
            to={auth.isAuthenticated ? paths.dashboard : paths.home}
            sx={{ color: 'inherit', textDecoration: 'none', flexGrow: 1 }}
          >
            ForgeSuite
          </Typography>
          {auth.isAuthenticated ? <UserMenu /> : <SignedOutActions />}
        </Toolbar>
      </AppBar>
      <Container component="main" id="main" tabIndex={-1} maxWidth="lg" sx={{ py: 4, outline: 'none' }}>
        {auth.error && (
          <Alert severity="error" sx={{ mb: 3 }}>
            Sign-in didn&apos;t work: {auth.error.message}. Check that Keycloak is running, then try again.
          </Alert>
        )}
        <Outlet />
      </Container>
    </>
  );
}

function SignedOutActions() {
  const auth = useAuth();
  if (auth.isLoading) return null;
  return (
    <Box sx={{ display: 'flex', gap: 1 }}>
      <Button color="inherit" onClick={() => void auth.signinRedirect()}>
        Sign in
      </Button>
      <Button color="inherit" variant="outlined" onClick={() => void auth.signinRedirect({ prompt: 'create' })}>
        Register
      </Button>
    </Box>
  );
}

function UserMenu() {
  const auth = useAuth();
  const signOut = useSignOut();
  const [anchor, setAnchor] = useState<HTMLElement | null>(null);
  const profile = auth.user?.profile;
  const name = profile?.name ?? profile?.preferred_username ?? 'Account';

  return (
    <>
      <IconButton
        color="inherit"
        aria-label={`Account menu for ${name}`}
        aria-controls={anchor ? 'user-menu' : undefined}
        aria-haspopup="true"
        aria-expanded={anchor ? 'true' : undefined}
        onClick={(event) => {
          setAnchor(event.currentTarget);
        }}
      >
        <AccountCircle />
      </IconButton>
      <Menu
        id="user-menu"
        anchorEl={anchor}
        open={anchor !== null}
        onClose={() => {
          setAnchor(null);
        }}
      >
        <MenuItem disabled>
          <ListItemText primary={name} secondary={profile?.email} />
        </MenuItem>
        <Divider />
        <MenuItem component="a" href={accountConsoleUrl} target="_blank" rel="noopener noreferrer">
          Account settings
        </MenuItem>
        <MenuItem onClick={signOut}>Sign out</MenuItem>
      </Menu>
    </>
  );
}
