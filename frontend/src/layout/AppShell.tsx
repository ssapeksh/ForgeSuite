import {
  Alert,
  AppBar,
  Badge,
  Box,
  Button,
  Container,
  Divider,
  IconButton,
  Link,
  ListItemIcon,
  ListItemText,
  Menu,
  MenuItem,
  Toolbar,
  Typography,
} from '@mui/material';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { useAuth } from 'react-oidc-context';
import { Outlet, Link as RouterLink, useLocation, useMatches } from 'react-router';
import { paths } from '../auth/accountRouting';
import { hasAnyRole, hasRole, incidentSupport, inventoryHistoryReaders, Roles } from '../auth/roles';
import { useMe } from '../auth/useMe';
import { useRegistrations } from '../features/admin/registrations/queries';
import { accountConsoleUrl } from '../auth/oidc';
import { useSignOut } from '../auth/useSignOut';
import { documentTitle, PageTitleContext, type RouteHandle } from './pageTitle';
import {
  AccountIcon,
  AdminIcon,
  ChevronDownIcon,
  IncidentsIcon,
  InventoryIcon,
  RequestsIcon,
  SettingsIcon,
  SignOutIcon,
} from './icons';
import { ThemeModeToggle } from './ThemeModeToggle';

/**
 * The frame around every page: skip link, top bar (sign in / register, or the user menu), and the page itself. It also
 * names each page (P6-6, WCAG 2.4.2) and moves focus to it after navigation, so a screen reader announces the new page.
 */
export function AppShell() {
  const auth = useAuth();
  const main = useRef<HTMLElement>(null);
  const location = useLocation();
  const matches = useMatches();
  const [pageTitle, setPageTitle] = useState<string | null>(null);

  // The deepest route with a title names the page, unless the page itself says more (usePageTitle).
  const routeTitle = [...matches]
    .reverse()
    .map((m) => (m.handle as RouteHandle | undefined)?.title)
    .find((t) => t !== undefined);
  const title = pageTitle ?? routeTitle;
  useEffect(() => {
    document.title = documentTitle(title);
  }, [title]);

  // After a change of page (the path), focus the page: the first load keeps the browser's own focus, and tabs or
  // filters (the search part) don't move focus away from the control that changed them.
  const firstPath = useRef(true);
  useEffect(() => {
    if (firstPath.current) {
      firstPath.current = false;
      return;
    }
    main.current?.focus();
  }, [location.pathname]);

  return (
    <>
      <Link
        href="#main"
        onClick={(event) => {
          // Browsers differ on moving focus to a #fragment target; do it ourselves (and keep the address unchanged).
          event.preventDefault();
          main.current?.focus();
        }}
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
      <AppBar position="static" color="primary">
        <Toolbar>
          <Typography
            variant="h6"
            component={RouterLink}
            to={auth.isAuthenticated ? paths.dashboard : paths.home}
            sx={{ color: 'inherit', textDecoration: 'none', flexGrow: 1 }}
          >
            ForgeSuite
          </Typography>
          {auth.isAuthenticated && <RequestsMenu />}
          {auth.isAuthenticated && <InventoryMenu />}
          {auth.isAuthenticated && <IncidentsMenu />}
          {auth.isAuthenticated && <AdminNav />}
          <ThemeModeToggle />
          {auth.isAuthenticated ? <UserMenu /> : <SignedOutActions />}
        </Toolbar>
      </AppBar>
      <Container component="main" id="main" ref={main} tabIndex={-1} maxWidth="lg" sx={{ py: 4, outline: 'none' }}>
        {auth.error && (
          <Alert severity="error" sx={{ mb: 3 }}>
            Sign-in didn&apos;t work: {auth.error.message}. Check that Keycloak is running, then try again.
          </Alert>
        )}
        <PageTitleContext.Provider value={setPageTitle}>
          <Outlet />
        </PageTitleContext.Provider>
      </Container>
    </>
  );
}

/** Requests (P6-1), for every active account: all you may see, and what waits for your decision. */
function RequestsMenu() {
  const { data: me } = useMe();
  if (me?.status !== 'Active') return null;

  return (
    <NavMenu
      id="requests-menu"
      label="Requests"
      icon={<RequestsIcon />}
      items={[
        { to: paths.requests, label: 'All requests' },
        { to: `${paths.requests}?view=awaiting`, label: 'Waiting for me' },
      ]}
    />
  );
}

/**
 * Inventory, for every active account: Stock, Products, Warehouses. Operators and admins also get the history pages
 * (Movements, Transfers, Reservations), matching who the API lets read them.
 */
function InventoryMenu() {
  const { data: me } = useMe();
  if (me?.status !== 'Active') return null;

  const items: { to: string; label: string }[] = [
    { to: paths.stock, label: 'Stock' },
    { to: paths.products, label: 'Products' },
    { to: paths.warehouses, label: 'Warehouses' },
    ...(hasAnyRole(me, inventoryHistoryReaders)
      ? [
          { to: paths.movements, label: 'Movements' },
          { to: paths.transfers, label: 'Transfers' },
          { to: paths.reservations, label: 'Reservations' },
        ]
      : []),
  ];
  return <NavMenu id="inventory-menu" label="Inventory" icon={<InventoryIcon />} items={items} />;
}

/**
 * Incidents, for every active account: All incidents (with "Report an incident" on the page) and Escalated to me.
 * Support agents and admins also get the SLA queues, matching the API (ADR-017).
 */
function IncidentsMenu() {
  const { data: me } = useMe();
  if (me?.status !== 'Active') return null;

  const items: { to: string; label: string }[] = [
    { to: paths.incidents, label: 'All incidents' },
    { to: paths.incidentsEscalated, label: 'Escalated to me' },
    ...(hasAnyRole(me, incidentSupport)
      ? [
          { to: paths.incidentsOverdue, label: 'Overdue' },
          { to: paths.incidentsApproaching, label: 'Deadlines coming up' },
        ]
      : []),
  ];
  return <NavMenu id="incidents-menu" label="Incidents" icon={<IncidentsIcon />} items={items} />;
}

/**
 * A top-bar button that opens a menu of links. <paramref name="ariaLabel"/> names it when the label isn't plain text. The
 * icon is decorative (the label names the button) and only shown where the bar has room.
 */
function NavMenu({
  id,
  label,
  icon,
  ariaLabel,
  items,
}: {
  id: string;
  label: ReactNode;
  icon: ReactNode;
  ariaLabel?: string;
  items: { to: string; label: string }[];
}) {
  const [anchor, setAnchor] = useState<HTMLElement | null>(null);
  const close = () => {
    setAnchor(null);
  };

  return (
    <>
      <Button
        color="inherit"
        aria-controls={anchor ? id : undefined}
        aria-haspopup="true"
        aria-expanded={anchor ? 'true' : undefined}
        aria-label={ariaLabel}
        onClick={(event) => {
          setAnchor(event.currentTarget);
        }}
        startIcon={icon}
        endIcon={<ChevronDownIcon fontSize="small" />}
        sx={{ mr: 1, '& .MuiButton-startIcon': { display: { xs: 'none', md: 'inherit' } } }}
      >
        {label}
      </Button>
      <Menu id={id} anchorEl={anchor} open={anchor !== null} onClose={close}>
        {items.map((item) => (
          <MenuItem key={item.to} component={RouterLink} to={item.to} onClick={close}>
            {item.label}
          </MenuItem>
        ))}
      </Menu>
    </>
  );
}

/** Read by screen readers, not shown (the usual clip technique). */
const visuallyHidden = {
  position: 'absolute',
  width: 1,
  height: 1,
  padding: 0,
  margin: '-1px',
  overflow: 'hidden',
  clip: 'rect(0 0 0 0)',
  whiteSpace: 'nowrap',
  border: 0,
} as const;

/** Admins only: Registrations (with how many are waiting, also on the menu button), Users (P6-4a), Organisation (P6-4b), Approval flows (P6-5a) and API clients (P4-4). */
function AdminNav() {
  const { data: me } = useMe();
  const pending = useRegistrations('Pending');
  if (!hasRole(me, Roles.Admin)) return null;

  const waiting = pending.data?.length ?? 0;
  // The name comes from the content, "Admin, N registrations waiting": the visible word first, the count for screen
  // readers in hidden text, and the badge's own number hidden from them. An aria-label that didn't contain the visible
  // text ("Admin0") broke WCAG 2.5.3 Label in Name (found by axe in a real browser, P7-3).
  return (
    <NavMenu
      id="admin-menu"
      icon={<AdminIcon />}
      label={
        <Badge
          badgeContent={waiting}
          color="secondary"
          sx={{ '& .MuiBadge-badge': { right: -12 } }}
          slotProps={{ badge: { 'aria-hidden': true } }}
        >
          Admin
          <Box component="span" sx={visuallyHidden}>
            , {waiting} registrations waiting
          </Box>
        </Badge>
      }
      items={[
        { to: paths.registrations, label: `Registrations (${String(waiting)} waiting)` },
        { to: paths.users, label: 'Users' },
        { to: paths.organisation, label: 'Organisation' },
        { to: paths.approvalFlows, label: 'Approval flows' },
        { to: paths.apiClients, label: 'API clients' },
      ]}
    />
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
        <AccountIcon />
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
          <ListItemIcon>
            <SettingsIcon fontSize="small" />
          </ListItemIcon>
          Account settings
        </MenuItem>
        <MenuItem onClick={signOut}>
          <ListItemIcon>
            <SignOutIcon fontSize="small" />
          </ListItemIcon>
          Sign out
        </MenuItem>
      </Menu>
    </>
  );
}
