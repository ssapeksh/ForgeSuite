import CheckCircleOutlineOutlined from '@mui/icons-material/CheckCircleOutlineOutlined';
import HighlightOff from '@mui/icons-material/HighlightOff';
import { Alert, Box, Snackbar, Stack, Tab, Tabs, Typography } from '@mui/material';
import { DataGrid, GridActionsCellItem, type GridColDef } from '@mui/x-data-grid';
import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { ApproveDialog } from './ApproveDialog';
import type { Outcome } from './outcome';
import { useRegistrations, type RegistrationStatus, type User } from './queries';
import { RejectDialog } from './RejectDialog';

const tabs: Record<RegistrationStatus, { label: string; empty: string }> = {
  Pending: { label: 'Pending', empty: 'No registrations are waiting.' },
  Rejected: { label: 'Rejected', empty: 'No rejected registrations.' },
};

const toDate = (value: string | null) => (value ? new Date(value) : null);

/**
 * Admin › Registrations (ADR-012): approve with an optional position, or reject with a reason. The tab lives in the URL
 * (?status=Rejected) so it survives a reload and can be linked to.
 */
export function RegistrationsPage() {
  const [searchParams, setSearchParams] = useSearchParams();
  const status: RegistrationStatus = searchParams.get('status') === 'Rejected' ? 'Rejected' : 'Pending';
  const tab = tabs[status];
  const registrations = useRegistrations(status);

  const [approving, setApproving] = useState<User | null>(null);
  const [rejecting, setRejecting] = useState<User | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const finish = (result: Outcome) => {
    setApproving(null);
    setRejecting(null);
    setOutcome(result);
  };

  const columns = useMemo<GridColDef<User>[]>(
    () => [
      { field: 'displayName', headerName: 'Name', flex: 1, minWidth: 160 },
      { field: 'email', headerName: 'Email', flex: 1, minWidth: 200 },
      {
        field: 'createdAtUtc',
        headerName: 'Registered',
        type: 'dateTime',
        width: 190,
        valueGetter: (value: string) => new Date(value),
      },
      ...(status === 'Rejected'
        ? [
            { field: 'statusReason', headerName: 'Reason', flex: 1.5, minWidth: 200 },
            {
              field: 'statusChangedAtUtc',
              headerName: 'Rejected',
              type: 'dateTime',
              width: 190,
              valueGetter: toDate,
            } satisfies GridColDef<User>,
          ]
        : []),
      {
        field: 'actions',
        type: 'actions',
        headerName: 'Decide',
        width: 110,
        getActions: ({ row }) => [
          <GridActionsCellItem
            key="approve"
            icon={<CheckCircleOutlineOutlined color="success" />}
            label={`Approve ${row.displayName}`}
            onClick={() => {
              setApproving(row);
            }}
          />,
          ...(row.status === 'Pending'
            ? [
                <GridActionsCellItem
                  key="reject"
                  icon={<HighlightOff color="error" />}
                  label={`Reject ${row.displayName}`}
                  onClick={() => {
                    setRejecting(row);
                  }}
                />,
              ]
            : []),
        ],
      },
    ],
    [status],
  );

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Registrations
      </Typography>

      <Tabs
        value={status}
        aria-label="Registration status"
        onChange={(_event, next: RegistrationStatus) => {
          setSearchParams(next === 'Pending' ? {} : { status: next });
        }}
      >
        {(Object.keys(tabs) as RegistrationStatus[]).map((key) => (
          <Tab key={key} value={key} label={tabs[key].label} />
        ))}
      </Tabs>

      {registrations.isError ? (
        <ErrorPanel error={registrations.error} onRetry={() => void registrations.refetch()} />
      ) : (
        <Box sx={{ width: '100%' }}>
          <DataGrid
            label={`${tab.label} registrations`}
            rows={registrations.data ?? []}
            columns={columns}
            loading={registrations.isPending}
            autoHeight
            disableRowSelectionOnClick
            showToolbar
            initialState={{ pagination: { paginationModel: { pageSize: 25 } } }}
            pageSizeOptions={[10, 25, 50]}
            localeText={{ noRowsLabel: tab.empty }}
          />
        </Box>
      )}

      {approving && (
        <ApproveDialog
          user={approving}
          onClose={() => {
            setApproving(null);
          }}
          onDone={finish}
        />
      )}
      {rejecting && (
        <RejectDialog
          user={rejecting}
          onClose={() => {
            setRejecting(null);
          }}
          onDone={finish}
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
