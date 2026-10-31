import { Alert, Button, Stack, Typography } from '@mui/material';
import { useMe } from '../../auth/useMe';
import { useSignOut } from '../../auth/useSignOut';

/** Signed up and signed in, but an admin hasn't approved the account yet (ADR-012). */
export function AwaitingApprovalPage() {
  const me = useMe();
  const signOut = useSignOut();

  return (
    <Stack spacing={3} sx={{ maxWidth: 640 }}>
      <Typography variant="h4" component="h1">
        Your account is awaiting approval
      </Typography>
      <Typography>
        Thanks for registering{me.data ? `, ${me.data.displayName}` : ''}. An administrator checks every new account and
        assigns your position before you can raise or approve requests.
      </Typography>
      <Alert severity="info">
        You can close this page. Sign in again later, or check now if you&apos;ve been told it&apos;s done.
      </Alert>
      <Stack direction="row" spacing={2}>
        <Button variant="contained" loading={me.isFetching} onClick={() => void me.refetch()}>
          Check again
        </Button>
        <Button onClick={signOut}>Sign out</Button>
      </Stack>
    </Stack>
  );
}
