import { Button, Stack, Typography } from '@mui/material';
import { Link as RouterLink } from 'react-router';
import { paths } from '../auth/accountRouting';

export function NotFoundPage() {
  return (
    <Stack spacing={2}>
      <Typography variant="h4" component="h1">
        Page not found
      </Typography>
      <Typography>There&apos;s nothing at this address.</Typography>
      <div>
        <Button component={RouterLink} to={paths.home} variant="contained">
          Go to the start page
        </Button>
      </div>
    </Stack>
  );
}
