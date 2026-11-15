import {
  Alert,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Link,
  Stack,
  Tab,
  Tabs,
  TextField,
  Typography,
} from '@mui/material';
import type { GridColDef } from '@mui/x-data-grid';
import { useMemo, useState } from 'react';
import { Link as RouterLink } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { hasAnyRole, stockKeepers } from '../../auth/roles';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { PageLoading } from '../../layout/PageLoading';
import {
  useMovements,
  useReservation,
  useReservations,
  useTransfer,
  useTransfers,
  type Movement,
  type Reservation,
  type ReservationStatus,
  type Transfer,
} from './queries';
import { useIdempotencyKey, useReservationAction } from './commands';
import { inventoryMessage } from './errors';
import { FilterChip, MovementLines, PagedGrid, WarehouseFilter, type Outcome } from './shared';
import {
  dateTimeColumn,
  formatDateTime,
  formatQuantity,
  movementLabels,
  quantityColumn,
  useUrlState,
} from './urlState';

/** A yyyy-mm-dd date input as the start of that day in the browser's time zone, in UTC for the API. */
const startOfDay = (date: string | undefined, plusDays = 0) => {
  if (!date) return undefined;
  const day = new Date(`${date}T00:00:00`);
  day.setDate(day.getDate() + plusDays);
  return day.toISOString();
};

/**
 * Inventory › Movements: the ledger, newest first (operators and admins). Filters: warehouse, a product (from a link),
 * and a date range whose "to" day is included. Transfer and reservation lines link to what they belong to.
 */
export function MovementsPage() {
  const { page, pageSize, get, setFilters } = useUrlState();
  const productId = get('productId');
  const warehouseId = get('warehouseId');
  const fromDate = get('from');
  const toDate = get('to');
  const movements = useMovements({
    productId,
    warehouseId,
    from: startOfDay(fromDate),
    to: startOfDay(toDate, 1), // the API's "to" is exclusive: the next midnight includes the whole day
    page,
    pageSize,
  });

  const columns = useMemo<GridColDef<Movement>[]>(
    () => [
      dateTimeColumn<Movement>('occurredAtUtc', 'When'),
      {
        field: 'type',
        headerName: 'Type',
        width: 130,
        valueFormatter: (value: Movement['type']) => movementLabels[value],
      },
      { field: 'sku', headerName: 'SKU', width: 120 },
      { field: 'warehouseCode', headerName: 'Warehouse', width: 110 },
      quantityColumn<Movement>('quantity', 'Quantity', 100),
      quantityColumn<Movement>('onHandAfter', 'On hand after'),
      quantityColumn<Movement>('reservedAfter', 'Reserved after'),
      { field: 'adjustmentReasonCode', headerName: 'Reason', width: 140 },
      { field: 'reference', headerName: 'Reference', width: 130 },
      {
        field: 'link',
        headerName: 'Part of',
        width: 120,
        sortable: false,
        renderCell: ({ row }) =>
          row.transferId ? (
            <Link component={RouterLink} to={`${paths.transfers}?open=${row.transferId}`}>
              Transfer
            </Link>
          ) : row.reservationId ? (
            <Link component={RouterLink} to={`${paths.reservations}?open=${row.reservationId}`}>
              Reservation
            </Link>
          ) : null,
      },
    ],
    [],
  );

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Movements
      </Typography>
      <Stack direction="row" spacing={2} sx={{ alignItems: 'center', flexWrap: 'wrap', rowGap: 2 }}>
        <WarehouseFilter
          value={warehouseId}
          onChange={(id) => {
            setFilters({ warehouseId: id });
          }}
        />
        <TextField
          size="small"
          type="date"
          label="From"
          value={fromDate ?? ''}
          onChange={(event) => {
            setFilters({ from: event.target.value || undefined });
          }}
          slotProps={{ inputLabel: { shrink: true } }}
        />
        <TextField
          size="small"
          type="date"
          label="To"
          value={toDate ?? ''}
          onChange={(event) => {
            setFilters({ to: event.target.value || undefined });
          }}
          slotProps={{ inputLabel: { shrink: true } }}
        />
        {productId && (
          <FilterChip
            label="One product"
            onClear={() => {
              setFilters({ productId: undefined });
            }}
          />
        )}
      </Stack>
      <PagedGrid
        label="Stock movements"
        query={movements}
        columns={columns}
        empty="No movements match these filters."
      />
    </Stack>
  );
}

/** Inventory › Transfers (operators and admins). A row opens the transfer with both of its ledger lines. */
export function TransfersPage() {
  const { page, pageSize, get, setFilters, setParam } = useUrlState();
  const warehouseId = get('warehouseId');
  const transfers = useTransfers({ warehouseId, page, pageSize });

  const columns = useMemo<GridColDef<Transfer>[]>(
    () => [
      dateTimeColumn<Transfer>('occurredAtUtc', 'When'),
      { field: 'sku', headerName: 'SKU', width: 130 },
      { field: 'fromWarehouseCode', headerName: 'From', width: 110 },
      { field: 'toWarehouseCode', headerName: 'To', width: 110 },
      quantityColumn<Transfer>('quantity', 'Quantity'),
      { field: 'reference', headerName: 'Reference', width: 140 },
      { field: 'note', headerName: 'Note', flex: 1, minWidth: 160 },
    ],
    [],
  );

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Transfers
      </Typography>
      <WarehouseFilter
        value={warehouseId}
        onChange={(id) => {
          setFilters({ warehouseId: id });
        }}
      />
      <PagedGrid
        label="Transfers"
        query={transfers}
        columns={columns}
        empty="No transfers match these filters."
        onRowClick={(row) => {
          setParam('open', row.id);
        }}
      />
      <TransferDialog
        id={get('open')}
        onClose={() => {
          setParam('open', undefined);
        }}
      />
    </Stack>
  );
}

function TransferDialog({ id, onClose }: { id: string | undefined; onClose: () => void }) {
  const transfer = useTransfer(id);
  return (
    <Dialog open={id !== undefined} onClose={onClose} maxWidth="md" fullWidth aria-labelledby="transfer-title">
      <DialogTitle id="transfer-title">
        {transfer.data
          ? `Transfer of ${formatQuantity(transfer.data.quantity)} ${transfer.data.sku}: ${transfer.data.fromWarehouseCode} → ${transfer.data.toWarehouseCode}`
          : 'Transfer'}
      </DialogTitle>
      <DialogContent>
        {transfer.isError ? (
          <ErrorPanel error={transfer.error} onRetry={() => void transfer.refetch()} />
        ) : transfer.data ? (
          <Stack spacing={2}>
            <Typography variant="body2" color="text.secondary">
              {formatDateTime(transfer.data.occurredAtUtc)}
              {transfer.data.reference ? ` · ${transfer.data.reference}` : ''}
              {transfer.data.note ? ` · ${transfer.data.note}` : ''}
            </Typography>
            <MovementLines label="Ledger lines of this transfer" movements={[transfer.data.out, transfer.data.in]} />
          </Stack>
        ) : (
          <PageLoading label="Loading the transfer" />
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Close</Button>
      </DialogActions>
    </Dialog>
  );
}

const statusTabs: (ReservationStatus | 'All')[] = ['Active', 'Released', 'Consumed', 'Expired', 'All'];
const statusColors: Record<ReservationStatus, 'primary' | 'default' | 'success' | 'warning'> = {
  Active: 'primary',
  Released: 'default',
  Consumed: 'success',
  Expired: 'warning',
};

/** Inventory › Reservations (operators and admins): by status, Active first. A row opens it with its ledger lines. */
export function ReservationsPage() {
  const { page, pageSize, get, setFilters, setParam } = useUrlState();
  const requested = get('status') ?? 'Active';
  const tab = statusTabs.includes(requested as ReservationStatus | 'All')
    ? (requested as ReservationStatus | 'All')
    : 'Active';
  const warehouseId = get('warehouseId');
  const reservations = useReservations({ warehouseId, status: tab === 'All' ? undefined : tab, page, pageSize });

  const columns = useMemo<GridColDef<Reservation>[]>(
    () => [
      dateTimeColumn<Reservation>('createdAtUtc', 'Reserved'),
      { field: 'sku', headerName: 'SKU', width: 130 },
      { field: 'warehouseCode', headerName: 'Warehouse', width: 110 },
      quantityColumn<Reservation>('quantity', 'Quantity'),
      {
        field: 'status',
        headerName: 'Status',
        width: 120,
        renderCell: ({ row }) => (
          <Chip label={row.status} size="small" color={statusColors[row.status]} variant="outlined" />
        ),
      },
      dateTimeColumn<Reservation>('expiresAtUtc', 'Expires'),
      { field: 'reference', headerName: 'Reference', width: 140 },
    ],
    [],
  );

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Reservations
      </Typography>
      <Tabs
        value={tab}
        aria-label="Reservation status"
        onChange={(_event, next: ReservationStatus | 'All') => {
          setFilters({ status: next === 'Active' ? undefined : next });
        }}
      >
        {statusTabs.map((status) => (
          <Tab key={status} value={status} label={status} />
        ))}
      </Tabs>
      <WarehouseFilter
        value={warehouseId}
        onChange={(id) => {
          setFilters({ warehouseId: id });
        }}
      />
      <PagedGrid
        label={`${tab} reservations`}
        query={reservations}
        columns={columns}
        empty={tab === 'All' ? 'No reservations yet.' : `No ${tab.toLowerCase()} reservations.`}
        onRowClick={(row) => {
          setParam('open', row.id);
        }}
      />
      {/* Mounted per opening, so its Idempotency-Keys belong to this opening only (decision 2a). */}
      {get('open') !== undefined && (
        <ReservationDialog
          key={get('open')}
          id={get('open')}
          onClose={() => {
            setParam('open', undefined);
          }}
        />
      )}
    </Stack>
  );
}

/**
 * One reservation with its ledger lines. An inventory operator can release or consume it while it's Active; each button
 * has its own Idempotency-Key for this opening, so a retried click can't apply twice.
 */
function ReservationDialog({ id, onClose }: { id: string | undefined; onClose: () => void }) {
  const reservation = useReservation(id);
  const r = reservation.data;
  const { data: me } = useMe();
  const canAct = hasAnyRole(me, stockKeepers) && r?.status === 'Active';
  const keys = { release: useIdempotencyKey(), consume: useIdempotencyKey() };
  const action = useReservationAction();
  const [result, setResult] = useState<Outcome | null>(null);

  const act = async (which: 'release' | 'consume') => {
    if (!r) return;
    try {
      const { replayed } = await action.mutateAsync({ id: r.id, action: which, key: keys[which] });
      setResult({
        severity: replayed ? 'info' : 'success',
        message: replayed
          ? 'This was already done: your earlier attempt went through.'
          : which === 'release'
            ? `Released: ${formatQuantity(r.quantity)} ${r.sku} is available again.`
            : `Consumed: ${formatQuantity(r.quantity)} ${r.sku} has left the stock.`,
      });
    } catch (error) {
      setResult({ severity: 'warning', message: inventoryMessage(error) });
    }
  };
  return (
    <Dialog open={id !== undefined} onClose={onClose} maxWidth="md" fullWidth aria-labelledby="reservation-title">
      <DialogTitle id="reservation-title">
        {r ? `Reservation of ${formatQuantity(r.quantity)} ${r.sku} in ${r.warehouseCode}` : 'Reservation'}
      </DialogTitle>
      <DialogContent>
        {reservation.isError ? (
          <ErrorPanel error={reservation.error} onRetry={() => void reservation.refetch()} />
        ) : r ? (
          <Stack spacing={2}>
            <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
              <Chip label={r.status} size="small" color={statusColors[r.status]} variant="outlined" />
              <Typography variant="body2" color="text.secondary">
                {r.expiresAtUtc ? `Expires ${formatDateTime(r.expiresAtUtc)}` : 'No expiry'}
                {r.reference ? ` · ${r.reference}` : ''}
              </Typography>
            </Stack>
            <MovementLines label="Ledger lines of this reservation" movements={r.movements} />
            {result && <Alert severity={result.severity}>{result.message}</Alert>}
          </Stack>
        ) : (
          <PageLoading label="Loading the reservation" />
        )}
      </DialogContent>
      <DialogActions>
        {canAct && (
          <>
            <Button
              onClick={() => void act('release')}
              loading={action.isPending && action.variables.action === 'release'}
            >
              Release
            </Button>
            <Button
              variant="contained"
              onClick={() => void act('consume')}
              loading={action.isPending && action.variables.action === 'consume'}
            >
              Consume
            </Button>
          </>
        )}
        <Button onClick={onClose}>Close</Button>
      </DialogActions>
    </Dialog>
  );
}
