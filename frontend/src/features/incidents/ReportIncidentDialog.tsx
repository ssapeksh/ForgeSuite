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
import { z } from 'zod';
import { PageLoading } from '../../layout/PageLoading';
import { incidentMessage, useReportIncident } from './commands';
import { priorityLabels, useIncidentCategories, type Incident, type IncidentPriority } from './queries';

const priorities = Object.keys(priorityLabels) as IncidentPriority[];

// The API's rules (ReportIncidentDto): title 3–200, description 1–4000, a category; priority defaults to P3.
const reportSchema = z.object({
  title: z.string().trim().min(3, 'At least 3 characters.').max(200, 'Keep it to 200 characters.'),
  description: z.string().trim().min(1, 'Say what is happening.').max(4000, 'Keep it to 4000 characters.'),
  categoryId: z.string().min(1, 'Choose a category.'),
  priority: z.enum(priorities as [IncidentPriority, ...IncidentPriority[]]),
});
type ReportForm = z.infer<typeof reportSchema>;

/** Report an incident (anyone with an active account). The SLA deadlines are set by the server from the policy. */
export function ReportIncidentDialog({
  onClose,
  onReported,
}: {
  onClose: () => void;
  onReported: (incident: Incident) => void;
}) {
  const report = useReportIncident();
  const categories = useIncidentCategories();
  const { control, register, handleSubmit, setError, formState } = useForm<ReportForm>({
    resolver: zodResolver(reportSchema),
    defaultValues: { title: '', description: '', categoryId: '', priority: 'P3Medium' },
  });
  const errors = formState.errors;

  const submit = handleSubmit(async (form) => {
    try {
      const incident = await report.mutateAsync({
        title: form.title,
        description: form.description,
        categoryId: Number(form.categoryId),
        priority: form.priority,
      });
      onReported(incident);
    } catch (error) {
      setError('root', { message: incidentMessage(error) });
    }
  });

  return (
    <Dialog open onClose={onClose} aria-labelledby="report-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="report-title">Report an incident</DialogTitle>
        <DialogContent>
          {categories.isPending ? (
            <PageLoading label="Loading categories" />
          ) : (
            <Stack spacing={2} sx={{ pt: 1 }}>
              <TextField
                {...register('title')}
                label="What's wrong?"
                required
                error={errors.title !== undefined}
                helperText={errors.title?.message ?? 'e.g. Checkout fails with error 502'}
              />
              <TextField
                {...register('description')}
                label="Details"
                required
                multiline
                minRows={3}
                error={errors.description !== undefined}
                helperText={errors.description?.message ?? 'When it started, who is affected, what you tried.'}
              />
              <Controller
                control={control}
                name="categoryId"
                render={({ field }) => (
                  <TextField
                    {...field}
                    select
                    label="Category"
                    required
                    error={errors.categoryId !== undefined}
                    helperText={errors.categoryId?.message}
                  >
                    {(categories.data ?? [])
                      .filter((c) => c.isActive)
                      .map((c) => (
                        <MenuItem key={c.id} value={String(c.id)}>
                          {c.name}
                        </MenuItem>
                      ))}
                  </TextField>
                )}
              />
              <Controller
                control={control}
                name="priority"
                render={({ field }) => (
                  <TextField {...field} select label="Priority" helperText="Not sure? Leave P3; support can change it.">
                    {priorities.map((p) => (
                      <MenuItem key={p} value={p}>
                        {priorityLabels[p]}
                      </MenuItem>
                    ))}
                  </TextField>
                )}
              />
              {errors.root && <Alert severity="error">{errors.root.message}</Alert>}
            </Stack>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>
            Report
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
