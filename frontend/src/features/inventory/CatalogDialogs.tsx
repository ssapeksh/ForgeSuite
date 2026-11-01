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
} from '@mui/material';
import { Controller, useForm } from 'react-hook-form';
import { isConcurrencyConflict } from '../../api/problem';
import { PageLoading } from '../../layout/PageLoading';
import { orNull, productSchema, warehouseSchema, type ProductForm, type WarehouseForm } from './catalogForm';
import { useCatalogChange, useReferenceItems } from './commands';
import { fieldFor, inventoryMessage } from './errors';
import type { Product, Warehouse } from './queries';
import type { Outcome } from './shared';

const staleOutcome = (what: string): Outcome => ({
  severity: 'warning',
  message: `Someone else changed this ${what} while you were editing. The list has been refreshed: check it and try again.`,
});

/**
 * Create a product, or edit one (If-Match, ADR-004). SKU and unit can't change after creation (P2-1): a wrong one is
 * fixed by deactivating the product and creating a new one.
 */
export function ProductDialog({
  product,
  onClose,
  onDone,
}: {
  product?: Product | undefined;
  onClose: () => void;
  onDone: (outcome: Outcome) => void;
}) {
  const change = useCatalogChange();
  const categories = useReferenceItems('categories');
  const units = useReferenceItems('units');
  const { control, register, handleSubmit, setError, formState } = useForm<ProductForm>({
    resolver: zodResolver(productSchema),
    defaultValues: {
      sku: product?.sku ?? '',
      name: product?.name ?? '',
      description: product?.description ?? '',
      categoryId: product ? String(product.categoryId) : '',
      unitOfMeasureId: product ? String(product.unitOfMeasureId) : '',
      reorderThreshold: product ? String(product.reorderThreshold) : '0',
    },
  });
  const errors = formState.errors;

  const submit = handleSubmit(async (form) => {
    const common = {
      name: form.name,
      description: orNull(form.description),
      categoryId: Number(form.categoryId),
      reorderThreshold: Number(form.reorderThreshold),
    };
    try {
      if (product) await change.mutateAsync({ kind: 'update-product', product, body: common });
      else
        await change.mutateAsync({
          kind: 'create-product',
          body: { ...common, sku: form.sku, unitOfMeasureId: Number(form.unitOfMeasureId) },
        });
      onDone({ severity: 'success', message: product ? `${product.sku} was saved.` : `${form.sku} was created.` });
    } catch (error) {
      if (isConcurrencyConflict(error)) {
        onDone(staleOutcome('product'));
        return;
      }
      const field = fieldFor(error);
      if (field && field in form) setError(field as keyof ProductForm, { message: inventoryMessage(error) });
      else setError('root', { message: inventoryMessage(error) });
    }
  });

  return (
    <Dialog open onClose={onClose} aria-labelledby="product-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="product-title">{product ? `Edit ${product.sku}` : 'New product'}</DialogTitle>
        <DialogContent>
          {/* The selects need their options before they get a value, or MUI warns about an out-of-range value. */}
          {categories.isPending || units.isPending ? (
            <PageLoading label="Loading categories and units" />
          ) : (
            <Stack spacing={2} sx={{ pt: 1 }}>
              <TextField
                {...register('sku')}
                label="SKU"
                required
                disabled={product !== undefined}
                error={errors.sku !== undefined}
                helperText={errors.sku?.message ?? (product ? "The SKU can't change." : 'e.g. LAP-001')}
              />
              <TextField
                {...register('name')}
                label="Name"
                required
                error={errors.name !== undefined}
                helperText={errors.name?.message}
              />
              <TextField
                {...register('description')}
                label="Description (optional)"
                multiline
                minRows={2}
                error={errors.description !== undefined}
                helperText={errors.description?.message}
              />
              <Controller
                control={control}
                name="categoryId"
                render={({ field }) => (
                  <TextField
                    {...field}
                    select
                    required
                    label="Category"
                    error={errors.categoryId !== undefined}
                    helperText={errors.categoryId?.message}
                  >
                    {(categories.data ?? []).map((c) => (
                      <MenuItem key={c.id} value={String(c.id)} disabled={!c.isActive}>
                        {c.name}
                      </MenuItem>
                    ))}
                  </TextField>
                )}
              />
              <Controller
                control={control}
                name="unitOfMeasureId"
                render={({ field }) => (
                  <TextField
                    {...field}
                    select
                    required
                    label="Unit"
                    disabled={product !== undefined}
                    error={errors.unitOfMeasureId !== undefined}
                    helperText={errors.unitOfMeasureId?.message ?? (product ? "The unit can't change." : undefined)}
                  >
                    {(units.data ?? []).map((u) => (
                      <MenuItem key={u.id} value={String(u.id)} disabled={!u.isActive}>
                        {u.code} · {u.name}
                      </MenuItem>
                    ))}
                  </TextField>
                )}
              />
              <TextField
                {...register('reorderThreshold')}
                label="Reorder at"
                inputMode="decimal"
                error={errors.reorderThreshold !== undefined}
                helperText={
                  errors.reorderThreshold?.message ?? 'Listed under low stock when total available falls to this.'
                }
              />
              {errors.root?.message && <Alert severity="error">{errors.root.message}</Alert>}
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" loading={formState.isSubmitting}>
            {product ? 'Save' : 'Create'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** Create a warehouse, or edit one (If-Match). The code can't change after creation. */
export function WarehouseDialog({
  warehouse,
  onClose,
  onDone,
}: {
  warehouse?: Warehouse | undefined;
  onClose: () => void;
  onDone: (outcome: Outcome) => void;
}) {
  const change = useCatalogChange();
  const { register, handleSubmit, setError, formState } = useForm<WarehouseForm>({
    resolver: zodResolver(warehouseSchema),
    defaultValues: { code: warehouse?.code ?? '', name: warehouse?.name ?? '', location: warehouse?.location ?? '' },
  });
  const errors = formState.errors;

  const submit = handleSubmit(async (form) => {
    const common = { name: form.name, location: orNull(form.location) };
    try {
      if (warehouse) await change.mutateAsync({ kind: 'update-warehouse', warehouse, body: common });
      else await change.mutateAsync({ kind: 'create-warehouse', body: { ...common, code: form.code } });
      onDone({
        severity: 'success',
        message: warehouse ? `${warehouse.code} was saved.` : `${form.code} was created.`,
      });
    } catch (error) {
      if (isConcurrencyConflict(error)) {
        onDone(staleOutcome('warehouse'));
        return;
      }
      const field = fieldFor(error);
      if (field && field in form) setError(field as keyof WarehouseForm, { message: inventoryMessage(error) });
      else setError('root', { message: inventoryMessage(error) });
    }
  });

  return (
    <Dialog open onClose={onClose} aria-labelledby="warehouse-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="warehouse-title">{warehouse ? `Edit ${warehouse.code}` : 'New warehouse'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField
              {...register('code')}
              label="Code"
              required
              disabled={warehouse !== undefined}
              error={errors.code !== undefined}
              helperText={errors.code?.message ?? (warehouse ? "The code can't change." : 'e.g. WH-PUN')}
            />
            <TextField
              {...register('name')}
              label="Name"
              required
              error={errors.name !== undefined}
              helperText={errors.name?.message}
            />
            <TextField
              {...register('location')}
              label="Location (optional)"
              error={errors.location !== undefined}
              helperText={errors.location?.message}
            />
            {errors.root?.message && <Alert severity="error">{errors.root.message}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" loading={formState.isSubmitting}>
            {warehouse ? 'Save' : 'Create'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
