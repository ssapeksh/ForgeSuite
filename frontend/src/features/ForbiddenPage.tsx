import { usePageTitle } from '../layout/pageTitle';
import { Button, Stack, Typography } from '@mui/material';
import { Link as RouterLink } from 'react-router';
import { paths } from '../auth/accountRouting';

export function ForbiddenPage() {
  usePageTitle('No access');
  return (
    <Stack spacing={2}>
      <Typography variant="h4" component="h1">
        You don&apos;t have access to this page
      </Typography>
      <Typography>
        It needs a role your account doesn&apos;t have. If you need it, ask an administrator for the role.
      </Typography>
      <div>
        <Button component={RouterLink} to={paths.dashboard} variant="contained">
          Go to your dashboard
        </Button>
      </div>
    </Stack>
  );
}
