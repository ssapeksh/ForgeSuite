import { Box, Link, Stack, Tab, Tabs, Typography } from '@mui/material';
import { DataGrid, type GridColDef } from '@mui/x-data-grid';
import { useMemo } from 'react';
import { Link as RouterLink, useNavigate, useSearchParams } from 'react-router';
import { paths, userPath } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { isUserTab, primaryPositions, userTabs, usersOnTab, type UserTab } from './logic';
import { useActiveAssignments, useAllUsers, type User } from './queries';
import { StatusChip } from './StatusChip';

type Row = User & { primaryPosition: string | null };

/**
 * Admin › Users (P6-4a): accounts that have been decided, Active or Deactivated, with their primary position. The tab
 * lives in the URL (?tab=deactivated). New registrations are decided on their own page (decision 2a). A row opens the
 * user's page.
 */
export function UsersPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const tabParam = searchParams.get('tab');
  const tab: UserTab = isUserTab(tabParam) ? tabParam : 'active';
  const users = useAllUsers();
  const assignments = useActiveAssignments();
  const navigate = useNavigate();

  const rows = useMemo<Row[]>(() => {
    const primary = primaryPositions(assignments.data ?? []);
    return usersOnTab(users.data ?? [], tab).map((u) => ({ ...u, primaryPosition: primary.get(u.id) ?? null }));
  }, [users.data, assignments.data, tab]);

  const columns = useMemo<GridColDef<Row>[]>(
    () => [
      { field: 'displayName', headerName: 'Name', flex: 1, minWidth: 160 },
      { field: 'email', headerName: 'Email', flex: 1, minWidth: 200 },
      {
        field: 'status',
        headerName: 'Status',
        width: 130,
        renderCell: ({ row }) => <StatusChip status={row.status} />,
      },
      {
        field: 'primaryPosition',
        headerName: 'Primary position',
        flex: 1.2,
        minWidth: 200,
        valueFormatter: (value: string | null) => value ?? 'None',
      },
      {
        field: 'lastSeenAtUtc',
        headerName: 'Last seen',
        type: 'dateTime',
        width: 190,
        valueGetter: (value: string | null) => (value ? new Date(value) : null),
      },
    ],
    [],
  );

  const error = users.error ?? assignments.error;

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Users
      </Typography>
      <Typography color="text.secondary">
        New accounts are approved or rejected under{' '}
        <Link component={RouterLink} to={paths.registrations}>
          Registrations
        </Link>
        . Roles are managed in Keycloak.
      </Typography>

      <Tabs
        value={tab}
        onChange={(_, next: UserTab) => {
          setSearchParams(next === 'active' ? {} : { tab: next });
        }}
        aria-label="Which users"
      >
        {(Object.keys(userTabs) as UserTab[]).map((key) => (
          <Tab key={key} value={key} label={userTabs[key]} />
        ))}
      </Tabs>

      {error ? (
        <ErrorPanel
          error={error}
          onRetry={() => {
            void users.refetch();
            void assignments.refetch();
          }}
        />
      ) : (
        <Box sx={{ width: '100%' }}>
          <DataGrid
            label="Users"
            rows={rows}
            columns={columns}
            loading={users.isPending || assignments.isPending}
            autoHeight
            disableRowSelectionOnClick
            showToolbar
            onRowClick={({ row }: { row: Row }) => void navigate(userPath(row.id))}
            sx={{ '& .MuiDataGrid-row': { cursor: 'pointer' } }}
            initialState={{ pagination: { paginationModel: { pageSize: 25 } } }}
            pageSizeOptions={[10, 25, 50]}
            localeText={{ noRowsLabel: 'No users here.' }}
          />
        </Box>
      )}
    </Stack>
  );
}
