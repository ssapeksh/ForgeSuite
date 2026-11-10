import { zodResolver } from '@hookform/resolvers/zod';
import {
  Alert,
  Autocomplete,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  MenuItem,
  Stack,
  TextField,
} from '@mui/material';
import { useState, type ReactNode } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { useMe } from '../../../auth/useMe';
import { PageLoading } from '../../../layout/PageLoading';
import { clientMessage, fieldFor, isStale } from './errors';
import { useActiveUsers, useChangePlan, usePlans, useRegisterClient, useUpdateClient, type ApiClient } from './queries';
import { describeLimit, describeQuota, staleClientOutcome, type Outcome } from './format';
import { clientSchema, orNull, type ClientForm } from './schemas';

/**
 * Register a client (owner: an Active user, me by default, decision 3a; plan: Free unless chosen), or edit one
 * (If-Match, ADR-004). The plan is changed separately, with its own confirmation.
 */
export function ClientDialog({
  client,
  onClose,
  onDone,
}: {
  client?: ApiClient | undefined;
  onClose: () => void;
  onDone: (outcome: Outcome, created?: ApiClient) => void;
}) {
  const { data: me } = useMe();
  const users = useActiveUsers();
  const plans = usePlans();
  const register = useRegisterClient();
  const update = useUpdateClient();
  const form = useForm<ClientForm>({
    resolver: zodResolver(clientSchema),
    defaultValues: {
      name: client?.name ?? '',
      description: client?.description ?? '',
      contactEmail: client?.contactEmail ?? '',
      ownerUserId: client?.ownerUserId ?? me?.id ?? '',
      planId: '',
    },
  });
  const { control, handleSubmit, setError, formState } = form;
  const errors = formState.errors;

  const submit = handleSubmit(async (values) => {
    const body = {
      name: values.name.trim(),
      description: orNull(values.description),
      contactEmail: values.contactEmail.trim(),
      ownerUserId: values.ownerUserId,
    };
    try {
      if (client) {
        await update.mutateAsync({ client, body });
        onDone({ severity: 'success', message: `${body.name} was saved.` });
      } else {
        const created = await register.mutateAsync({ ...body, planId: values.planId ? Number(values.planId) : null });
        onDone(
          { severity: 'success', message: `${created.name} was registered. Next: grant scopes and issue a key.` },
          created,
        );
      }
    } catch (error) {
      if (isStale(error)) {
        onDone(staleClientOutcome);
        return;
      }
      const field = fieldFor(error);
      if (field && field in values) setError(field as keyof ClientForm, { message: clientMessage(error) });
      else setError('root', { message: clientMessage(error) });
    }
  });

  return (
    <Dialog open onClose={onClose} aria-labelledby="client-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="client-title">{client ? `Edit ${client.name}` : 'Register an API client'}</DialogTitle>
        <DialogContent>
          {users.isPending || plans.isPending ? (
            <PageLoading label="Loading users and plans" />
          ) : (
            <Stack spacing={2} sx={{ pt: 1 }}>
              <TextField
                {...form.register('name')}
                label="Name"
                required
                error={errors.name !== undefined}
                helperText={errors.name?.message ?? 'The application, e.g. "Partner shop".'}
              />
              <TextField
                {...form.register('description')}
                label="Description (optional)"
                multiline
                minRows={2}
                error={errors.description !== undefined}
                helperText={errors.description?.message}
              />
              <TextField
                {...form.register('contactEmail')}
                label="Contact email"
                type="email"
                required
                error={errors.contactEmail !== undefined}
                helperText={errors.contactEmail?.message ?? 'Who to tell about key rotations and incidents.'}
              />
              <Controller
                control={control}
                name="ownerUserId"
                render={({ field }) => (
                  <Autocomplete
                    options={users.data ?? []}
                    getOptionLabel={(u) => (u.email ? `${u.displayName} (${u.email})` : u.displayName)}
                    value={(users.data ?? []).find((u) => u.id === field.value) ?? null}
                    onChange={(_event, user) => {
                      field.onChange(user?.id ?? '');
                    }}
                    renderInput={(params) => (
                      <TextField
                        {...params}
                        label="Owner"
                        required
                        error={errors.ownerUserId !== undefined}
                        helperText={errors.ownerUserId?.message ?? 'The ForgeSuite user responsible for this client.'}
                      />
                    )}
                  />
                )}
              />
              {!client && (
                <Controller
                  control={control}
                  name="planId"
                  render={({ field }) => (
                    <TextField
                      {...field}
                      select
                      label="Plan"
                      error={errors.planId !== undefined}
                      helperText={errors.planId?.message}
                    >
                      <MenuItem value="">Free (default)</MenuItem>
                      {(plans.data ?? [])
                        .filter((p) => p.isActive)
                        .map((p) => (
                          <MenuItem key={p.id} value={String(p.id)}>
                            {p.name}: {describeLimit(p)}, {describeQuota(p.monthlyQuota)}
                          </MenuItem>
                        ))}
                    </TextField>
                  )}
                />
              )}
              {errors.root && <Alert severity="error">{errors.root.message}</Alert>}
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>
            {client ? 'Save' : 'Register'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** A yes/no question, with the answer's consequences spelled out. */
export function ConfirmDialog({
  title,
  children,
  confirmLabel,
  danger = false,
  onConfirm,
  onClose,
}: {
  title: string;
  children: ReactNode;
  confirmLabel: string;
  danger?: boolean;
  onConfirm: () => Promise<void>;
  onClose: () => void;
}) {
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const confirm = async () => {
    setBusy(true);
    setError(null);
    try {
      await onConfirm();
    } catch (failure) {
      setError(clientMessage(failure));
      setBusy(false);
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="confirm-title" fullWidth maxWidth="xs">
      <DialogTitle id="confirm-title">{title}</DialogTitle>
      <DialogContent>
        <DialogContentText component="div">{children}</DialogContentText>
        {error && (
          <Alert severity="error" sx={{ mt: 2 }}>
            {error}
          </Alert>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button variant="contained" color={danger ? 'error' : 'primary'} disabled={busy} onClick={() => void confirm()}>
          {confirmLabel}
        </Button>
      </DialogActions>
    </Dialog>
  );
}

/** Change the plan: the new limit applies to the client's next request (ADR-018), so the dialog says what it will be. */
export function ChangePlanDialog({
  client,
  onClose,
  onDone,
}: {
  client: ApiClient;
  onClose: () => void;
  onDone: (outcome: Outcome) => void;
}) {
  const plans = usePlans();
  const change = useChangePlan();
  const [planId, setPlanId] = useState<string>(client.planId === null ? '' : String(client.planId));
  const [error, setError] = useState<string | null>(null);
  const chosen = plans.data?.find((p) => String(p.id) === planId);

  const save = async () => {
    if (!chosen) return;
    try {
      await change.mutateAsync({ client, planId: chosen.id });
      onDone({ severity: 'success', message: `${client.name} is now on ${chosen.name}.` });
    } catch (failure) {
      if (isStale(failure)) onDone(staleClientOutcome);
      else setError(clientMessage(failure));
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="plan-title" fullWidth maxWidth="sm">
      <DialogTitle id="plan-title">Change {client.name}&apos;s plan</DialogTitle>
      <DialogContent>
        {plans.isPending ? (
          <PageLoading label="Loading plans" />
        ) : (
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField
              select
              label="Plan"
              value={planId}
              onChange={(event) => {
                setPlanId(event.target.value);
                setError(null);
              }}
            >
              {(plans.data ?? []).map((p) => (
                <MenuItem key={p.id} value={String(p.id)} disabled={!p.isActive}>
                  {p.name}
                </MenuItem>
              ))}
            </TextField>
            {chosen && (
              <Alert severity="info">
                {describeLimit(chosen)} ({chosen.algorithm}), {describeQuota(chosen.monthlyQuota)}. Applies from the
                client&apos;s next request.
              </Alert>
            )}
            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button
          variant="contained"
          disabled={!chosen || chosen.id === client.planId || change.isPending}
          onClick={() => void save()}
        >
          Change plan
        </Button>
      </DialogActions>
    </Dialog>
  );
}
