import { zodResolver } from '@hookform/resolvers/zod';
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
  ToggleButton,
  ToggleButtonGroup,
} from '@mui/material';
import { Controller, useForm } from 'react-hook-form';
import { PageLoading } from '../../layout/PageLoading';
import { useIdempotencyKey, useReferenceItems, useStockCommand } from './commands';
import { fieldFor, inventoryMessage } from './errors';
import { ProductPicker } from './ProductPicker';
import { useWarehouses } from './queries';
import {
  commandOutcome,
  commandSchema,
  commandTitles,
  toCommand,
  type CommandForm,
  type CommandKind,
  type ProductRef,
} from './stockCommandForm';

export interface CommandPrefill {
  product?: ProductRef;
  warehouseId?: string;
}

/**
 * Receive, issue, adjust, transfer or reserve. One Idempotency-Key for as long as the dialog is open (decision 2a): a
 * retry after a timeout is recognised by the server and not applied twice. Errors appear on the field they're about.
 */
export function StockCommandDialog({
  kind,
  prefill,
  onClose,
  onDone,
}: {
  kind: CommandKind;
  prefill?: CommandPrefill | undefined;
  onClose: () => void;
  onDone: (message: string, replayed: boolean) => void;
}) {
  const key = useIdempotencyKey();
  const command = useStockCommand();
  const warehouses = useWarehouses();
  const reasons = useReferenceItems('reasons');
  const active = (warehouses.data ?? []).filter((w) => w.isActive);

  const { control, register, handleSubmit, setError, formState } = useForm<CommandForm>({
    resolver: zodResolver(commandSchema(kind)),
    defaultValues: {
      product: prefill?.product ?? null,
      warehouseId: prefill?.warehouseId ?? '',
      toWarehouseId: '',
      quantity: '',
      direction: 'In',
      reasonId: '',
      expiresAt: '',
      reference: '',
      note: '',
    },
  });
  const errors = formState.errors;

  const submit = handleSubmit(async (form) => {
    try {
      const { replayed } = await command.mutateAsync({ command: toCommand(kind, form), key });
      onDone(commandOutcome(kind, form, replayed), replayed);
    } catch (error) {
      const field = fieldFor(error);
      // fromWarehouseId errors on a transfer belong to the "From" field, which is warehouseId in the form.
      if (field && field in form) setError(field as keyof CommandForm, { message: inventoryMessage(error) });
      else setError('root', { message: inventoryMessage(error) });
    }
  });

  const warehouseOptions = active.map((w) => (
    <MenuItem key={w.id} value={w.id}>
      {w.code} · {w.name}
    </MenuItem>
  ));

  return (
    <Dialog open onClose={onClose} aria-labelledby="command-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="command-title">{commandTitles[kind]}</DialogTitle>
        <DialogContent>
          {/* A pre-filled warehouse needs the list first, or MUI warns about an out-of-range value. */}
          {warehouses.isPending || (kind === 'adjustment' && reasons.isPending) ? (
            <PageLoading label="Loading warehouses" />
          ) : (
            <Stack spacing={2} sx={{ pt: 1 }}>
              <Controller
                control={control}
                name="product"
                render={({ field }) => (
                  <ProductPicker value={field.value} onChange={field.onChange} error={errors.product?.message} />
                )}
              />
              <Controller
                control={control}
                name="warehouseId"
                render={({ field }) => (
                  <TextField
                    {...field}
                    select
                    required
                    label={kind === 'transfer' ? 'From' : 'Warehouse'}
                    error={errors.warehouseId !== undefined}
                    helperText={errors.warehouseId?.message}
                  >
                    {warehouseOptions}
                  </TextField>
                )}
              />
              {kind === 'transfer' && (
                <Controller
                  control={control}
                  name="toWarehouseId"
                  render={({ field }) => (
                    <TextField
                      {...field}
                      select
                      required
                      label="To"
                      error={errors.toWarehouseId !== undefined}
                      helperText={errors.toWarehouseId?.message}
                    >
                      {warehouseOptions}
                    </TextField>
                  )}
                />
              )}
              {kind === 'adjustment' && (
                <>
                  <Controller
                    control={control}
                    name="direction"
                    render={({ field }) => (
                      <ToggleButtonGroup
                        exclusive
                        color="primary"
                        value={field.value}
                        onChange={(_event, next: 'In' | 'Out' | null) => {
                          if (next) field.onChange(next);
                        }}
                        aria-label="Direction"
                      >
                        <ToggleButton value="In">In (found, correction up)</ToggleButton>
                        <ToggleButton value="Out">Out (damaged, lost)</ToggleButton>
                      </ToggleButtonGroup>
                    )}
                  />
                  <Controller
                    control={control}
                    name="reasonId"
                    render={({ field }) => (
                      <TextField
                        {...field}
                        select
                        required
                        label="Reason"
                        error={errors.reasonId !== undefined}
                        helperText={errors.reasonId?.message}
                      >
                        {(reasons.data ?? [])
                          .filter((r) => r.isActive)
                          .map((r) => (
                            <MenuItem key={r.id} value={String(r.id)}>
                              {r.name}
                            </MenuItem>
                          ))}
                      </TextField>
                    )}
                  />
                </>
              )}
              <TextField
                {...register('quantity')}
                label="Quantity"
                required
                inputMode="decimal"
                error={errors.quantity !== undefined}
                helperText={errors.quantity?.message}
              />
              {kind === 'reserve' && (
                <TextField
                  {...register('expiresAt')}
                  type="datetime-local"
                  label="Expires (optional)"
                  slotProps={{ inputLabel: { shrink: true } }}
                  error={errors.expiresAt !== undefined}
                  helperText={
                    errors.expiresAt?.message ?? 'Leave empty to hold it until released or consumed (at most 90 days).'
                  }
                />
              )}
              <TextField
                {...register('reference')}
                label="Reference (optional)"
                placeholder={kind === 'reserve' ? 'e.g. REQ-1001' : 'e.g. PO-1234'}
                error={errors.reference !== undefined}
                helperText={errors.reference?.message}
              />
              <TextField
                {...register('note')}
                label="Note (optional)"
                multiline
                minRows={2}
                error={errors.note !== undefined}
                helperText={errors.note?.message}
              />
              {errors.root?.message && <Alert severity="error">{errors.root.message}</Alert>}
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" loading={formState.isSubmitting}>
            {commandTitles[kind].split(' ')[0]}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
