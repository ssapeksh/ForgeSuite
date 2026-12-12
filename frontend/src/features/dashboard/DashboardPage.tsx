import { Box, Card, CardContent, Chip, Link, Stack, Typography } from '@mui/material';
import { paths } from '../../auth/accountRouting';
import { accountConsoleUrl } from '../../auth/oidc';
import { catalogEditors, hasAnyRole, hasRole, incidentSupport, Roles } from '../../auth/roles';
import { useMe } from '../../auth/useMe';
import { useAwaitingMyApproval, useMyRequests } from './queries';
import { RequestPanel } from './RequestPanel';
import { ApprovalsIcon, RequestsIcon } from '../../layout/icons';
import { LowStockTile, MyIncidentsTile, RegistrationsTile, SupportIncidentsTile, UsageTile } from './Tiles';

/** The roles ForgeSuite gives meaning to (ADR-001); a token also carries Keycloak's own. */
const forgeSuiteRoles: readonly string[] = Object.values(Roles);

/**
 * Home for an Active account (P6-3): what waits for me and what I've raised for everyone, then the tiles my roles act
 * on: open and overdue incidents for support, low stock for operators, registrations and API usage for admins. Each
 * tile loads (and fails) on its own; a tile is only mounted, and its query only sent, for the roles that see it.
 */
export function DashboardPage() {
  const { data: me } = useMe();
  const mine = useMyRequests();
  const awaitingMe = useAwaitingMyApproval();

  // The AccountGate only renders this page once "me" has loaded.
  if (!me) return null;
  const isAdmin = hasRole(me, Roles.Admin);

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Welcome, {me.displayName}
      </Typography>

      <Box
        sx={{
          display: 'grid',
          gap: 2,
          gridTemplateColumns: { xs: '1fr', md: 'repeat(2, minmax(0, 1fr))', xl: 'repeat(3, minmax(0, 1fr))' },
        }}
      >
        <RequestPanel
          id="awaiting"
          title="Awaiting my approval"
          icon={<ApprovalsIcon />}
          empty="Nothing is waiting for you."
          query={awaitingMe}
          seeAll={`${paths.requests}?view=awaiting`}
        />
        <RequestPanel
          id="mine"
          title="My requests"
          icon={<RequestsIcon />}
          empty="You haven't raised any requests yet."
          query={mine}
          seeAll={`${paths.requests}?view=mine`}
        />
        <MyIncidentsTile />
        {hasAnyRole(me, incidentSupport) && <SupportIncidentsTile />}
        {hasAnyRole(me, catalogEditors) && <LowStockTile />}
        {isAdmin && <RegistrationsTile />}
        {isAdmin && <UsageTile />}
      </Box>

      <Card component="section" aria-labelledby="profile-heading" variant="outlined">
        <CardContent>
          <Typography id="profile-heading" variant="h6" component="h2" gutterBottom>
            Your profile
          </Typography>
          <Typography color="text.secondary">{me.email ?? 'No email on file'}</Typography>

          <Typography variant="subtitle2" component="h3" sx={{ mt: 2 }}>
            Positions
          </Typography>
          {me.assignments.length === 0 ? (
            <Typography color="text.secondary">No position yet. Ask an administrator to assign one.</Typography>
          ) : (
            <Stack component="ul" spacing={0.5} sx={{ pl: 0, listStyle: 'none', my: 1 }}>
              {me.assignments.map((assignment) => (
                <li key={assignment.assignmentId}>
                  {assignment.positionTitle}, {assignment.departmentName}{' '}
                  {assignment.isPrimary && <Chip size="small" label="Primary" sx={{ ml: 1 }} />}
                </li>
              ))}
            </Stack>
          )}

          <Typography variant="subtitle2" component="h3" sx={{ mt: 2 }}>
            Roles
          </Typography>
          <Stack direction="row" spacing={1} sx={{ my: 1, flexWrap: 'wrap' }}>
            {/* Keycloak adds its own (offline_access, uma_authorization, default-roles-…); they mean nothing here (ADR-011) */}
            {me.roles
              .filter((role) => forgeSuiteRoles.includes(role))
              .map((role) => (
                <Chip key={role} label={role} variant="outlined" size="small" />
              ))}
          </Stack>

          <Link href={accountConsoleUrl} target="_blank" rel="noopener noreferrer">
            Change your password or set up an authenticator app
          </Link>
        </CardContent>
      </Card>
    </Stack>
  );
}
