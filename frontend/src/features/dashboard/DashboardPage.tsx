import { Box, Button, Card, CardContent, Chip, Link, Stack, Typography } from '@mui/material';
import { Link as RouterLink } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { accountConsoleUrl } from '../../auth/oidc';
import { hasRole, Roles } from '../../auth/roles';
import { useMe } from '../../auth/useMe';
import { useRegistrations } from '../admin/registrations/queries';
import { useAwaitingMyApproval, useMyRequests } from './queries';
import { RequestPanel } from './RequestPanel';

/** Home for an Active account: what I've raised, what waits for me, and who ForgeSuite thinks I am. */
export function DashboardPage() {
  const { data: me } = useMe();
  const mine = useMyRequests();
  const awaitingMe = useAwaitingMyApproval();
  const registrations = useRegistrations('Pending');

  // The AccountGate only renders this page once "me" has loaded.
  if (!me) return null;

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Welcome, {me.displayName}
      </Typography>

      {hasRole(me, Roles.Admin) && (
        <Card component="section" aria-labelledby="registrations-heading" variant="outlined">
          <CardContent>
            <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', gap: 2 }}>
              <div>
                <Typography id="registrations-heading" variant="h6" component="h2">
                  Registrations waiting
                </Typography>
                <Typography variant="h4" component="p" data-testid="registrations-count">
                  {registrations.data ? registrations.data.length : '–'}
                </Typography>
              </div>
              <Button component={RouterLink} to={paths.registrations} variant="outlined">
                Review registrations
              </Button>
            </Stack>
          </CardContent>
        </Card>
      )}

      <Box sx={{ display: 'grid', gap: 2, gridTemplateColumns: { xs: '1fr', md: '1fr 1fr' } }}>
        <RequestPanel
          id="mine"
          title="My requests"
          empty="You haven't raised any requests yet."
          query={mine}
          seeAll={`${paths.requests}?view=mine`}
        />
        <RequestPanel
          id="awaiting"
          title="Awaiting my approval"
          empty="Nothing is waiting for you."
          query={awaitingMe}
          seeAll={`${paths.requests}?view=awaiting`}
        />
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
            {me.roles.map((role) => (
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
