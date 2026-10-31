import { zodResolver } from '@hookform/resolvers/zod';
import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, Stack, TextField } from '@mui/material';
import { useForm, useWatch } from 'react-hook-form';
import { isConcurrencyConflict, messageFor } from '../../../api/problem';
import { conflictOrRethrow, type Outcome } from './outcome';
import { useRejectUser, type User } from './queries';
import { reasonMaxLength, rejectSchema, type RejectForm } from './schemas';

/** Turn a registration down. The reason is required and is kept on the account (ADR-012). */
export function RejectDialog({
  user,
  onClose,
  onDone,
}: {
  user: User;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const reject = useRejectUser();
  const { register, control, handleSubmit, formState } = useForm<RejectForm>({
    resolver: zodResolver(rejectSchema),
    defaultValues: { reason: '' },
  });
  const length = useWatch({ control, name: 'reason' }).length;
  const fieldError = formState.errors.reason?.message;

  const submit = handleSubmit(async ({ reason }) => {
    let outcome: Outcome;
    try {
      await reject.mutateAsync({ user, reason });
      outcome = { severity: 'success', message: `${user.displayName}'s registration was rejected.` };
    } catch (error) {
      outcome = conflictOrRethrow(error);
    }
    onDone(outcome);
  });

  const showError = reject.isError && !isConcurrencyConflict(reject.error);

  return (
    <Dialog open onClose={onClose} aria-labelledby="reject-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event).catch(() => undefined)}>
        <DialogTitle id="reject-title">Reject {user.displayName}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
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
            {showError && <Alert severity="error">{messageFor(reject.error)}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" color="error" variant="contained" loading={formState.isSubmitting}>
            Reject
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
