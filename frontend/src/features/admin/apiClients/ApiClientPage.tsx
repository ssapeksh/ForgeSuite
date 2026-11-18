import { usePageTitle } from '../../../layout/pageTitle';
import { Alert, Button, Chip, Link, Snackbar, Stack, Tab, Tabs, Typography } from '@mui/material';
import { useEffect, useState } from 'react';
import { Link as RouterLink, useLocation, useNavigate, useParams, useSearchParams } from 'react-router';
import { paths } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import { ClientDialog, ConfirmDialog } from './ClientDialogs';
import { staleClientOutcome, type Outcome } from './format';
import { isStale } from './errors';
import { useClient, useSetClientActive, type ApiClient } from './queries';
import { AuditTab, KeysTab, OverviewTab, UsageTab } from './Tabs';

const tabs = { overview: 'Overview', keys: 'Keys', usage: 'Usage', audit: 'Audit' } as const;
type TabKey = keyof typeof tabs;

const isTab = (value: string | null): value is TabKey => value !== null && value in tabs;

/**
 * One API client (P4-4 decision 1a): details, scopes and plan; keys; usage; audit. The tab lives in the URL (?tab=keys)
 * so a reload or a link keeps it. Each tab loads its own data when opened.
 */
export function ApiClientPage() {
  const { id = '' } = useParams();
  const [searchParams, setSearchParams] = useSearchParams();
  const location = useLocation() as { state?: { outcome?: Outcome } | null; search: string };
  const tabParam = searchParams.get('tab');
  const tab: TabKey = isTab(tabParam) ? tabParam : 'overview';
  const client = useClient(id);
  usePageTitle(client.data?.name);
  const [outcome, setOutcome] = useState<Outcome | null>(location.state?.outcome ?? null);
  const [editing, setEditing] = useState(false);
  const [toggling, setToggling] = useState(false);
  const navigate = useNavigate();

  // A message handed over by the register dialog: shown once, then dropped, so a reload doesn't show it again.
  useEffect(() => {
    if (location.state?.outcome) void navigate({ search: location.search }, { replace: true, state: null });
  }, [location.state, location.search, navigate]);

  if (client.isPending) return <PageLoading label="Loading the client" />;
  if (client.isError) return <ErrorPanel error={client.error} onRetry={() => void client.refetch()} />;
  const c = client.data;

  return (
    <Stack spacing={3}>
      <Link component={RouterLink} to={paths.apiClients} underline="hover">
        ← All API clients
      </Link>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ alignItems: { sm: 'center' } }}>
        <Typography variant="h4" component="h1" sx={{ flexGrow: 1 }}>
          {c.name}
        </Typography>
        {c.isActive ? <Chip label="Active" color="success" /> : <Chip label="Deactivated" />}
        <Chip label={`Plan: ${c.planCode ?? 'none'}`} variant="outlined" />
        <Button
          onClick={() => {
            setEditing(true);
          }}
        >
          Edit details
        </Button>
        <Button
          color={c.isActive ? 'error' : 'primary'}
          onClick={() => {
            setToggling(true);
          }}
        >
          {c.isActive ? 'Deactivate' : 'Reactivate'}
        </Button>
      </Stack>

      <Tabs
        value={tab}
        aria-label="Client sections"
        onChange={(_event, next: TabKey) => {
          setSearchParams(next === 'overview' ? {} : { tab: next });
        }}
      >
        {(Object.keys(tabs) as TabKey[]).map((key) => (
          <Tab key={key} value={key} label={tabs[key]} />
        ))}
      </Tabs>

      {tab === 'overview' && <OverviewTab client={c} onOutcome={setOutcome} />}
      {tab === 'keys' && <KeysTab client={c} onOutcome={setOutcome} />}
      {tab === 'usage' && <UsageTab client={c} />}
      {tab === 'audit' && <AuditTab client={c} />}

      {editing && (
        <ClientDialog
          client={c}
          onClose={() => {
            setEditing(false);
          }}
          onDone={(result) => {
            setEditing(false);
            setOutcome(result);
          }}
        />
      )}
      {toggling && (
        <ActiveToggle
          client={c}
          onDone={(result) => {
            setToggling(false);
            if (result) setOutcome(result);
          }}
        />
      )}

      <Snackbar
        open={outcome !== null}
        autoHideDuration={6000}
        onClose={() => {
          setOutcome(null);
        }}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
      >
        {outcome ? (
          <Alert
            severity={outcome.severity}
            variant="filled"
            onClose={() => {
              setOutcome(null);
            }}
          >
            {outcome.message}
          </Alert>
        ) : undefined}
      </Snackbar>
    </Stack>
  );
}

/** Deactivating stops every key of the client at once (ADR-018); nothing is deleted, so reactivating restores them. */
function ActiveToggle({ client, onDone }: { client: ApiClient; onDone: (outcome?: Outcome) => void }) {
  const setActive = useSetClientActive();
  const deactivating = client.isActive;

  return (
    <ConfirmDialog
      title={deactivating ? `Deactivate ${client.name}?` : `Reactivate ${client.name}?`}
      confirmLabel={deactivating ? 'Deactivate' : 'Reactivate'}
      danger={deactivating}
      onClose={() => {
        onDone();
      }}
      onConfirm={async () => {
        try {
          await setActive.mutateAsync({ client, active: !deactivating });
          onDone({
            severity: 'success',
            message: deactivating
              ? `${client.name} was deactivated: its keys stopped working.`
              : `${client.name} was reactivated.`,
          });
        } catch (error) {
          if (isStale(error)) onDone(staleClientOutcome);
          else throw error;
        }
      }}
    >
      {deactivating
        ? 'All of its keys stop working at once, and it gets no new keys. Nothing is deleted: reactivating brings back the keys that have not expired or been revoked.'
        : 'Its keys that have not expired or been revoked work again from the next request.'}
    </ConfirmDialog>
  );
}
