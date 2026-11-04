import { Button, MenuItem, Stack, Tab, Tabs, TextField, Typography } from '@mui/material';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import { incidentPath } from '../../auth/accountRouting';
import { useUrlState } from '../inventory/urlState';
import { IncidentGrid } from './parts';
import { ReportIncidentDialog } from './ReportIncidentDialog';
import { priorityLabels, statusLabels, useIncidents, type IncidentPriority, type IncidentStatus } from './queries';

const views = {
  all: 'All I can see',
  mine: 'Reported by me',
  assigned: 'Assigned to me',
  unassigned: 'Unassigned',
  overdue: 'Overdue',
} as const;
type View = keyof typeof views;

const isView = (value: string | undefined): value is View => value !== undefined && value in views;

/**
 * Incidents: everything you may see (your own, yours to work, or all for support), newest first. The view, status
 * and priority live in the URL, like the inventory lists. Anyone can report one from here.
 */
export function IncidentsPage() {
  const navigate = useNavigate();
  const { page, pageSize, get, setFilters } = useUrlState();
  const requested = get('view');
  const view: View = isView(requested) ? requested : 'all';
  const status = get('status') as IncidentStatus | undefined;
  const priority = get('priority') as IncidentPriority | undefined;
  const [reporting, setReporting] = useState(false);

  const incidents = useIncidents({
    status,
    priority,
    reportedByMe: view === 'mine' || undefined,
    assignedToMe: view === 'assigned' || undefined,
    unassigned: view === 'unassigned' || undefined,
    overdue: view === 'overdue' || undefined,
    page,
    pageSize,
  });

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography variant="h4" component="h1">
          Incidents
        </Typography>
        <Button
          variant="contained"
          onClick={() => {
            setReporting(true);
          }}
        >
          Report an incident
        </Button>
      </Stack>

      <Tabs
        value={view}
        onChange={(_, next: View) => {
          setFilters({ view: next === 'all' ? undefined : next });
        }}
        aria-label="Which incidents"
        variant="scrollable"
      >
        {(Object.keys(views) as View[]).map((key) => (
          <Tab key={key} value={key} label={views[key]} />
        ))}
      </Tabs>

      <Stack direction="row" spacing={2} sx={{ flexWrap: 'wrap', rowGap: 2 }}>
        <TextField
          select
          size="small"
          label="Status"
          value={status ?? ''}
          onChange={(event) => {
            setFilters({ status: event.target.value || undefined });
          }}
          sx={{ minWidth: 180 }}
        >
          <MenuItem value="">Any status</MenuItem>
          {(Object.keys(statusLabels) as IncidentStatus[]).map((s) => (
            <MenuItem key={s} value={s}>
              {statusLabels[s]}
            </MenuItem>
          ))}
        </TextField>
        <TextField
          select
          size="small"
          label="Priority"
          value={priority ?? ''}
          onChange={(event) => {
            setFilters({ priority: event.target.value || undefined });
          }}
          sx={{ minWidth: 180 }}
        >
          <MenuItem value="">Any priority</MenuItem>
          {(Object.keys(priorityLabels) as IncidentPriority[]).map((p) => (
            <MenuItem key={p} value={p}>
              {priorityLabels[p]}
            </MenuItem>
          ))}
        </TextField>
      </Stack>

      <IncidentGrid label="Incidents" query={incidents} empty="No incidents here." />

      {reporting && (
        <ReportIncidentDialog
          onClose={() => {
            setReporting(false);
          }}
          onReported={(incident) => {
            setReporting(false);
            void navigate(incidentPath(incident.id));
          }}
        />
      )}
    </Stack>
  );
}
