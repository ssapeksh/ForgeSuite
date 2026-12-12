import { Box, Button, Card, CardContent, Stack, Typography } from '@mui/material';
import { useAuth } from 'react-oidc-context';
import { Navigate } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { FlowsIcon, IncidentsIcon, InventoryIcon, KeyIcon } from '../../layout/icons';

const modules = [
  { name: 'FlowForge', Icon: FlowsIcon, text: 'Raise requests and route them up your reporting line for approval.' },
  {
    name: 'StockPilot',
    Icon: InventoryIcon,
    text: 'Products and stock in every warehouse: receipts, issues, transfers and reservations.',
  },
  {
    name: 'IncidentHub',
    Icon: IncidentsIcon,
    text: 'Report incidents and track them to closure, with SLA deadlines and escalation.',
  },
  { name: 'DevGate', Icon: KeyIcon, text: 'API keys, scopes and usage limits for partners who use the external API.' },
];

/** The public front page. Signed-in people go straight on to their Dashboard (the gate sorts out unapproved ones). */
export function HomePage() {
  const auth = useAuth();
  if (auth.isAuthenticated) return <Navigate to={paths.dashboard} replace />;

  return (
    <Stack spacing={4}>
      <Box component="section" aria-labelledby="home-title">
        <Typography id="home-title" variant="h3" component="h1" gutterBottom>
          ForgeSuite
        </Typography>
        <Typography variant="h6" component="p" color="text.secondary" sx={{ maxWidth: 640, mb: 3 }}>
          One place for your organisation&apos;s requests, approvals and operations.
        </Typography>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
          <Button variant="contained" size="large" disabled={auth.isLoading} onClick={() => void auth.signinRedirect()}>
            Sign in
          </Button>
          <Button
            variant="outlined"
            size="large"
            disabled={auth.isLoading}
            onClick={() => void auth.signinRedirect({ prompt: 'create' })}
          >
            Register
          </Button>
        </Stack>
        <Typography variant="body2" color="text.secondary" sx={{ mt: 2 }}>
          New accounts are checked by an administrator before you can use them.
        </Typography>
      </Box>

      <Box
        component="section"
        aria-label="Modules"
        sx={{ display: 'grid', gap: 2, gridTemplateColumns: { xs: '1fr', md: 'repeat(3, 1fr)' } }}
      >
        {modules.map((module) => (
          <Card key={module.name} variant="outlined">
            <CardContent>
              {/* Decorative: the heading below names the module. */}
              <Box
                sx={{
                  display: 'inline-flex',
                  p: 1,
                  mb: 1.5,
                  borderRadius: 2,
                  color: 'primary.main',
                  bgcolor: 'action.hover',
                }}
              >
                <module.Icon />
              </Box>
              <Typography variant="h6" component="h2">
                {module.name}
              </Typography>
              <Typography color="text.secondary">{module.text}</Typography>
            </CardContent>
          </Card>
        ))}
      </Box>
    </Stack>
  );
}
