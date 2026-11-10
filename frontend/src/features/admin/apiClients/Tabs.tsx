import Autorenew from '@mui/icons-material/Autorenew';
import Block from '@mui/icons-material/Block';
import VpnKey from '@mui/icons-material/VpnKey';
import {
  Alert,
  Box,
  Button,
  Checkbox,
  Chip,
  FormControlLabel,
  FormGroup,
  IconButton,
  LinearProgress,
  MenuItem,
  Paper,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Tooltip,
  Typography,
} from '@mui/material';
import { useMemo, useState } from 'react';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import { formatDateTime } from '../../inventory/urlState';
import { ChangePlanDialog } from './ClientDialogs';
import { describeDetails, describeLimit, describeQuota, staleClientOutcome, type Outcome } from './format';
import { clientMessage, isStale } from './errors';
import { IssueKeyDialog, RevokeKeyDialog, RotateKeyDialog, type KeyOutcome } from './KeyDialogs';
import {
  useActiveUsers,
  useClientAudit,
  useClientKeys,
  useClientUsage,
  usePlans,
  useScopes,
  useSetScopes,
  usageRanges,
  type ApiClient,
  type ApiKey,
  type AuditRecord,
  type UsageRange,
} from './queries';

// ---------- Overview: details, scopes, plan ----------

export function OverviewTab({ client, onOutcome }: { client: ApiClient; onOutcome: (outcome: Outcome) => void }) {
  const plans = usePlans();
  const [changingPlan, setChangingPlan] = useState(false);
  const plan = plans.data?.find((p) => p.id === client.planId);

  return (
    <Stack spacing={3}>
      <Paper variant="outlined" sx={{ p: 2 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          Details
        </Typography>
        <Box
          component="dl"
          sx={{ display: 'grid', gridTemplateColumns: 'max-content 1fr', columnGap: 3, rowGap: 1, m: 0 }}
        >
          <dt>Description</dt>
          <dd>{client.description ?? '—'}</dd>
          <dt>Owner</dt>
          <dd>{client.ownerName ?? client.ownerUserId}</dd>
          <dt>Contact</dt>
          <dd>{client.contactEmail}</dd>
          <dt>Registered</dt>
          <dd>{formatDateTime(client.createdAtUtc)}</dd>
          <dt>Last changed</dt>
          <dd>{formatDateTime(client.updatedAtUtc)}</dd>
        </Box>
      </Paper>

      <ScopesSection key={client.eTag} client={client} onOutcome={onOutcome} />

      <Paper variant="outlined" sx={{ p: 2 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          Plan
        </Typography>
        <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ alignItems: { sm: 'center' } }}>
          <Typography sx={{ flexGrow: 1 }}>
            {plan
              ? `${plan.name}: ${describeLimit(plan)} (${plan.algorithm}), ${describeQuota(plan.monthlyQuota)}.`
              : (client.planCode ?? 'No plan')}
          </Typography>
          <Button
            variant="outlined"
            onClick={() => {
              setChangingPlan(true);
            }}
          >
            Change plan
          </Button>
        </Stack>
      </Paper>

      {changingPlan && (
        <ChangePlanDialog
          client={client}
          onClose={() => {
            setChangingPlan(false);
          }}
          onDone={(result) => {
            setChangingPlan(false);
            onOutcome(result);
          }}
        />
      )}
    </Stack>
  );
}

/**
 * Exactly these scopes (decision 4a): a checklist with descriptions, one Save (If-Match). A retired scope the client
 * still holds is shown, disabled, and kept unless unticked; it can't be granted anew. Keyed by the client's ETag, so a
 * save (or someone else's) starts it from the new state.
 */
function ScopesSection({ client, onOutcome }: { client: ApiClient; onOutcome: (outcome: Outcome) => void }) {
  const scopes = useScopes();
  const save = useSetScopes();
  const [chosen, setChosen] = useState<string[]>(client.scopes);
  const [error, setError] = useState<string | null>(null);
  const changed = chosen.length !== client.scopes.length || chosen.some((s) => !client.scopes.includes(s));

  const toggle = (name: string, on: boolean) => {
    setChosen((current) => (on ? [...current, name] : current.filter((s) => s !== name)));
    setError(null);
  };

  const submit = async () => {
    try {
      await save.mutateAsync({ client, scopes: chosen });
      onOutcome({ severity: 'success', message: `Scopes saved: ${chosen.length ? chosen.join(', ') : 'none'}.` });
    } catch (failure) {
      if (isStale(failure)) onOutcome(staleClientOutcome);
      else setError(clientMessage(failure));
    }
  };

  return (
    <Paper variant="outlined" sx={{ p: 2 }}>
      <Typography variant="h6" component="h2" gutterBottom>
        Scopes
      </Typography>
      <Typography variant="body2" color="text.secondary" gutterBottom>
        What this client&apos;s keys may do. Changes apply to its next request.
      </Typography>
      {scopes.isPending ? (
        <PageLoading label="Loading scopes" />
      ) : scopes.isError ? (
        <ErrorPanel error={scopes.error} onRetry={() => void scopes.refetch()} />
      ) : (
        <FormGroup role="group" aria-label="Scopes">
          {scopes.data.map((scope) => {
            const held = client.scopes.includes(scope.name);
            return (
              <FormControlLabel
                key={scope.id}
                disabled={!scope.isActive && !held}
                control={
                  <Checkbox
                    checked={chosen.includes(scope.name)}
                    onChange={(event) => {
                      toggle(scope.name, event.target.checked);
                    }}
                  />
                }
                label={
                  <span>
                    <code>{scope.name}</code>: {scope.description}
                    {!scope.isActive && ' (retired)'}
                  </span>
                }
              />
            );
          })}
        </FormGroup>
      )}
      {error && (
        <Alert severity="error" sx={{ my: 1 }}>
          {error}
        </Alert>
      )}
      <Button variant="contained" sx={{ mt: 1 }} disabled={!changed || save.isPending} onClick={() => void submit()}>
        Save scopes
      </Button>
    </Paper>
  );
}

// ---------- Keys ----------

const statusColor = { Active: 'success', Retiring: 'warning', Expired: 'default', Revoked: 'error' } as const;

type KeyAction = { kind: 'issue' } | { kind: 'rotate' | 'revoke'; key: ApiKey };

export function KeysTab({ client, onOutcome }: { client: ApiClient; onOutcome: (outcome: Outcome) => void }) {
  const keys = useClientKeys(client.id, true);
  const [action, setAction] = useState<KeyAction | null>(null);

  const close = (outcome?: KeyOutcome) => {
    setAction(null);
    if (outcome) onOutcome(outcome);
  };

  return (
    <Stack spacing={2}>
      <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
        <Typography sx={{ flexGrow: 1 }} color="text.secondary">
          Keys are shown by id and hint only. A key&apos;s secret is shown once, when it is issued.
        </Typography>
        <Tooltip title={client.isActive ? '' : 'A deactivated client gets no new keys.'}>
          <span>
            <Button
              variant="contained"
              startIcon={<VpnKey />}
              disabled={!client.isActive}
              onClick={() => {
                setAction({ kind: 'issue' });
              }}
            >
              Issue key
            </Button>
          </span>
        </Tooltip>
      </Stack>

      {keys.isPending ? (
        <PageLoading label="Loading keys" />
      ) : keys.isError ? (
        <ErrorPanel error={keys.error} onRetry={() => void keys.refetch()} />
      ) : keys.data.length === 0 ? (
        <Alert severity="info">No keys yet. Issue one and give it to the client.</Alert>
      ) : (
        <TableContainer component={Paper} variant="outlined">
          <Table size="small" aria-label="Keys">
            <TableHead>
              <TableRow>
                <TableCell>Key</TableCell>
                <TableCell>Status</TableCell>
                <TableCell>Issued</TableCell>
                <TableCell>Expires</TableCell>
                <TableCell>Last used</TableCell>
                <TableCell>Notes</TableCell>
                <TableCell align="right">Actions</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {keys.data.map((key) => (
                <TableRow key={key.keyId}>
                  <TableCell sx={{ fontFamily: 'monospace' }}>{key.display}</TableCell>
                  <TableCell>
                    <Chip size="small" label={key.status} color={statusColor[key.status]} />
                  </TableCell>
                  <TableCell>{formatDateTime(key.createdAtUtc)}</TableCell>
                  <TableCell>{formatDateTime(key.expiresAtUtc)}</TableCell>
                  <TableCell>{key.lastUsedAtUtc ? formatDateTime(key.lastUsedAtUtc) : 'never'}</TableCell>
                  <TableCell>
                    {key.status === 'Revoked'
                      ? `Revoked${key.revokeReason ? `: ${key.revokeReason}` : ''}`
                      : key.replacedByKeyId
                        ? `Replaced by fsk_${key.replacedByKeyId}`
                        : ''}
                  </TableCell>
                  <TableCell align="right">
                    {key.status === 'Active' && client.isActive && (
                      <Tooltip title="Rotate">
                        <IconButton
                          aria-label={`Rotate ${key.display}`}
                          onClick={() => {
                            setAction({ kind: 'rotate', key });
                          }}
                        >
                          <Autorenew />
                        </IconButton>
                      </Tooltip>
                    )}
                    {(key.status === 'Active' || key.status === 'Retiring') && (
                      <Tooltip title="Revoke">
                        <IconButton
                          aria-label={`Revoke ${key.display}`}
                          color="error"
                          onClick={() => {
                            setAction({ kind: 'revoke', key });
                          }}
                        >
                          <Block />
                        </IconButton>
                      </Tooltip>
                    )}
                  </TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}

      {action?.kind === 'issue' && <IssueKeyDialog client={client} onClose={close} />}
      {action?.kind === 'rotate' && <RotateKeyDialog client={client} apiKey={action.key} onClose={close} />}
      {action?.kind === 'revoke' && <RevokeKeyDialog client={client} apiKey={action.key} onClose={close} />}
    </Stack>
  );
}

// ---------- Usage ----------

const number = (value: number) => value.toLocaleString('en-GB');

/** Usage (P4-3): the month against the quota, then day by day with inline bars (decision 6a), and the busiest routes. */
export function UsageTab({ client }: { client: ApiClient }) {
  const [days, setDays] = useState<UsageRange>(30);
  const usage = useClientUsage(client.id, days, true);

  if (usage.isPending) return <PageLoading label="Loading usage" />;
  if (usage.isError) return <ErrorPanel error={usage.error} onRetry={() => void usage.refetch()} />;

  const { monthToDate: month, days: byDay, topRoutes } = usage.data;
  const busiest = Math.max(1, ...byDay.map((d) => d.requests));
  const newestFirst = [...byDay].reverse();

  return (
    <Stack spacing={3}>
      <Paper variant="outlined" sx={{ p: 2 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          This month (UTC)
        </Typography>
        <Typography gutterBottom>
          {month.monthlyQuota === null
            ? `${number(month.units)} units. The plan has no monthly quota.`
            : `${number(month.units)} of ${number(month.monthlyQuota)} units (${String(month.percentUsed ?? 0)} %).`}
        </Typography>
        {month.monthlyQuota !== null && (
          <LinearProgress
            variant="determinate"
            value={Math.min(100, month.percentUsed ?? 0)}
            color={(month.percentUsed ?? 0) >= 100 ? 'error' : (month.percentUsed ?? 0) >= 80 ? 'warning' : 'primary'}
            aria-label="Share of the monthly quota used"
          />
        )}
        {(month.percentUsed ?? 0) >= 100 && (
          <Alert severity="warning" sx={{ mt: 1 }}>
            Over the quota. Calls are still answered: quotas are reported, not enforced (yet).
          </Alert>
        )}
      </Paper>

      <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
        <Typography variant="h6" component="h2" sx={{ flexGrow: 1 }}>
          By day
        </Typography>
        <TextField
          select
          size="small"
          label="Period"
          value={days}
          onChange={(event) => {
            setDays(Number(event.target.value) as UsageRange);
          }}
        >
          {usageRanges.map((range) => (
            <MenuItem key={range} value={range}>
              Last {range} days
            </MenuItem>
          ))}
        </TextField>
      </Stack>
      <Typography variant="body2" color="text.secondary">
        Calls appear a few seconds after they are made. A call refused by the rate limit (429) counts 0 units.
      </Typography>
      <TableContainer component={Paper} variant="outlined">
        <Table size="small" aria-label="Usage by day">
          <TableHead>
            <TableRow>
              <TableCell>Day</TableCell>
              <TableCell sx={{ width: '30%' }}>Requests</TableCell>
              <TableCell align="right">Units</TableCell>
              <TableCell align="right">OK</TableCell>
              <TableCell align="right">4xx</TableCell>
              <TableCell align="right">429</TableCell>
              <TableCell align="right">5xx</TableCell>
              <TableCell align="right">Avg ms</TableCell>
              <TableCell align="right">Max ms</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {newestFirst.map((day) => (
              <TableRow key={day.date}>
                <TableCell>{day.date}</TableCell>
                <TableCell>
                  <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
                    <Box sx={{ minWidth: 40, textAlign: 'right' }}>{number(day.requests)}</Box>
                    <LinearProgress
                      variant="determinate"
                      value={(day.requests / busiest) * 100}
                      sx={{ flexGrow: 1, height: 8 }}
                      aria-hidden
                    />
                  </Stack>
                </TableCell>
                <TableCell align="right">{number(day.units)}</TableCell>
                <TableCell align="right">{number(day.succeeded)}</TableCell>
                <TableCell align="right">{number(day.clientErrors)}</TableCell>
                <TableCell align="right">{number(day.rateLimited)}</TableCell>
                <TableCell align="right">{number(day.serverErrors)}</TableCell>
                <TableCell align="right">{number(day.averageDurationMs)}</TableCell>
                <TableCell align="right">{number(day.maxDurationMs)}</TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </TableContainer>

      <Typography variant="h6" component="h2">
        Busiest routes
      </Typography>
      {topRoutes.length === 0 ? (
        <Alert severity="info">No calls in this period.</Alert>
      ) : (
        <TableContainer component={Paper} variant="outlined">
          <Table size="small" aria-label="Busiest routes">
            <TableHead>
              <TableRow>
                <TableCell>Route</TableCell>
                <TableCell align="right">Requests</TableCell>
                <TableCell align="right">Avg ms</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {topRoutes.map((route) => (
                <TableRow key={`${route.httpMethod} ${route.routeTemplate}`}>
                  <TableCell sx={{ fontFamily: 'monospace' }}>
                    {route.httpMethod} /{route.routeTemplate}
                  </TableCell>
                  <TableCell align="right">{number(route.requests)}</TableCell>
                  <TableCell align="right">{number(route.averageDurationMs)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      )}
    </Stack>
  );
}

// ---------- Audit ----------

const actionLabels: Record<AuditRecord['action'], string> = {
  ClientCreated: 'Client registered',
  ClientUpdated: 'Details changed',
  ClientDeactivated: 'Client deactivated',
  ClientReactivated: 'Client reactivated',
  KeyIssued: 'Key issued',
  KeyRevoked: 'Key revoked',
  KeyRotated: 'Key rotated',
  ScopesChanged: 'Scopes changed',
  PlanChanged: 'Plan changed',
};

export function AuditTab({ client }: { client: ApiClient }) {
  const audit = useClientAudit(client.id, true);
  const users = useActiveUsers();
  const names = useMemo(() => new Map((users.data ?? []).map((u) => [u.id, u.displayName])), [users.data]);

  if (audit.isPending) return <PageLoading label="Loading the audit trail" />;
  if (audit.isError) return <ErrorPanel error={audit.error} onRetry={() => void audit.refetch()} />;

  return (
    <TableContainer component={Paper} variant="outlined">
      <Table size="small" aria-label="Audit trail">
        <TableHead>
          <TableRow>
            <TableCell>When</TableCell>
            <TableCell>What</TableCell>
            <TableCell>Who</TableCell>
            <TableCell>Details</TableCell>
            <TableCell>Correlation id</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {audit.data.map((record, index) => (
            <TableRow key={`${record.occurredAtUtc}-${String(index)}`}>
              <TableCell sx={{ whiteSpace: 'nowrap' }}>{formatDateTime(record.occurredAtUtc)}</TableCell>
              <TableCell>{actionLabels[record.action]}</TableCell>
              <TableCell>{names.get(record.actorId) ?? 'a former user'}</TableCell>
              <TableCell>{describeDetails(record.details)}</TableCell>
              <TableCell sx={{ fontFamily: 'monospace', fontSize: '0.8rem' }}>{record.correlationId ?? '—'}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}
