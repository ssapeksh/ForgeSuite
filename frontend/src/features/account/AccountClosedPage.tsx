import { Button, Stack, Typography } from '@mui/material';
import { useMe } from '../../auth/useMe';
import { useSignOut } from '../../auth/useSignOut';

/** Rejected registrations and deactivated accounts. Signing in still works (Keycloak), but ForgeSuite says no. */
export function AccountClosedPage() {
  const me = useMe();
  const signOut = useSignOut();
  const rejected = me.data?.status === 'Rejected';

  return (
    <Stack spacing={3} sx={{ maxWidth: 640 }}>
      <Typography variant="h4" component="h1">
        {rejected ? 'Your registration was not approved' : 'Your account is not active'}
      </Typography>
      <Typography>
        {rejected
          ? 'An administrator turned down this registration. If you think that was a mistake, contact your administrator.'
          : 'This account has been deactivated. Contact your administrator if you need access again.'}
      </Typography>
      <div>
        <Button variant="contained" onClick={signOut}>
          Sign out
        </Button>
      </div>
    </Stack>
  );
}
