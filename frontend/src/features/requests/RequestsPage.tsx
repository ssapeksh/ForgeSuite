import { Button, Chip, Link, MenuItem, Stack, Tab, Tabs, TextField, Typography } from '@mui/material';
import type { GridColDef } from '@mui/x-data-grid';
import { useMemo } from 'react';
import { Link as RouterLink, useNavigate } from 'react-router';
import { newRequestPath, requestPath } from '../../auth/accountRouting';
import { PagedGrid } from '../inventory/shared';
import { formatDateTime, useUrlState } from '../inventory/urlState';
import {
  currentStep,
  priorityLabels,
  statusColors,
  statusLabels,
  useRequests,
  type Request,
  type RequestStatus,
  type RequestView,
} from './queries';

const views: Record<RequestView, string> = {
  all: 'All I can see',
  mine: 'Mine',
  awaiting: 'Waiting for me',
};

const isView = (value: string | undefined): value is RequestView => value !== undefined && value in views;

/**
 * Requests (P6-1): what you may see (ADR-013: your own, routed to your positions, decided by you; admins all), your own,
 * or what waits for your decision. The view, status and page live in the URL, like the inventory and incident lists.
 */
export function RequestsPage() {
  const navigate = useNavigate();
  const { page, pageSize, get, setFilters } = useUrlState();
  const requested = get('view');
  const view: RequestView = isView(requested) ? requested : 'all';
  const status = view === 'awaiting' ? undefined : (get('status') as RequestStatus | undefined);
  const requests = useRequests({ view, status, page, pageSize });

  const columns = useMemo<GridColDef<Request>[]>(
    () => [
      {
        field: 'title',
        headerName: 'Title',
        flex: 1,
        minWidth: 220,
        renderCell: ({ row }) => (
          <Link component={RouterLink} to={requestPath(row.id)}>
            {row.title}
          </Link>
        ),
      },
      { field: 'requestTypeCode', headerName: 'Type', width: 110 },
      {
        field: 'status',
        headerName: 'Status',
        width: 160,
        renderCell: ({ row }) => (
          <Chip size="small" label={statusLabels[row.status]} color={statusColors[row.status]} />
        ),
      },
      {
        field: 'priority',
        headerName: 'Priority',
        width: 100,
        valueFormatter: (value: Request['priority']) => priorityLabels[value ?? 'Normal'],
      },
      {
        field: 'createdByName',
        headerName: 'Raised by',
        width: 170,
        valueFormatter: (value: string | null | undefined) => value ?? '—',
      },
      {
        field: 'waitingFor',
        headerName: 'Waiting for',
        width: 190,
        sortable: false,
        valueGetter: (_value: unknown, row: Request) => currentStep(row)?.approverPositionTitle ?? '—',
      },
      {
        field: 'createdAtUtc',
        headerName: 'Raised',
        width: 170,
        valueFormatter: (value: string) => formatDateTime(value),
      },
    ],
    [],
  );

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography variant="h4" component="h1">
          Requests
        </Typography>
        <Button variant="contained" component={RouterLink} to={newRequestPath}>
          New request
        </Button>
      </Stack>

      <Tabs
        value={view}
        onChange={(_, next: RequestView) => {
          setFilters({ view: next === 'all' ? undefined : next, status: next === 'awaiting' ? undefined : status });
        }}
        aria-label="Which requests"
        variant="scrollable"
      >
        {(Object.keys(views) as RequestView[]).map((key) => (
          <Tab key={key} value={key} label={views[key]} />
        ))}
      </Tabs>

      {view !== 'awaiting' && (
        <TextField
          select
          size="small"
          label="Status"
          value={status ?? ''}
          onChange={(event) => {
            setFilters({ status: event.target.value || undefined });
          }}
          sx={{ minWidth: 200, alignSelf: 'flex-start' }}
        >
          <MenuItem value="">Any status</MenuItem>
          {(Object.keys(statusLabels) as RequestStatus[]).map((s) => (
            <MenuItem key={s} value={s}>
              {statusLabels[s]}
            </MenuItem>
          ))}
        </TextField>
      )}

      <PagedGrid
        label="Requests"
        query={requests}
        columns={columns}
        empty={view === 'awaiting' ? 'Nothing is waiting for your decision.' : 'No requests here.'}
        onRowClick={(row) => {
          void navigate(requestPath(row.id));
        }}
      />
    </Stack>
  );
}
