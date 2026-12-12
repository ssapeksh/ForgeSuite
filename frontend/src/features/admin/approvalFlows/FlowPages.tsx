import { usePageTitle } from '../../../layout/pageTitle';
import {
  Alert,
  Button,
  Card,
  CardContent,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  Link,
  List,
  ListItem,
  ListItemText,
  Snackbar,
  Stack,
  Tab,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Tabs,
  Typography,
} from '@mui/material';
import { useEffect, useState } from 'react';
import { Link as RouterLink, useLocation, useNavigate, useParams, useSearchParams } from 'react-router';
import { isConcurrencyConflict, messageFor } from '../../../api/problem';
import { flowEditPath, flowPath, newFlowPath, paths } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import { describeStep, type Flow } from './flowForm';
import { usePositionName } from './names';
import { useFlow, useFlows, useFlowVersions, useSetFlowActive } from './queries';
import { RulesTab } from './RulesTab';
import { AddIcon } from '../../../layout/icons';

export interface Outcome {
  severity: 'success' | 'warning';
  message: string;
}

const dateTimeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const who = (name: string | null) => name ?? 'System';

function FlowChips({ flow }: { flow: Flow }) {
  return (
    <Stack direction="row" spacing={1}>
      {flow.isDefault && <Chip size="small" label="Default" color="primary" variant="outlined" />}
      {flow.isActive ? <Chip size="small" label="Active" color="success" /> : <Chip size="small" label="Inactive" />}
    </Stack>
  );
}

/**
 * Admin › Approval flows: the current version of every flow (P6-5a), and on the Rules tab (?tab=rules) the rules that
 * pick a flow for each request (P6-5b). The default flow is used when no rule matches (ADR-010).
 */
export function FlowsPage() {
  const flows = useFlows();
  const [searchParams, setSearchParams] = useSearchParams();
  const tab = searchParams.get('tab') === 'rules' ? 'rules' : 'flows';
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography variant="h4" component="h1">
          Approval flows
        </Typography>
        {tab === 'flows' && (
          <Button component={RouterLink} to={newFlowPath} variant="contained" startIcon={<AddIcon />}>
            New flow
          </Button>
        )}
      </Stack>
      <Tabs
        value={tab}
        onChange={(_, next: 'flows' | 'rules') => {
          setSearchParams(next === 'flows' ? {} : { tab: next });
        }}
        aria-label="Flows or rules"
      >
        <Tab value="flows" label="Flows" />
        <Tab value="rules" label="Rules" />
      </Tabs>

      {tab === 'rules' && <RulesTab onOutcome={setOutcome} />}
      {tab === 'flows' && (
        <Typography color="text.secondary">
          A flow is the list of approval steps a request goes through. Every save adds a new version; requests already
          submitted keep the steps they were given. When no rule picks a flow, the default flow is used.
        </Typography>
      )}
      {tab === 'flows' && flows.isPending && <PageLoading label="Loading the flows" />}
      {tab === 'flows' && flows.isError && <ErrorPanel error={flows.error} onRetry={() => void flows.refetch()} />}
      {tab === 'flows' && flows.data && (
        <TableContainer>
          <Table aria-label="Approval flows">
            <TableHead>
              <TableRow>
                <TableCell>Name</TableCell>
                <TableCell>Key</TableCell>
                <TableCell>Steps</TableCell>
                <TableCell>Version</TableCell>
                <TableCell>Status</TableCell>
                <TableCell>Last saved by</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {flows.data.map((f) => (
                <TableRow key={f.key}>
                  <TableCell>
                    <Link component={RouterLink} to={flowPath(f.key)}>
                      {f.name}
                    </Link>
                  </TableCell>
                  <TableCell>
                    <code>{f.key}</code>
                  </TableCell>
                  <TableCell>{f.steps.length}</TableCell>
                  <TableCell>{f.version}</TableCell>
                  <TableCell>
                    <FlowChips flow={f} />
                  </TableCell>
                  <TableCell>{who(f.createdByName)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
      <OutcomeSnackbar
        outcome={outcome}
        onClose={() => {
          setOutcome(null);
        }}
      />
    </Stack>
  );
}

function OutcomeSnackbar({ outcome, onClose }: { outcome: Outcome | null; onClose: () => void }) {
  return (
    <Snackbar
      open={outcome !== null}
      autoHideDuration={6000}
      onClose={onClose}
      anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
    >
      {outcome ? (
        <Alert severity={outcome.severity} variant="filled" onClose={onClose}>
          {outcome.message}
        </Alert>
      ) : undefined}
    </Snackbar>
  );
}

/** Deactivate or reactivate, with the version shown (If-Match). Refusals (default flow, rules still using it) stay here. */
function ActiveDialog({ flow, onClose, onDone }: { flow: Flow; onClose: () => void; onDone: (o: Outcome) => void }) {
  const command = useSetFlowActive();
  const activate = !flow.isActive;

  const submit = async () => {
    try {
      await command.mutateAsync({ flow, active: activate });
      onDone({ severity: 'success', message: `${flow.name} was ${activate ? 'reactivated' : 'deactivated'}.` });
    } catch (error) {
      if (isConcurrencyConflict(error))
        onDone({
          severity: 'warning',
          message: 'Another administrator changed this flow at the same time. The page shows it as it is now.',
        });
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="flow-active-title" fullWidth maxWidth="xs">
      <DialogTitle id="flow-active-title">
        {activate ? 'Reactivate' : 'Deactivate'} {flow.name}?
      </DialogTitle>
      <DialogContent>
        <DialogContentText>
          {activate
            ? 'Rules can route requests to it again, and it can be edited.'
            : 'Rules can’t route to it, and it can’t be edited until it’s reactivated. Requests already in approval keep their steps.'}
        </DialogContentText>
        {command.isError && !isConcurrencyConflict(command.error) && (
          <Alert severity="error" sx={{ mt: 2 }}>
            {messageFor(command.error)}
          </Alert>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button
          variant="contained"
          color={activate ? 'primary' : 'error'}
          loading={command.isPending}
          onClick={() => void submit()}
        >
          {activate ? 'Reactivate' : 'Deactivate'}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

function StepList({ flow, label }: { flow: Flow; label: string }) {
  const positionName = usePositionName();
  return (
    <List dense aria-label={label}>
      {flow.steps.map((s) => (
        <ListItem key={s.stepNumber} disableGutters>
          <ListItemText primary={`${String(s.stepNumber)} · ${s.name}`} secondary={describeStep(s, positionName)} />
        </ListItem>
      ))}
    </List>
  );
}

/** One flow: its current steps in words, Edit / Deactivate / Reactivate, and every version with who saved it. */
export function FlowPage() {
  const { key = '' } = useParams();
  const location = useLocation() as { state?: { outcome?: Outcome } | null };
  const navigate = useNavigate();
  const flow = useFlow(key);
  usePageTitle(flow.data?.name);
  const versions = useFlowVersions(key);
  const [toggling, setToggling] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(location.state?.outcome ?? null);

  // A message handed over by the editor: shown once, then dropped, so a reload doesn't show it again.
  useEffect(() => {
    if (location.state?.outcome) void navigate('.', { replace: true, state: null });
  }, [location.state, navigate]);

  if (flow.isPending) return <PageLoading label="Loading the flow" />;
  if (flow.isError) return <ErrorPanel error={flow.error} onRetry={() => void flow.refetch()} />;
  const f = flow.data;

  return (
    <Stack spacing={3}>
      <Link component={RouterLink} to={paths.approvalFlows} underline="hover">
        ← All approval flows
      </Link>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ alignItems: { sm: 'center' } }}>
        <Typography variant="h4" component="h1" sx={{ flexGrow: 1 }}>
          {f.name}
        </Typography>
        <FlowChips flow={f} />
        {f.isActive && (
          <Button component={RouterLink} to={flowEditPath(f.key)} variant="contained">
            Edit
          </Button>
        )}
        {!(f.isDefault && f.isActive) && (
          <Button
            color={f.isActive ? 'error' : 'primary'}
            onClick={() => {
              setToggling(true);
            }}
          >
            {f.isActive ? 'Deactivate' : 'Reactivate'}
          </Button>
        )}
      </Stack>
      {!f.isActive && (
        <Alert severity="info">This flow is deactivated. Reactivate it to edit it or route requests to it.</Alert>
      )}

      <Card component="section" aria-labelledby="steps-heading" variant="outlined">
        <CardContent>
          <Typography id="steps-heading" variant="h6" component="h2">
            Steps (version {f.version})
          </Typography>
          <Typography color="text.secondary">
            <code>{f.key}</code> · saved {dateTimeFormat.format(new Date(f.createdAtUtc))} by {who(f.createdByName)}
          </Typography>
          <StepList flow={f} label="Steps" />
        </CardContent>
      </Card>

      <Card component="section" aria-labelledby="versions-heading" variant="outlined">
        <CardContent>
          <Typography id="versions-heading" variant="h6" component="h2">
            Versions
          </Typography>
          {versions.isError && <ErrorPanel error={versions.error} onRetry={() => void versions.refetch()} />}
          <List aria-label="Versions">
            {versions.data?.map((v) => (
              <ListItem key={v.version} disableGutters sx={{ display: 'block' }}>
                <ListItemText
                  primary={`Version ${String(v.version)}${v.isCurrent ? ' (current)' : ''}`}
                  secondary={`${dateTimeFormat.format(new Date(v.createdAtUtc))} · by ${who(v.createdByName)} · ${v.steps
                    .map((s) => s.name)
                    .join(' → ')}`}
                />
              </ListItem>
            ))}
          </List>
        </CardContent>
      </Card>

      {toggling && (
        <ActiveDialog
          flow={f}
          onClose={() => {
            setToggling(false);
          }}
          onDone={(result) => {
            setToggling(false);
            setOutcome(result);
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
