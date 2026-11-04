import { MenuItem, Stack, TextField, Typography } from '@mui/material';
import { useUrlState } from '../inventory/urlState';
import { IncidentGrid } from './parts';
import { useIncidentQueue } from './queries';

/** Support's queue: open incidents past a deadline they haven't met, most overdue first (P3-2). */
export function OverduePage() {
  const { page, pageSize } = useUrlState();
  const queue = useIncidentQueue('overdue', { page, pageSize });
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Overdue incidents
      </Typography>
      <IncidentGrid label="Overdue incidents" query={queue} empty="Nothing is overdue." />
    </Stack>
  );
}

const windows = [
  { minutes: 30, label: 'Next 30 minutes' },
  { minutes: 60, label: 'Next hour' },
  { minutes: 240, label: 'Next 4 hours' },
  { minutes: 1440, label: 'Next 24 hours' },
] as const;

/** Deadlines coming up: open incidents with an unmet deadline in the chosen window, nearest first (P3-2). */
export function ApproachingPage() {
  const { page, pageSize, get, setFilters } = useUrlState();
  const requested = Number(get('within'));
  const within = windows.some((w) => w.minutes === requested) ? requested : 60;
  const queue = useIncidentQueue('approaching', { page, pageSize }, within);
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Deadlines coming up
      </Typography>
      <TextField
        select
        size="small"
        label="Window"
        value={within}
        onChange={(event) => {
          setFilters({ within: event.target.value });
        }}
        sx={{ maxWidth: 220 }}
      >
        {windows.map((w) => (
          <MenuItem key={w.minutes} value={w.minutes}>
            {w.label}
          </MenuItem>
        ))}
      </TextField>
      <IncidentGrid label="Incidents with a deadline coming up" query={queue} empty="No deadlines in this window." />
    </Stack>
  );
}

/** Incidents escalated to a position you hold (P3-2): the manager's view up the reporting line. */
export function EscalatedToMePage() {
  const { page, pageSize } = useUrlState();
  const queue = useIncidentQueue('escalated', { page, pageSize });
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Escalated to me
      </Typography>
      <Typography color="text.secondary">
        Incidents that missed (or are about to miss) their SLA and were escalated to a position you hold.
      </Typography>
      <IncidentGrid label="Incidents escalated to me" query={queue} empty="Nothing has been escalated to you." />
    </Stack>
  );
}
