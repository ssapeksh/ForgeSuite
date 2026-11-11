import { zodResolver } from '@hookform/resolvers/zod';
import {
  Alert,
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControl,
  FormControlLabel,
  FormLabel,
  MenuItem,
  Radio,
  RadioGroup,
  Stack,
  TextField,
} from '@mui/material';
import { useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { messageFor } from '../../../api/problem';
import { usePositionOptions } from '../registrations/queries';
import { reasonMaxLength, rejectSchema, type RejectForm } from '../registrations/schemas';
import { lostARace, staleMessage } from './logic';
import { useAssignPosition, useEndAssignment, useSetUserActive, type Assignment, type User } from './queries';

/** What a dialog reports back to the page, shown as a snackbar. */
export interface Outcome {
  severity: 'success' | 'warning';
  message: string;
}

const staleOutcome: Outcome = { severity: 'warning', message: staleMessage };

/**
 * Runs a command: success and lost races close the dialog with a message (the page then shows what's true now);
 * anything else stays in the dialog, where the admin can fix it.
 */
async function settle(run: () => Promise<unknown>, success: string, onDone: (o: Outcome) => void) {
  try {
    await run();
    onDone({ severity: 'success', message: success });
  } catch (error) {
    if (lostARace(error)) onDone(staleOutcome);
    // Otherwise the mutation's error is shown in the dialog.
  }
}

/** Active → Deactivated, with a reason kept on the account (ADR-012). Their positions stop receiving approvals. */
export function DeactivateDialog({
  user,
  onClose,
  onDone,
}: {
  user: User;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const command = useSetUserActive();
  const { register, control, handleSubmit, formState } = useForm<RejectForm>({
    resolver: zodResolver(rejectSchema),
    defaultValues: { reason: '' },
  });
  const length = useWatch({ control, name: 'reason' }).length;
  const fieldError = formState.errors.reason?.message;

  const submit = handleSubmit(({ reason }) =>
    settle(() => command.mutateAsync({ user, active: false, reason }), `${user.displayName} was deactivated.`, onDone),
  );

  return (
    <Dialog open onClose={onClose} aria-labelledby="deactivate-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="deactivate-title">Deactivate {user.displayName}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <DialogContentText>
              They won&apos;t be able to use ForgeSuite, and requests stop being routed to their positions. Their
              Keycloak sign-in isn&apos;t disabled; do that in Keycloak if needed.
            </DialogContentText>
            <TextField
              {...register('reason')}
              label="Reason"
              required
              multiline
              minRows={3}
              autoFocus
              error={fieldError !== undefined}
              helperText={fieldError ?? `${String(length)} / ${String(reasonMaxLength)}`}
            />
            {command.isError && !lostARace(command.error) && (
              <Alert severity="error">{messageFor(command.error)}</Alert>
            )}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" color="error" variant="contained" loading={formState.isSubmitting}>
            Deactivate
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** Deactivated → Active. */
export function ReactivateDialog({
  user,
  onClose,
  onDone,
}: {
  user: User;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const command = useSetUserActive();
  return (
    <Dialog open onClose={onClose} aria-labelledby="reactivate-title" fullWidth maxWidth="xs">
      <DialogTitle id="reactivate-title">Reactivate {user.displayName}?</DialogTitle>
      <DialogContent>
        <DialogContentText>They can use ForgeSuite again, with the positions they still hold.</DialogContentText>
        {command.isError && !lostARace(command.error) && (
          <Alert severity="error" sx={{ mt: 2 }}>
            {messageFor(command.error)}
          </Alert>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button
          variant="contained"
          loading={command.isPending}
          onClick={() =>
            void settle(
              () => command.mutateAsync({ user, active: true }),
              `${user.displayName} was reactivated.`,
              onDone,
            )
          }
        >
          Reactivate
        </Button>
      </DialogActions>
    </Dialog>
  );
}

/** Give the user one more position. Their first is always primary (ADR-009); later ones only when asked. */
export function AssignDialog({
  user,
  current,
  onClose,
  onDone,
}: {
  user: User;
  current: Assignment[];
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const command = useAssignPosition();
  const options = usePositionOptions(true);
  const held = new Set(current.map((a) => a.positionId));
  const available = (options.data ?? []).filter((o) => !held.has(o.id));
  const [positionId, setPositionId] = useState<number | ''>('');
  const [makePrimary, setMakePrimary] = useState(false);
  const [missing, setMissing] = useState(false);
  const first = current.length === 0;

  const submit = () => {
    if (positionId === '') {
      setMissing(true);
      return;
    }
    const title = available.find((o) => o.id === positionId)?.title ?? 'the position';
    void settle(
      () => command.mutateAsync({ userId: user.id, positionId, makePrimary }),
      `${user.displayName} now holds ${title}.`,
      onDone,
    );
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="assign-title" fullWidth maxWidth="sm">
      <DialogTitle id="assign-title">Assign a position to {user.displayName}</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          {options.isError && <Alert severity="error">{messageFor(options.error)}</Alert>}
          <TextField
            select
            label="Position"
            required
            value={positionId}
            onChange={(event) => {
              setPositionId(Number(event.target.value));
              setMissing(false);
            }}
            error={missing}
            helperText={missing ? 'Choose a position.' : 'Active positions in active departments they don’t hold yet.'}
            disabled={options.isPending}
          >
            {available.map((o) => (
              <MenuItem key={o.id} value={o.id}>
                {o.title}, {o.departmentName}
              </MenuItem>
            ))}
          </TextField>
          <FormControlLabel
            control={
              <Checkbox
                checked={first || makePrimary}
                disabled={first}
                onChange={(event) => {
                  setMakePrimary(event.target.checked);
                }}
              />
            }
            label={first ? 'Primary position (their first one always is)' : 'Make this their primary position'}
          />
          {command.isError && !lostARace(command.error) && <Alert severity="error">{messageFor(command.error)}</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button variant="contained" loading={command.isPending} onClick={submit}>
          Assign
        </Button>
      </DialogActions>
    </Dialog>
  );
}

/**
 * End an assignment. Ending the primary while others remain needs a new primary (the API refuses otherwise:
 * assignment.primary_required), so the dialog asks for it up front.
 */
export function EndAssignmentDialog({
  user,
  assignment,
  current,
  onClose,
  onDone,
}: {
  user: User;
  assignment: Assignment;
  current: Assignment[];
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const command = useEndAssignment();
  const others = current.filter((a) => a.id !== assignment.id);
  const needsNewPrimary = assignment.isPrimary && others.length > 0;
  const [newPrimaryId, setNewPrimaryId] = useState<number | null>(null);
  const [missing, setMissing] = useState(false);

  const submit = () => {
    if (needsNewPrimary && newPrimaryId === null) {
      setMissing(true);
      return;
    }
    void settle(
      () => command.mutateAsync({ assignment, newPrimaryId: needsNewPrimary ? newPrimaryId : null }),
      `${user.displayName} no longer holds ${assignment.positionTitle}.`,
      onDone,
    );
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="end-title" fullWidth maxWidth="sm">
      <DialogTitle id="end-title">End {assignment.positionTitle}?</DialogTitle>
      <DialogContent>
        <Stack spacing={2}>
          <DialogContentText>
            {user.displayName} stops holding {assignment.positionTitle} ({assignment.departmentName}) now. Requests
            already waiting at this position stay there until someone else holds it.
            {assignment.isPrimary && others.length === 0 && ' It is their only position, so they will have none.'}
          </DialogContentText>
          {needsNewPrimary && (
            <FormControl error={missing}>
              <FormLabel id="new-primary-label">Which position becomes primary?</FormLabel>
              <RadioGroup
                aria-labelledby="new-primary-label"
                value={newPrimaryId === null ? '' : String(newPrimaryId)}
                onChange={(event) => {
                  setNewPrimaryId(Number(event.target.value));
                  setMissing(false);
                }}
              >
                {others.map((a) => (
                  <FormControlLabel
                    key={a.id}
                    value={String(a.id)}
                    control={<Radio />}
                    label={`${a.positionTitle}, ${a.departmentName}`}
                  />
                ))}
              </RadioGroup>
              {missing && <Alert severity="error">Choose the new primary position.</Alert>}
            </FormControl>
          )}
          {command.isError && !lostARace(command.error) && <Alert severity="error">{messageFor(command.error)}</Alert>}
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button color="error" variant="contained" loading={command.isPending} onClick={submit}>
          End assignment
        </Button>
      </DialogActions>
    </Dialog>
  );
}
