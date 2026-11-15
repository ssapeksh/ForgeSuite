import Add from '@mui/icons-material/Add';
import ArrowDownward from '@mui/icons-material/ArrowDownward';
import ArrowUpward from '@mui/icons-material/ArrowUpward';
import DeleteOutlined from '@mui/icons-material/DeleteOutlined';
import { zodResolver } from '@hookform/resolvers/zod';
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
  Tooltip,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { Controller, useFieldArray, useForm, useWatch, type Control } from 'react-hook-form';
import { Link as RouterLink, useNavigate, useParams } from 'react-router';
import { isConcurrencyConflict } from '../../../api/problem';
import { flowPath, paths } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import {
  emptyStep,
  flowSchema,
  fromFlow,
  kindLabels,
  maxSteps,
  placeErrors,
  stepPath,
  toSteps,
  type ApproverKind,
  type Flow,
  type FlowForm,
} from './flowForm';
import type { Outcome } from './FlowPages';
import { usePositionChoices, type PositionChoice } from './names';
import { useCreateFlow, useFlow, useUpdateFlow } from './queries';

/** New flow (P6-5a): key, name, steps. */
export function NewFlowPage() {
  return <FlowEditor />;
}

/** Edit the current version: saving adds the next one, on top of the version shown (If-Match). */
export function EditFlowPage() {
  const { key = '' } = useParams();
  const flow = useFlow(key);
  if (flow.isPending) return <PageLoading label="Loading the flow" />;
  if (flow.isError) return <ErrorPanel error={flow.error} onRetry={() => void flow.refetch()} />;
  // Remount on a new version (after Reload), so the form starts from what's saved now.
  return <FlowEditor key={flow.data.eTag} flow={flow.data} onReload={() => void flow.refetch()} />;
}

function FlowEditor({ flow, onReload }: { flow?: Flow; onReload?: () => void }) {
  const creating = flow === undefined;
  const navigate = useNavigate();
  const create = useCreateFlow();
  const update = useUpdateFlow();
  const [stale, setStale] = useState(false);
  const { control, register, handleSubmit, setError, getValues, formState } = useForm<FlowForm>({
    resolver: zodResolver(flowSchema(creating)),
    defaultValues: flow ? fromFlow(flow) : { key: '', name: '', steps: [{ ...emptyStep(), name: 'Manager approval' }] },
  });
  const steps = useFieldArray({ control, name: 'steps' });

  const save = handleSubmit(async (form) => {
    try {
      const saved = flow
        ? await update.mutateAsync({ flow, body: { name: form.name.trim(), steps: toSteps(form.steps) } })
        : await create.mutateAsync({ key: form.key, name: form.name.trim(), steps: toSteps(form.steps) });
      const outcome: Outcome = {
        severity: 'success',
        message: flow ? `Saved as version ${String(saved.version)}.` : `${saved.name} was created.`,
      };
      void navigate(flowPath(saved.key), { state: { outcome } });
    } catch (error) {
      if (isConcurrencyConflict(error)) {
        setStale(true);
        return;
      }
      for (const { place, message } of placeErrors(error, getValues('steps'))) setError(place, { message });
    }
  });

  const rootError =
    formState.errors.root?.message ?? formState.errors.steps?.root?.message ?? formState.errors.steps?.message;

  return (
    <Stack component="form" noValidate spacing={3} onSubmit={(event) => void save(event)}>
      <Link component={RouterLink} to={flow ? flowPath(flow.key) : paths.approvalFlows} underline="hover">
        ← {flow ? flow.name : 'All approval flows'}
      </Link>
      <Typography variant="h4" component="h1">
        {flow ? `Edit ${flow.name}` : 'New approval flow'}
      </Typography>
      {flow && (
        <Typography color="text.secondary">
          Saving adds version {flow.version + 1}. Requests already submitted keep the steps they were given.
        </Typography>
      )}
      {stale && (
        <Alert
          severity="warning"
          action={
            <Button color="inherit" size="small" onClick={onReload}>
              Reload
            </Button>
          }
        >
          Another administrator saved a newer version while you were editing. Nothing was saved. Reload to see it, then
          make your change again.
        </Alert>
      )}
      {rootError && <Alert severity="error">{rootError}</Alert>}

      <Card variant="outlined">
        <CardContent>
          <Stack spacing={2}>
            {creating && (
              <TextField
                {...register('key')}
                label="Key"
                required
                error={formState.errors.key !== undefined}
                helperText={
                  formState.errors.key?.message ??
                  'Used by rules to point at the flow, e.g. large-purchase. It can’t change later.'
                }
              />
            )}
            <TextField
              {...register('name')}
              label="Name"
              required
              error={formState.errors.name !== undefined}
              helperText={formState.errors.name?.message}
            />
          </Stack>
        </CardContent>
      </Card>

      <Card component="section" aria-labelledby="editor-steps-heading" variant="outlined">
        <CardContent>
          <Typography id="editor-steps-heading" variant="h6" component="h2" gutterBottom>
            Steps
          </Typography>
          <Stack spacing={2}>
            {steps.fields.map((field, index) => (
              <Stack
                key={field.id}
                component="fieldset"
                aria-label={`Step ${String(index + 1)}`}
                direction={{ xs: 'column', md: 'row' }}
                spacing={1}
                sx={{ border: 0, p: 0, m: 0, alignItems: { md: 'flex-start' } }}
              >
                <Typography sx={{ pt: { md: 2 }, minWidth: 24 }}>{index + 1}.</Typography>
                <TextField
                  {...register(stepPath(index, 'name'))}
                  label="Step name"
                  required
                  sx={{ flex: 2 }}
                  error={formState.errors.steps?.[index]?.name !== undefined}
                  helperText={formState.errors.steps?.[index]?.name?.message}
                />
                <Controller
                  control={control}
                  name={stepPath(index, 'kind')}
                  render={({ field: kind, fieldState }) => (
                    <TextField
                      select
                      label="Approver"
                      sx={{ flex: 2 }}
                      value={kind.value}
                      onChange={(event) => {
                        kind.onChange(event.target.value);
                      }}
                      error={fieldState.error !== undefined}
                      helperText={fieldState.error?.message}
                    >
                      {(Object.keys(kindLabels) as ApproverKind[]).map((k) => (
                        <MenuItem key={k} value={k}>
                          {kindLabels[k]}
                        </MenuItem>
                      ))}
                    </TextField>
                  )}
                />
                <StepParameter control={control} index={index} />
                <Stack direction="row" sx={{ pt: { md: 1 } }}>
                  <Tooltip title="Move up">
                    <span>
                      <IconButton
                        aria-label={`Move step ${String(index + 1)} up`}
                        disabled={index === 0}
                        onClick={() => {
                          steps.move(index, index - 1);
                        }}
                      >
                        <ArrowUpward />
                      </IconButton>
                    </span>
                  </Tooltip>
                  <Tooltip title="Move down">
                    <span>
                      <IconButton
                        aria-label={`Move step ${String(index + 1)} down`}
                        disabled={index === steps.fields.length - 1}
                        onClick={() => {
                          steps.move(index, index + 1);
                        }}
                      >
                        <ArrowDownward />
                      </IconButton>
                    </span>
                  </Tooltip>
                  <Tooltip title="Remove">
                    <span>
                      <IconButton
                        aria-label={`Remove step ${String(index + 1)}`}
                        disabled={steps.fields.length === 1}
                        onClick={() => {
                          steps.remove(index);
                        }}
                      >
                        <DeleteOutlined />
                      </IconButton>
                    </span>
                  </Tooltip>
                </Stack>
              </Stack>
            ))}
            <div>
              <Button
                startIcon={<Add />}
                disabled={steps.fields.length >= maxSteps}
                onClick={() => {
                  steps.append(emptyStep());
                }}
              >
                Add step
              </Button>
            </div>
          </Stack>
        </CardContent>
      </Card>

      <Stack direction="row" spacing={1}>
        <Button type="submit" variant="contained" loading={formState.isSubmitting}>
          {flow ? 'Save new version' : 'Create flow'}
        </Button>
        <Button component={RouterLink} to={flow ? flowPath(flow.key) : paths.approvalFlows}>
          Cancel
        </Button>
      </Stack>
    </Stack>
  );
}

/**
 * Active positions, plus the step's current one even when it's inactive, not loaded yet, or gone: a select must always
 * offer its value (MUI warns otherwise), and the admin should see what the step points at now.
 */
function withCurrent(positions: PositionChoice[], value: string): PositionChoice[] {
  const offered = positions.filter((p) => p.isActive || String(p.id) === value);
  if (value === '' || offered.some((p) => String(p.id) === value)) return offered;
  return [{ id: Number(value), label: `Position ${value}`, isActive: true }, ...offered];
}

/** The one parameter the step's kind takes (ADR-010): levels up, a minimum rank, or a position. */
function StepParameter({ control, index }: { control: Control<FlowForm>; index: number }) {
  const kind = useWatch({ control, name: stepPath(index, 'kind') });
  const positions = usePositionChoices();
  const field = kind === 'ReportingLine' ? 'levelsUp' : kind === 'UpToRank' ? 'minRank' : 'positionId';

  return (
    <Controller
      key={field}
      control={control}
      name={stepPath(index, field)}
      render={({ field: input, fieldState }) =>
        kind === 'FixedPosition' ? (
          <TextField
            select
            label="Position"
            required
            sx={{ flex: 3 }}
            value={input.value}
            onChange={input.onChange}
            error={fieldState.error !== undefined}
            helperText={fieldState.error?.message ?? 'Skipped up the chain if it’s vacant when a request is submitted.'}
          >
            {withCurrent(positions, input.value).map((p) => (
              <MenuItem key={p.id} value={String(p.id)}>
                {p.label}
                {!p.isActive && ' (inactive)'}
              </MenuItem>
            ))}
          </TextField>
        ) : (
          <TextField
            label={kind === 'ReportingLine' ? 'Levels up' : 'Minimum rank'}
            required
            type="number"
            sx={{ flex: 1 }}
            value={input.value}
            onChange={input.onChange}
            onBlur={input.onBlur}
            error={fieldState.error !== undefined}
            helperText={fieldState.error?.message}
          />
        )
      }
    />
  );
}
