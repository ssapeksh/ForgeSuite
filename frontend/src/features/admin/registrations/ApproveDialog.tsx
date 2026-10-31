import { zodResolver } from '@hookform/resolvers/zod';
import {
  Alert,
  Autocomplete,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Stack,
  TextField,
  Typography,
} from '@mui/material';
import { Controller, useForm, useWatch } from 'react-hook-form';
import { isConcurrencyConflict, messageFor } from '../../../api/problem';
import { conflictOrRethrow, type Outcome } from './outcome';
import { useApproveUser, usePositionOptions, type User } from './queries';
import { approveSchema, type ApproveForm } from './schemas';

/** Approve one registration, optionally assigning a position in the same step (ADR-012). */
export function ApproveDialog({
  user,
  onClose,
  onDone,
}: {
  user: User;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const positions = usePositionOptions(true);
  const approve = useApproveUser();
  const { control, handleSubmit, formState } = useForm<ApproveForm>({
    resolver: zodResolver(approveSchema),
    defaultValues: { positionId: null },
  });
  // useWatch, not watch(): a subscription React can track, so the component re-renders when the value changes.
  const positionId = useWatch({ control, name: 'positionId' });
  const options = positions.data ?? [];

  const submit = handleSubmit(async ({ positionId }) => {
    let outcome: Outcome;
    try {
      await approve.mutateAsync({ user, positionId });
      const position = options.find((o) => o.id === positionId);
      outcome = {
        severity: 'success',
        message: position
          ? `${user.displayName} approved as ${position.title}, ${position.departmentName}.`
          : `${user.displayName} approved, without a position.`,
      };
    } catch (error) {
      outcome = conflictOrRethrow(error);
    }
    onDone(outcome);
  });

  const showError = approve.isError && !isConcurrencyConflict(approve.error);

  return (
    <Dialog open onClose={onClose} aria-labelledby="approve-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event).catch(() => undefined)}>
        <DialogTitle id="approve-title">Approve {user.displayName}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <Typography color="text.secondary">
              {user.email ?? 'No email'} · registered {new Date(user.createdAtUtc).toLocaleString()}
            </Typography>
            <Controller
              name="positionId"
              control={control}
              render={({ field }) => (
                <Autocomplete
                  options={options}
                  loading={positions.isPending}
                  groupBy={(option) => option.departmentName}
                  getOptionLabel={(option) => option.title}
                  isOptionEqualToValue={(option, value) => option.id === value.id}
                  value={options.find((o) => o.id === field.value) ?? null}
                  onChange={(_event, option) => {
                    field.onChange(option?.id ?? null);
                  }}
                  renderInput={(params) => <TextField {...params} label="Position (optional)" />}
                />
              )}
            />
            {positions.isError && <Alert severity="error">{messageFor(positions.error)}</Alert>}
            {positionId === null && (
              <Alert severity="info">
                Without a position they can sign in, but can&apos;t raise or approve requests until one is assigned.
              </Alert>
            )}
            {showError && <Alert severity="error">{messageFor(approve.error)}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" loading={formState.isSubmitting}>
            Approve
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
