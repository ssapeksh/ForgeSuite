import { Button, Stack, Typography } from '@mui/material';
import { Link as RouterLink } from 'react-router';
import { paths } from '../auth/accountRouting';

export function ForbiddenPage() {
  return (
    <Stack spacing={2}>
      <Typography variant="h4" component="h1">
        You don&apos;t have access to this page
      </Typography>
      <Typography>It&apos;s for administrators. If you need it, ask an administrator for the role.</Typography>
      <div>
        <Button component={RouterLink} to={paths.dashboard} variant="contained">
          Go to your dashboard
        </Button>
      </div>
    </Stack>
  );
}
