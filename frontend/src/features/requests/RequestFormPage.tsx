import { zodResolver } from '@hookform/resolvers/zod';
import DeleteOutlineIcon from '@mui/icons-material/DeleteOutlined';
import {
  Alert,
  Button,
  Card,
  CardContent,
  IconButton,
  Link,
  MenuItem,
  Stack,
  TextField,
  Typography,
} from '@mui/material';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { Controller, useFieldArray, useForm, useWatch } from 'react-hook-form';
import { Link as RouterLink, useNavigate, useParams } from 'react-router';
import { unwrap } from '../../api/client';
import { useApi } from '../../api/apiContext';
import { ApiError, isConcurrencyConflict } from '../../api/problem';
import { paths, requestPath } from '../../auth/accountRouting';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { PageLoading } from '../../layout/PageLoading';
import { ProductPicker } from '../inventory/ProductPicker';
import { useWarehouses } from '../inventory/queries';
import type { Outcome } from '../inventory/shared';
import { formatQuantity } from '../inventory/urlState';
import { requestMessage, useSaveRequest } from './commands';
import {
  priorityLabels,
  useRequest,
  useRequestLines,
  useRequestTypes,
  type Request,
  type RequestLine,
  type RequestPriority,
} from './queries';
import { emptyLine, linePath, maxLines, placeErrors, requestSchema, toBody, type RequestForm } from './requestForm';

/** A new request (P6-2): starts as a draft; "Save and submit" sends it for approval straight away. */
export function NewRequestPage() {
  return <RequestFormView existing={undefined} existingLines={[]} onReload={undefined} />;
}

/** Edit a draft: only its creator, only while it's a draft (the API says the same: 403/409). */
export function EditRequestPage() {
  const { id = '' } = useParams();
  const { data: me } = useMe();
  const request = useRequest(id);
  const lines = useRequestLines(id);
  const [version, setVersion] = useState(0);

  if (request.isPending || lines.isPending || !me) return <PageLoading label="Loading the request" />;
  if (request.isError) return <ErrorPanel error={request.error} onRetry={() => void request.refetch()} />;
  if (lines.isError) return <ErrorPanel error={lines.error} onRetry={() => void lines.refetch()} />;

  const draft = request.data;
  if (draft.status !== 'Draft' || draft.createdBy !== me.id)
    return (
      <Stack spacing={2}>
        <Typography variant="h4" component="h1">
          This request can't be edited
        </Typography>
        <Typography>Only its creator can edit a request, and only while it's a draft.</Typography>
        <Link component={RouterLink} to={requestPath(draft.id)}>
          Back to the request
        </Link>
      </Stack>
    );

  return (
    <RequestFormView
      key={`${draft.eTag}-${String(version)}`} // a reload starts the form again from what's saved now
      existing={draft}
      existingLines={lines.data}
      onReload={async () => {
        await Promise.all([request.refetch(), lines.refetch()]);
        setVersion((v) => v + 1);
      }}
    />
  );
}

function defaultsFrom(existing: Request | undefined, lines: RequestLine[]): RequestForm {
  return {
    title: existing?.title ?? '',
    description: existing?.description ?? '',
    requestTypeCode: existing?.requestTypeCode ?? 'GENERAL',
    priority: existing?.priority ?? 'Normal',
    amount: existing?.amount === null || existing?.amount === undefined ? '' : String(existing.amount),
    assignmentId: '',
    lines: lines.map((line) => ({
      product: {
        id: line.productId,
        sku: line.sku ?? 'Unknown',
        name: line.productName ?? '',
        unitOfMeasureCode: line.unitCode ?? '',
        isActive: line.productIsActive ?? false,
      },
      warehouseId: line.warehouseId,
      quantity: String(line.quantity),
    })),
  };
}

function RequestFormView({
  existing,
  existingLines,
  onReload,
}: {
  existing: Request | undefined;
  existingLines: RequestLine[];
  onReload: (() => Promise<void>) | undefined;
}) {
  const navigate = useNavigate();
  const { data: me } = useMe();
  const types = useRequestTypes();
  const warehouses = useWarehouses();
  const save = useSaveRequest(existing);
  const [stale, setStale] = useState(false);
  const { control, register, handleSubmit, setError, formState } = useForm<RequestForm>({
    resolver: zodResolver(requestSchema),
    defaultValues: defaultsFrom(existing, existingLines),
  });
  const lines = useFieldArray({ control, name: 'lines' });
  const typeCode = useWatch({ control, name: 'requestTypeCode' });
  const requiresStock = types.data?.find((t) => t.code === typeCode)?.requiresStock ?? false;
  const myPositions = me?.assignments ?? [];

  const onSave = (submit: boolean) =>
    handleSubmit(async (form) => {
      setStale(false);
      try {
        const result = await save.mutateAsync({
          body: toBody(form, requiresStock),
          assignmentId: form.assignmentId === '' ? null : Number(form.assignmentId),
          submit,
        });
        const outcome: Outcome = !submit
          ? { severity: 'success', message: existing ? 'Draft saved.' : 'Draft created.' }
          : result.submitError
            ? {
                severity: 'warning',
                message: `Saved as a draft, but it couldn't be submitted: ${requestMessage(result.submitError)}`,
              }
            : { severity: 'success', message: 'Submitted for approval.' };
        await navigate(requestPath(result.saved.id), { state: { outcome } });
      } catch (error) {
        if (isConcurrencyConflict(error) || (error instanceof ApiError && error.code === 'request.not_draft')) {
          setStale(true);
          return;
        }
        for (const { place, message } of placeErrors(error)) setError(place, { message });
      }
    });

  if (types.isError) return <ErrorPanel error={types.error} onRetry={() => void types.refetch()} />;
  if (types.isPending) return <PageLoading label="Loading the form" />;

  const activeWarehouses = (warehouses.data ?? []).filter((w) => w.isActive);
  const removedLines = !requiresStock && lines.fields.length > 0;

  return (
    <Stack component="form" noValidate spacing={3} onSubmit={(event) => void onSave(false)(event)}>
      <Link component={RouterLink} to={existing ? requestPath(existing.id) : paths.requests}>
        ← {existing ? 'Back to the request' : 'All requests'}
      </Link>
      <Typography variant="h4" component="h1">
        {existing ? 'Edit draft' : 'New request'}
      </Typography>

      {stale && (
        <Alert
          severity="warning"
          action={
            onReload && (
              <Button color="inherit" size="small" onClick={() => void onReload()}>
                Reload
              </Button>
            )
          }
        >
          Someone else changed this draft (or submitted it) while you were editing. Nothing was overwritten: reload to
          see it as it is now.
        </Alert>
      )}
      {formState.errors.root && <Alert severity="error">{formState.errors.root.message}</Alert>}

      <TextField
        label="Title"
        required
        {...register('title')}
        error={formState.errors.title !== undefined}
        helperText={formState.errors.title?.message}
      />
      <TextField
        label="Description"
        required
        multiline
        minRows={3}
        {...register('description')}
        error={formState.errors.description !== undefined}
        helperText={formState.errors.description?.message}
      />
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2}>
        <Controller
          control={control}
          name="requestTypeCode"
          render={({ field, fieldState }) => (
            <TextField
              select
              label="Type"
              {...field}
              error={fieldState.error !== undefined}
              helperText={fieldState.error?.message}
              sx={{ minWidth: 200 }}
            >
              {types.data.map((t) => (
                <MenuItem key={t.code} value={t.code}>
                  {t.name}
                </MenuItem>
              ))}
            </TextField>
          )}
        />
        <Controller
          control={control}
          name="priority"
          render={({ field }) => (
            <TextField select label="Priority" {...field} sx={{ minWidth: 160 }}>
              {(Object.keys(priorityLabels) as RequestPriority[]).map((p) => (
                <MenuItem key={p} value={p}>
                  {priorityLabels[p]}
                </MenuItem>
              ))}
            </TextField>
          )}
        />
        <TextField
          label="Amount (optional)"
          {...register('amount')}
          error={formState.errors.amount !== undefined}
          helperText={formState.errors.amount?.message}
          slotProps={{ htmlInput: { inputMode: 'decimal' } }}
        />
      </Stack>

      {!existing && myPositions.length > 1 && (
        <Controller
          control={control}
          name="assignmentId"
          render={({ field }) => (
            <TextField
              select
              label="Raised as"
              {...field}
              helperText="The position whose reporting line approves it."
              sx={{ maxWidth: 420 }}
            >
              <MenuItem value="">My primary position</MenuItem>
              {myPositions.map((a) => (
                <MenuItem key={a.assignmentId} value={String(a.assignmentId)}>
                  {a.positionTitle} · {a.departmentName}
                </MenuItem>
              ))}
            </TextField>
          )}
        />
      )}

      {requiresStock && (
        <Card variant="outlined">
          <CardContent>
            <Stack spacing={2}>
              <Typography variant="h6" component="h2">
                Stock needed
              </Typography>
              {lines.fields.length === 0 && (
                <Typography color="text.secondary">
                  Add at least one line before submitting. The stock is reserved when the request is finally approved.
                </Typography>
              )}
              {lines.fields.map((field, index) => (
                <Stack
                  key={field.id}
                  direction={{ xs: 'column', md: 'row' }}
                  spacing={2}
                  role="group"
                  aria-label={`Line ${String(index + 1)}`}
                  sx={{ alignItems: { md: 'flex-start' } }}
                >
                  <Stack sx={{ flex: 2, minWidth: 240 }}>
                    <Controller
                      control={control}
                      name={linePath(index, 'product')}
                      render={({ field: product, fieldState }) => (
                        <ProductPicker
                          value={product.value}
                          onChange={product.onChange}
                          error={fieldState.error?.message}
                        />
                      )}
                    />
                  </Stack>
                  <Controller
                    control={control}
                    name={linePath(index, 'warehouseId')}
                    render={({ field: warehouse, fieldState }) => (
                      <TextField
                        select
                        label="Warehouse"
                        required
                        {...warehouse}
                        error={fieldState.error !== undefined}
                        helperText={fieldState.error?.message}
                        sx={{ flex: 1, minWidth: 180 }}
                      >
                        {activeWarehouses.map((w) => (
                          <MenuItem key={w.id} value={w.id}>
                            {w.code} · {w.name}
                          </MenuItem>
                        ))}
                        {/* a warehouse closed since the draft was saved: shown, so the line still reads right */}
                        {warehouse.value &&
                          !activeWarehouses.some((w) => w.id === warehouse.value) &&
                          (warehouses.data ?? [])
                            .filter((w) => w.id === warehouse.value)
                            .map((w) => (
                              <MenuItem key={w.id} value={w.id}>
                                {w.code} · {w.name} (closed)
                              </MenuItem>
                            ))}
                      </TextField>
                    )}
                  />
                  <Stack sx={{ flex: 1, minWidth: 140 }}>
                    <TextField
                      label="Quantity"
                      required
                      {...register(linePath(index, 'quantity'))}
                      error={formState.errors.lines?.[index]?.quantity !== undefined}
                      helperText={formState.errors.lines?.[index]?.quantity?.message}
                      slotProps={{ htmlInput: { inputMode: 'decimal' } }}
                    />
                    <Availability control={control} index={index} />
                  </Stack>
                  <IconButton
                    aria-label={`Remove line ${String(index + 1)}`}
                    onClick={() => {
                      lines.remove(index);
                    }}
                  >
                    <DeleteOutlineIcon />
                  </IconButton>
                </Stack>
              ))}
              {formState.errors.lines?.root?.message && (
                <Alert severity="error">{formState.errors.lines.root.message}</Alert>
              )}
              <Button
                variant="outlined"
                sx={{ alignSelf: 'flex-start' }}
                disabled={lines.fields.length >= maxLines}
                onClick={() => {
                  lines.append(emptyLine());
                }}
              >
                Add a line
              </Button>
            </Stack>
          </CardContent>
        </Card>
      )}
      {removedLines && (
        <Alert severity="warning">
          This type doesn't take stock lines: the {lines.fields.length} line(s) above will be removed when you save.
        </Alert>
      )}

      <Stack direction="row" spacing={1}>
        <Button type="submit" variant="outlined" disabled={formState.isSubmitting}>
          Save draft
        </Button>
        <Button variant="contained" disabled={formState.isSubmitting} onClick={(event) => void onSave(true)(event)}>
          Save and submit
        </Button>
      </Stack>
    </Stack>
  );
}

/**
 * What's available for a line right now (P6-2 decision 5a): a hint, not a promise. Approval decides, all lines at once,
 * and other requests may take the stock meanwhile; so it never blocks saving.
 */
function Availability({
  control,
  index,
}: {
  control: ReturnType<typeof useForm<RequestForm>>['control'];
  index: number;
}) {
  const api = useApi();
  const product = useWatch({ control, name: linePath(index, 'product') });
  const warehouseId = useWatch({ control, name: linePath(index, 'warehouseId') });
  const productId = product?.id;
  const available = useQuery({
    queryKey: ['inventory', 'available', productId, warehouseId] as const,
    queryFn: async () => {
      const page = await unwrap(
        api.GET('/api/inventory/balances', {
          params: { query: { productId: productId ?? '', warehouseId, page: 1, pageSize: 1 } },
        }),
      );
      return page.items[0]?.quantityAvailable ?? 0;
    },
    enabled: Boolean(productId && warehouseId),
    staleTime: 15_000,
  });

  if (!productId || !warehouseId || available.data === undefined) return null;
  return (
    <Typography variant="caption" color="text.secondary" sx={{ mt: 0.5 }}>
      {formatQuantity(available.data)} {product.unitOfMeasureCode} available now
    </Typography>
  );
}
