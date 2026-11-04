import { Chip, Link, type ChipProps } from '@mui/material';
import type { GridColDef } from '@mui/x-data-grid';
import type { UseQueryResult } from '@tanstack/react-query';
import { useMemo } from 'react';
import { Link as RouterLink, useNavigate } from 'react-router';
import { incidentPath } from '../../auth/accountRouting';
import { PagedGrid } from '../inventory/shared';
import { formatDateTime } from '../inventory/urlState';
import { priorityLabels, statusLabels, type Incident } from './queries';
import { slaLabel, slaState, type SlaState } from './sla';
import { useNow } from './useNow';

const colours: Record<SlaState['kind'], ChipProps['color']> = {
  none: 'default',
  met: 'success',
  missed: 'error',
  onTrack: 'success',
  atRisk: 'warning',
  overdue: 'error',
};

/** The SLA at a glance (P3-3 decision 4a): on track, at risk (≥ 80 % of the time used), overdue, met, missed, none. */
export function SlaBadge({ incident, now }: { incident: Incident; now: Date }) {
  const state = slaState(incident, now);
  return (
    <Chip
      size="small"
      label={slaLabel(state, now)}
      color={colours[state.kind]}
      variant={state.kind === 'overdue' || state.kind === 'missed' ? 'filled' : 'outlined'}
    />
  );
}

export function PriorityChip({ priority }: { priority: Incident['priority'] }) {
  const color: ChipProps['color'] = priority === 'P1Critical' ? 'error' : priority === 'P2High' ? 'warning' : 'default';
  return <Chip size="small" label={priorityLabels[priority]} color={color} variant="outlined" />;
}

interface Page<T> {
  items: T[];
  totalCount: number;
}

/** A server-paged grid of incidents; a row opens the incident. Used by the list and the three queues. */
export function IncidentGrid({
  label,
  query,
  empty,
}: {
  label: string;
  query: UseQueryResult<Page<Incident>>;
  empty: string;
}) {
  const navigate = useNavigate();
  const now = useNow();
  const columns = useMemo<GridColDef<Incident>[]>(
    () => [
      {
        field: 'number',
        headerName: 'Number',
        width: 110,
        renderCell: ({ row }) => (
          <Link component={RouterLink} to={incidentPath(row.id)}>
            {row.number}
          </Link>
        ),
      },
      { field: 'title', headerName: 'Title', flex: 1, minWidth: 200 },
      {
        field: 'priority',
        headerName: 'Priority',
        width: 130,
        renderCell: ({ row }) => <PriorityChip priority={row.priority} />,
      },
      {
        field: 'status',
        headerName: 'Status',
        width: 120,
        valueFormatter: (value: Incident['status']) => statusLabels[value],
      },
      {
        field: 'assigneeName',
        headerName: 'Assignee',
        width: 190,
        valueFormatter: (value: string | null) => value ?? 'Unassigned',
      },
      {
        field: 'sla',
        headerName: 'SLA',
        width: 300,
        sortable: false,
        renderCell: ({ row }) => <SlaBadge incident={row} now={now} />,
      },
      {
        field: 'createdAtUtc',
        headerName: 'Reported',
        width: 170,
        valueFormatter: (value: string) => formatDateTime(value),
      },
    ],
    [now],
  );

  return (
    <PagedGrid
      label={label}
      query={query}
      columns={columns}
      empty={empty}
      onRowClick={(row) => {
        void navigate(incidentPath(row.id));
      }}
    />
  );
}
