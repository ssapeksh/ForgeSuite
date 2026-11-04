import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  MenuItem,
  Stack,
  TextField,
} from '@mui/material';
import { useState, type ReactNode } from 'react';
import { PageLoading } from '../../layout/PageLoading';
import { incidentMessage } from './commands';
import { priorityLabels, useAssignees, useIncidentCategories, type Incident, type IncidentPriority } from './queries';

/**
 * The frame every action dialog shares: a form, an error line, Cancel / confirm. <paramref name="onSubmit"/> throws on
 * failure; the message is shown here. (A stale incident is handled by the page, which closes the dialog.)
 */
function ActionDialog({
  title,
  submitLabel,
  canSubmit,
  onSubmit,
  onClose,
  children,
}: {
  title: string;
  submitLabel: string;
  canSubmit: boolean;
  onSubmit: () => Promise<void>;
  onClose: () => void;
  children: ReactNode;
}) {
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const id = `${title.replaceAll(' ', '-').toLowerCase()}-title`;

  const submit = async (event: { preventDefault: () => void }) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit();
    } catch (failure) {
      setError(incidentMessage(failure));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby={id} fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id={id}>{title}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {children}
            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" disabled={!canSubmit || busy}>
            {submitLabel}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** Resolve, reopen and escalate: a required note (≤ 500, or ≤ 300 for an escalation reason). */
export function NoteDialog({
  title,
  label,
  helper,
  submitLabel,
  maxLength = 500,
  onSubmit,
  onClose,
}: {
  title: string;
  label: string;
  helper: string;
  submitLabel: string;
  maxLength?: number;
  onSubmit: (note: string) => Promise<void>;
  onClose: () => void;
}) {
  const [note, setNote] = useState('');
  const trimmed = note.trim();
  return (
    <ActionDialog
      title={title}
      submitLabel={submitLabel}
      canSubmit={trimmed.length > 0 && trimmed.length <= maxLength}
      onSubmit={() => onSubmit(trimmed)}
      onClose={onClose}
    >
      <TextField
        label={label}
        required
        multiline
        minRows={2}
        value={note}
        onChange={(event) => {
          setNote(event.target.value);
        }}
        helperText={trimmed.length > maxLength ? `Keep it to ${String(maxLength)} characters.` : helper}
        error={trimmed.length > maxLength}
      />
    </ActionDialog>
  );
}

/** Assign or reassign to someone in the support team; "Assign to me" when you are in it. */
export function AssignDialog({
  incident,
  myId,
  onSubmit,
  onClose,
}: {
  incident: Incident;
  myId: string;
  onSubmit: (assigneeId: string) => Promise<void>;
  onClose: () => void;
}) {
  const team = useAssignees(true);
  const [assigneeId, setAssigneeId] = useState('');
  const others = (team.data ?? []).filter((m) => m.userId !== incident.assigneeId);
  const meInTeam = others.some((m) => m.userId === myId);

  return (
    <ActionDialog
      title={incident.assigneeId ? 'Reassign the incident' : 'Assign the incident'}
      submitLabel="Assign"
      canSubmit={assigneeId !== ''}
      onSubmit={() => onSubmit(assigneeId)}
      onClose={onClose}
    >
      {team.isPending ? (
        <PageLoading label="Loading the support team" />
      ) : (
        <>
          {meInTeam && (
            <Button
              variant="outlined"
              onClick={() => {
                setAssigneeId(myId);
              }}
            >
              Choose me
            </Button>
          )}
          <TextField
            select
            label="Support team member"
            value={assigneeId}
            onChange={(event) => {
              setAssigneeId(event.target.value);
            }}
            helperText={others.length === 0 ? 'Nobody else is in the support team.' : undefined}
          >
            {others.map((m) => (
              <MenuItem key={m.userId} value={m.userId}>
                {m.displayName} · {m.positionTitles.join(', ')}
              </MenuItem>
            ))}
          </TextField>
        </>
      )}
    </ActionDialog>
  );
}

/** Change priority and category, with a note; deadlines are recalculated from when it was reported. */
export function TriageDialog({
  incident,
  onSubmit,
  onClose,
}: {
  incident: Incident;
  onSubmit: (priority: IncidentPriority, categoryId: number, note: string) => Promise<void>;
  onClose: () => void;
}) {
  const categories = useIncidentCategories();
  const [priority, setPriority] = useState<IncidentPriority>(incident.priority);
  const [categoryId, setCategoryId] = useState(String(incident.categoryId));
  const [note, setNote] = useState('');
  const changed = priority !== incident.priority || Number(categoryId) !== incident.categoryId;

  return (
    <ActionDialog
      title="Triage the incident"
      submitLabel="Save"
      canSubmit={changed && note.trim().length > 0}
      onSubmit={() => onSubmit(priority, Number(categoryId), note.trim())}
      onClose={onClose}
    >
      <TextField
        select
        label="Priority"
        value={priority}
        onChange={(event) => {
          setPriority(event.target.value as IncidentPriority);
        }}
      >
        {(Object.keys(priorityLabels) as IncidentPriority[]).map((p) => (
          <MenuItem key={p} value={p}>
            {priorityLabels[p]}
          </MenuItem>
        ))}
      </TextField>
      <TextField
        select
        label="Category"
        value={categories.isPending ? '' : categoryId}
        onChange={(event) => {
          setCategoryId(event.target.value);
        }}
      >
        {(categories.data ?? []).map((c) => (
          <MenuItem key={c.id} value={String(c.id)} disabled={!c.isActive && c.id !== incident.categoryId}>
            {c.name}
          </MenuItem>
        ))}
      </TextField>
      <TextField
        label="Why"
        required
        multiline
        value={note}
        onChange={(event) => {
          setNote(event.target.value);
        }}
        helperText="Both SLA deadlines are recalculated from when the incident was reported."
      />
    </ActionDialog>
  );
}
