import { Alert, Box, Button, Chip, Snackbar, Stack, Typography } from '@mui/material';
import { DataGrid, type GridColDef } from '@mui/x-data-grid';
import { useMemo, useState } from 'react';
import { useNavigate } from 'react-router';
import { apiClientPath } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { ClientDialog } from './ClientDialogs';
import type { Outcome } from './format';
import { useClients, type ApiClient } from './queries';
import { AddIcon } from '../../../layout/icons';

/**
 * Admin › API clients (P4-4): every external application allowed to call /external/v1, with its owner, plan and
 * scopes. Fetched whole and sorted or filtered in the grid (decision 8a). A row opens the client's page.
 */
export function ApiClientsPage() {
  const clients = useClients();
  const navigate = useNavigate();
  const [registering, setRegistering] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const columns = useMemo<GridColDef<ApiClient>[]>(
    () => [
      { field: 'name', headerName: 'Name', flex: 1, minWidth: 180 },
      { field: 'ownerName', headerName: 'Owner', flex: 1, minWidth: 150 },
      { field: 'planCode', headerName: 'Plan', width: 120 },
      {
        field: 'scopes',
        headerName: 'Scopes',
        flex: 1.5,
        minWidth: 200,
        valueGetter: (scopes: string[]) => (scopes.length ? scopes.join(', ') : 'none'),
      },
      {
        field: 'isActive',
        headerName: 'Status',
        width: 120,
        renderCell: ({ row }) =>
          row.isActive ? (
            <Chip label="Active" size="small" color="success" />
          ) : (
            <Chip label="Deactivated" size="small" />
          ),
      },
      {
        field: 'createdAtUtc',
        headerName: 'Registered',
        type: 'dateTime',
        width: 190,
        valueGetter: (value: string) => new Date(value),
      },
    ],
    [],
  );

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
        <Typography variant="h4" component="h1">
          API clients
        </Typography>
        <Button
          variant="contained"
          startIcon={<AddIcon />}
          onClick={() => {
            setRegistering(true);
          }}
        >
          Register client
        </Button>
      </Stack>

      {clients.isError ? (
        <ErrorPanel error={clients.error} onRetry={() => void clients.refetch()} />
      ) : (
        <Box sx={{ width: '100%' }}>
          <DataGrid
            label="API clients"
            rows={clients.data ?? []}
            columns={columns}
            loading={clients.isPending}
            autoHeight
            disableRowSelectionOnClick
            showToolbar
            onRowClick={({ row }: { row: ApiClient }) => void navigate(apiClientPath(row.id))}
            sx={{ '& .MuiDataGrid-row': { cursor: 'pointer' } }}
            initialState={{ pagination: { paginationModel: { pageSize: 25 } } }}
            pageSizeOptions={[10, 25, 50]}
            localeText={{ noRowsLabel: 'No API clients yet. Register one to give an application a key.' }}
          />
        </Box>
      )}

      {registering && (
        <ClientDialog
          onClose={() => {
            setRegistering(false);
          }}
          onDone={(result, created) => {
            setRegistering(false);
            if (created) void navigate(apiClientPath(created.id, 'overview'), { state: { outcome: result } });
            else setOutcome(result);
          }}
        />
      )}

      <Snackbar
        open={outcome !== null}
        autoHideDuration={6000}
        onClose={() => {
          setOutcome(null);
        }}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
      >
        {outcome ? (
          <Alert
            severity={outcome.severity}
            variant="filled"
            onClose={() => {
              setOutcome(null);
            }}
          >
            {outcome.message}
          </Alert>
        ) : undefined}
      </Snackbar>
    </Stack>
  );
}
