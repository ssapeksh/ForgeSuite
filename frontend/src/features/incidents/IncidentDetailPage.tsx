import { usePageTitle } from '../../layout/pageTitle';
import {
  Alert,
  Button,
  Card,
  CardContent,
  Chip,
  Divider,
  Link,
  List,
  ListItem,
  ListItemText,
  Stack,
  TextField,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { Link as RouterLink, useParams } from 'react-router';
import { ApiError, isConcurrencyConflict } from '../../api/problem';
import { paths } from '../../auth/accountRouting';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { PageLoading } from '../../layout/PageLoading';
import { OutcomeSnackbar, type Outcome } from '../inventory/shared';
import { formatDateTime } from '../inventory/urlState';
import { availableActions } from './actions';
import { AssignDialog, NoteDialog, TriageDialog } from './ActionDialogs';
import { incidentMessage, useAddComment, useEscalate, useIncidentAction, type IncidentAction } from './commands';
import { PriorityChip, SlaBadge } from './parts';
import { statusLabels, useIncident, useIncidentStory, type Incident } from './queries';
import { relativeTo } from './sla';
import { describe, mergeTimeline } from './timeline';
import { useNow } from './useNow';

type OpenDialog = 'assign' | 'resolve' | 'reopen' | 'triage' | 'escalate' | null;

/** The incident moved on (stale ETag, transition no longer valid, someone escalated first): reload, don't retry. */
const movedOn = (error: unknown) =>
  isConcurrencyConflict(error) ||
  (error instanceof ApiError &&
    (error.code === 'incident.invalid_transition' || error.code === 'incident.escalation_race'));

/** One incident: what it is, where it stands against its SLA, what you can do, and its whole story. */
export function IncidentDetailPage() {
  const { id = '' } = useParams();
  const incident = useIncident(id);
  usePageTitle(incident.data ? `${incident.data.number} ${incident.data.title}` : undefined);

  if (incident.isPending) return <PageLoading label="Loading the incident" />;
  if (incident.isError) {
    if (incident.error instanceof ApiError && incident.error.status === 404)
      return (
        <Stack spacing={2}>
          <Typography variant="h4" component="h1">
            Incident not found
          </Typography>
          <Typography>It doesn't exist, or it isn't one you can see.</Typography>
          <Link component={RouterLink} to={paths.incidents}>
            Back to incidents
          </Link>
        </Stack>
      );
    return <ErrorPanel error={incident.error} onRetry={() => void incident.refetch()} />;
  }
  return <IncidentView incident={incident.data} />;
}

function IncidentView({ incident }: { incident: Incident }) {
  const { data: me } = useMe();
  const now = useNow();
  const action = useIncidentAction(incident);
  const escalate = useEscalate(incident.id);
  const [dialog, setDialog] = useState<OpenDialog>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const actions = availableActions(incident, me);
  const close = () => {
    setDialog(null);
  };

  /** Runs one change; a moved-on incident closes the dialog and says so, other errors stay in the dialog. */
  const perform = async (run: () => Promise<unknown>, success: string) => {
    try {
      await run();
      setDialog(null);
      setOutcome({ severity: 'success', message: success });
    } catch (error) {
      if (!movedOn(error)) throw error;
      setDialog(null);
      setOutcome({
        severity: 'warning',
        message: isConcurrencyConflict(error)
          ? 'Someone else changed this incident while you were looking at it. It has been reloaded: check it and try again.'
          : incidentMessage(error),
      });
    }
  };
  const run = (change: IncidentAction, success: string) => perform(() => action.mutateAsync(change), success);

  return (
    <Stack spacing={3}>
      <Link component={RouterLink} to={paths.incidents}>
        ← All incidents
      </Link>
      <Stack spacing={1}>
        <Typography variant="h4" component="h1">
          {incident.number} · {incident.title}
        </Typography>
        <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', rowGap: 1 }}>
          <Chip size="small" label={statusLabels[incident.status]} color="primary" />
          <PriorityChip priority={incident.priority} />
          <Chip size="small" label={incident.categoryName} variant="outlined" />
          <SlaBadge incident={incident} now={now} />
        </Stack>
        <Typography color="text.secondary">
          Reported by {incident.reportedByName ?? 'someone'} on {formatDateTime(incident.createdAtUtc)} · Assignee:{' '}
          {incident.assigneeName ?? 'nobody yet'}
        </Typography>
      </Stack>

      <Typography sx={{ whiteSpace: 'pre-wrap' }}>{incident.description}</Typography>

      <SlaPanel incident={incident} now={now} />

      {actions.some((a) => a !== 'comment') && (
        <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', rowGap: 1 }} aria-label="Actions">
          {actions.includes('assign') && (
            <Button
              variant="contained"
              onClick={() => {
                setDialog('assign');
              }}
            >
              {incident.assigneeId ? 'Reassign' : 'Assign'}
            </Button>
          )}
          {actions.includes('start') && (
            <Button
              variant="contained"
              onClick={() => void run({ kind: 'start' }, 'Work has started.').catch(showError)}
            >
              Start work
            </Button>
          )}
          {actions.includes('resolve') && (
            <Button
              variant="contained"
              onClick={() => {
                setDialog('resolve');
              }}
            >
              Resolve
            </Button>
          )}
          {actions.includes('reopen') && (
            <Button
              variant="outlined"
              onClick={() => {
                setDialog('reopen');
              }}
            >
              Reopen
            </Button>
          )}
          {actions.includes('close') && (
            <Button
              variant="contained"
              onClick={() => void run({ kind: 'close' }, 'The incident is closed.').catch(showError)}
            >
              Close
            </Button>
          )}
          {actions.includes('triage') && (
            <Button
              variant="outlined"
              onClick={() => {
                setDialog('triage');
              }}
            >
              Triage
            </Button>
          )}
          {actions.includes('escalate') && (
            <Button
              variant="outlined"
              color="warning"
              onClick={() => {
                setDialog('escalate');
              }}
            >
              Escalate
            </Button>
          )}
        </Stack>
      )}

      <Divider />
      <Timeline incidentId={incident.id} canComment={actions.includes('comment')} />

      {dialog === 'assign' && me && (
        <AssignDialog
          incident={incident}
          myId={me.id}
          onClose={close}
          onSubmit={(assigneeId) => run({ kind: 'assign', assigneeId }, 'The incident is assigned.')}
        />
      )}
      {dialog === 'resolve' && (
        <NoteDialog
          title="Resolve the incident"
          label="What fixed it?"
          helper="Kept in the incident's history; the reporter sees it."
          submitLabel="Resolve"
          onClose={close}
          onSubmit={(note) => run({ kind: 'resolve', note }, 'The incident is resolved.')}
        />
      )}
      {dialog === 'reopen' && (
        <NoteDialog
          title="Reopen the incident"
          label="Why is it back?"
          helper="The resolution deadline stays where it was."
          submitLabel="Reopen"
          onClose={close}
          onSubmit={(note) => run({ kind: 'reopen', note }, 'The incident is open again.')}
        />
      )}
      {dialog === 'triage' && (
        <TriageDialog
          incident={incident}
          onClose={close}
          onSubmit={(priority, categoryId, note) =>
            run({ kind: 'triage', priority, categoryId, note }, 'Priority and category saved.')
          }
        />
      )}
      {dialog === 'escalate' && (
        <NoteDialog
          title="Escalate the incident"
          label="Reason"
          helper="Records the next escalation stage now, up the assignee's reporting line."
          submitLabel="Escalate"
          maxLength={300}
          onClose={close}
          onSubmit={(reason) => perform(() => escalate.mutateAsync(reason), 'The incident is escalated.')}
        />
      )}
      <OutcomeSnackbar
        outcome={outcome}
        onClose={() => {
          setOutcome(null);
        }}
      />
    </Stack>
  );

  function showError(error: unknown) {
    setOutcome({ severity: 'error', message: incidentMessage(error) });
  }
}

/** Both deadlines, and whether each was met. */
function SlaPanel({ incident, now }: { incident: Incident; now: Date }) {
  if (!incident.responseDueAtUtc || !incident.resolutionDueAtUtc)
    return <Alert severity="info">No SLA applies to this incident.</Alert>;

  const response = incident.firstRespondedAtUtc
    ? `met ${formatDateTime(incident.firstRespondedAtUtc)}`
    : `due ${formatDateTime(incident.responseDueAtUtc)} (${relativeTo(incident.responseDueAtUtc, now)})`;
  const resolution = incident.resolvedAtUtc
    ? `resolved ${formatDateTime(incident.resolvedAtUtc)}`
    : `due ${formatDateTime(incident.resolutionDueAtUtc)} (${relativeTo(incident.resolutionDueAtUtc, now)})`;

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" component="h2" gutterBottom>
          Service level
        </Typography>
        <Typography>Response: {response}</Typography>
        <Typography>Resolution: {resolution}</Typography>
      </CardContent>
    </Card>
  );
}

/** The incident's story (P3-3 decision 2a), oldest first, with a box to add a comment. */
function Timeline({ incidentId, canComment }: { incidentId: string; canComment: boolean }) {
  const story = useIncidentStory(incidentId);
  const comment = useAddComment(incidentId);
  const [text, setText] = useState('');
  const [error, setError] = useState<string | null>(null);
  const parts = [story.history, story.assignments, story.escalations, story.comments];

  if (parts.some((p) => p.isError)) {
    const failed = parts.find((p) => p.isError);
    return (
      <ErrorPanel
        error={failed?.error}
        onRetry={() => {
          parts.forEach((p) => void p.refetch());
        }}
      />
    );
  }
  if (parts.some((p) => p.isPending)) return <PageLoading label="Loading the timeline" />;

  const entries = mergeTimeline(
    story.history.data ?? [],
    story.assignments.data ?? [],
    story.escalations.data ?? [],
    story.comments.data ?? [],
  );

  const add = async () => {
    setError(null);
    try {
      await comment.mutateAsync(text.trim());
      setText('');
    } catch (failure) {
      setError(incidentMessage(failure));
    }
  };

  return (
    <Stack spacing={2}>
      <Typography variant="h5" component="h2">
        Timeline
      </Typography>
      <List aria-label="Timeline" dense>
        {entries.map((entry, index) => (
          <ListItem key={`${entry.kind}-${String(index)}`} divider>
            <ListItemText primary={describe(entry)} secondary={`${entry.who} · ${formatDateTime(entry.at)}`} />
          </ListItem>
        ))}
      </List>
      {canComment && (
        <Stack spacing={1}>
          <TextField
            label="Add a comment"
            multiline
            minRows={2}
            value={text}
            onChange={(event) => {
              setText(event.target.value);
            }}
          />
          {error && <Alert severity="error">{error}</Alert>}
          <Button
            sx={{ alignSelf: 'flex-start' }}
            variant="outlined"
            disabled={text.trim().length === 0 || comment.isPending}
            onClick={() => void add()}
          >
            Comment
          </Button>
        </Stack>
      )}
    </Stack>
  );
}
