import {
  Alert,
  Box,
  Chip,
  FormControl,
  InputLabel,
  MenuItem,
  Select,
  Snackbar,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
} from '@mui/material';
import { DataGrid, type GridColDef, type GridValidRowModel } from '@mui/x-data-grid';
import type { UseQueryResult } from '@tanstack/react-query';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { useWarehouses, type Movement } from './queries';
import { formatDateTime, formatQuantity, movementLabels, pageSizes, useUrlState } from './urlState';

interface Page<T> {
  items: T[];
  totalCount: number;
}

/**
 * A data grid whose pages come from the API (paginationMode="server"): the grid asks for page N, the URL changes, the
 * query fetches it. Sorting and filtering stay off in the grid itself; the API decides the order.
 */
export function PagedGrid<T extends GridValidRowModel>({
  label,
  query,
  columns,
  empty,
  getRowId,
  onRowClick,
}: {
  label: string;
  query: UseQueryResult<Page<T>>;
  columns: GridColDef<T>[];
  empty: string;
  getRowId?: (row: T) => string | number;
  onRowClick?: (row: T) => void;
}) {
  const { page, pageSize, setPaging } = useUrlState();

  if (query.isError) return <ErrorPanel error={query.error} onRetry={() => void query.refetch()} />;

  return (
    <Box sx={{ width: '100%' }}>
      <DataGrid
        label={label}
        rows={query.data?.items ?? []}
        columns={columns}
        loading={query.isFetching}
        paginationMode="server"
        rowCount={query.data?.totalCount ?? 0}
        paginationModel={{ page: page - 1, pageSize }}
        onPaginationModelChange={setPaging}
        pageSizeOptions={[...pageSizes]}
        disableColumnSorting
        disableColumnFilter
        disableRowSelectionOnClick
        autoHeight
        {...(getRowId ? { getRowId } : {})}
        {...(onRowClick
          ? {
              onRowClick: ({ row }: { row: T }) => {
                onRowClick(row);
              },
              sx: { '& .MuiDataGrid-row': { cursor: 'pointer' } },
            }
          : {})}
        localeText={{ noRowsLabel: empty }}
      />
    </Box>
  );
}

/** Pick one warehouse (or all). Inactive warehouses are listed too, marked, because their history still matters. */
export function WarehouseFilter({
  value,
  onChange,
}: {
  value: string | undefined;
  onChange: (id: string | undefined) => void;
}) {
  const warehouses = useWarehouses();
  return (
    <FormControl size="small" sx={{ minWidth: 220 }}>
      <InputLabel id="warehouse-filter-label">Warehouse</InputLabel>
      <Select
        labelId="warehouse-filter-label"
        label="Warehouse"
        value={value ?? ''}
        onChange={(event) => {
          onChange(event.target.value || undefined);
        }}
      >
        <MenuItem value="">All warehouses</MenuItem>
        {(warehouses.data ?? []).map((w) => (
          <MenuItem key={w.id} value={w.id}>
            {w.code} · {w.name}
            {w.isActive ? '' : ' (inactive)'}
          </MenuItem>
        ))}
      </Select>
    </FormControl>
  );
}

/** A removable "filtered by" chip, for filters set by a link (e.g. one product's stock). */
export function FilterChip({ label, onClear }: { label: string; onClear: () => void }) {
  return <Chip label={label} onDelete={onClear} variant="outlined" />;
}

/** The ledger lines of one transfer or reservation, oldest first, with the balance right after each. */
export function MovementLines({ movements, label }: { movements: Movement[]; label: string }) {
  return (
    <TableContainer>
      <Table size="small" aria-label={label}>
        <TableHead>
          <TableRow>
            <TableCell>When</TableCell>
            <TableCell>Type</TableCell>
            <TableCell>Warehouse</TableCell>
            <TableCell align="right">Quantity</TableCell>
            <TableCell align="right">On hand after</TableCell>
            <TableCell align="right">Reserved after</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {movements.map((m) => (
            <TableRow key={m.id}>
              <TableCell>{formatDateTime(m.occurredAtUtc)}</TableCell>
              <TableCell>{movementLabels[m.type]}</TableCell>
              <TableCell>{m.warehouseCode}</TableCell>
              <TableCell align="right">{formatQuantity(m.quantity)}</TableCell>
              <TableCell align="right">{formatQuantity(m.onHandAfter)}</TableCell>
              <TableCell align="right">{formatQuantity(m.reservedAfter)}</TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </TableContainer>
  );
}

/** What a dialog reports back to its page, shown in a snackbar. */
export interface Outcome {
  severity: 'success' | 'info' | 'warning' | 'error';
  message: string;
}

export function OutcomeSnackbar({ outcome, onClose }: { outcome: Outcome | null; onClose: () => void }) {
  return (
    <Snackbar
      open={outcome !== null}
      autoHideDuration={6000}
      onClose={onClose}
      anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
    >
      {outcome ? (
        <Alert severity={outcome.severity} variant="filled" onClose={onClose}>
          {outcome.message}
        </Alert>
      ) : undefined}
    </Snackbar>
  );
}
