import { Alert, Button, Card, CardContent, Link, List, ListItem, ListItemText, Stack, Typography } from '@mui/material';
import { GridActionsCellItem, type GridColDef } from '@mui/x-data-grid';
import { useMemo, useState } from 'react';
import { Link as RouterLink } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { hasAnyRole, stockKeepers } from '../../auth/roles';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { useBalances, useLowStock, type Balance } from './queries';
import { FilterChip, OutcomeSnackbar, PagedGrid, WarehouseFilter, type Outcome } from './shared';
import { StockCommandDialog, type CommandPrefill } from './StockCommandDialog';
import { commandTitles, type CommandKind } from './stockCommandForm';
import { formatQuantity, quantityColumn, useUrlState, dateTimeColumn } from './urlState';

const commandKinds: CommandKind[] = ['receipt', 'issue', 'adjustment', 'transfer', 'reserve'];

/** A balance row as a dialog's starting point: that product, in that warehouse. */
const prefillFrom = (row: Balance): CommandPrefill => ({
  product: {
    id: row.productId,
    sku: row.sku,
    name: row.productName,
    unitOfMeasureCode: row.unitOfMeasureCode,
    isActive: true,
  },
  warehouseId: row.warehouseId,
});

/**
 * Inventory › Stock: every balance (on hand, reserved, available) and the products that need reordering. Readable by
 * any active account, like the API. Filters: a warehouse (picked here) or a product (set by a link from Products).
 * Inventory operators also record stock here (P2-6b): buttons above the grid, or a row's menu, which starts from that
 * product in that warehouse.
 */
export function StockPage() {
  const { page, pageSize, get, setFilters } = useUrlState();
  const productId = get('productId');
  const warehouseId = get('warehouseId');
  const balances = useBalances({ productId, warehouseId, page, pageSize });
  const { data: me } = useMe();
  const canMoveStock = hasAnyRole(me, stockKeepers); // the API's rule for stock commands (operators and admins)
  const [dialog, setDialog] = useState<{ kind: CommandKind; prefill?: CommandPrefill } | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  const columns = useMemo<GridColDef<Balance>[]>(
    () => [
      { field: 'sku', headerName: 'SKU', width: 130 },
      { field: 'productName', headerName: 'Product', flex: 1, minWidth: 180 },
      { field: 'warehouseCode', headerName: 'Warehouse', width: 120 },
      quantityColumn<Balance>('quantityOnHand', 'On hand'),
      quantityColumn<Balance>('quantityReserved', 'Reserved'),
      quantityColumn<Balance>('quantityAvailable', 'Available'),
      { field: 'unitOfMeasureCode', headerName: 'Unit', width: 80 },
      dateTimeColumn<Balance>('updatedAtUtc', 'Last change'),
      ...(canMoveStock
        ? [
            {
              field: 'actions',
              type: 'actions',
              headerName: 'Record',
              width: 80,
              getActions: ({ row }) =>
                commandKinds.map((kind) => (
                  <GridActionsCellItem
                    key={kind}
                    label={`${commandTitles[kind]}: ${row.sku} in ${row.warehouseCode}`}
                    showInMenu
                    onClick={() => {
                      setDialog({ kind, prefill: prefillFrom(row) });
                    }}
                  />
                )),
            } satisfies GridColDef<Balance>,
          ]
        : []),
    ],
    [canMoveStock],
  );

  const sku = balances.data?.items[0]?.sku;
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Stock
      </Typography>
      <LowStockPanel />
      {canMoveStock && (
        <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', rowGap: 1 }} aria-label="Record stock">
          {commandKinds.map((kind) => (
            <Button
              key={kind}
              variant={kind === 'receipt' ? 'contained' : 'outlined'}
              onClick={() => {
                setDialog({ kind });
              }}
            >
              {commandTitles[kind].split(' ')[0]}
            </Button>
          ))}
        </Stack>
      )}
      <Stack direction="row" spacing={2} sx={{ alignItems: 'center', flexWrap: 'wrap' }}>
        <WarehouseFilter
          value={warehouseId}
          onChange={(id) => {
            setFilters({ warehouseId: id });
          }}
        />
        {productId && (
          <FilterChip
            label={`Product: ${sku ?? 'selected'}`}
            onClear={() => {
              setFilters({ productId: undefined });
            }}
          />
        )}
      </Stack>
      <PagedGrid
        label="Stock balances"
        query={balances}
        columns={columns}
        getRowId={(row) => `${row.productId}:${row.warehouseId}`}
        empty="No stock here yet."
      />
      {dialog && (
        <StockCommandDialog
          kind={dialog.kind}
          prefill={dialog.prefill}
          onClose={() => {
            setDialog(null);
          }}
          onDone={(message, replayed) => {
            setDialog(null);
            setOutcome({ severity: replayed ? 'info' : 'success', message });
          }}
        />
      )}
      <OutcomeSnackbar
        outcome={outcome}
        onClose={() => {
          setOutcome(null);
        }}
      />
    </Stack>
  );
}

/** The ten products furthest below their reorder threshold (total available across warehouses). */
function LowStockPanel() {
  const lowStock = useLowStock({ page: 1, pageSize: 10 });
  if (lowStock.isError) return <ErrorPanel error={lowStock.error} onRetry={() => void lowStock.refetch()} />;
  if (!lowStock.data) return null;
  if (lowStock.data.items.length === 0)
    return <Alert severity="success">Nothing is at or below its reorder threshold.</Alert>;

  return (
    <Card variant="outlined" component="section" aria-labelledby="low-stock-heading">
      <CardContent>
        <Typography id="low-stock-heading" variant="h6" component="h2">
          Low stock ({lowStock.data.totalCount})
        </Typography>
        <List dense>
          {lowStock.data.items.map((item) => (
            <ListItem key={item.productId} disableGutters>
              <ListItemText
                primary={
                  <Link component={RouterLink} to={`${paths.stock}?productId=${item.productId}`}>
                    {item.sku} · {item.name}
                  </Link>
                }
                secondary={`${formatQuantity(item.quantityAvailable)} ${item.unitOfMeasureCode} available, reorder at ${formatQuantity(item.reorderThreshold)}`}
              />
            </ListItem>
          ))}
        </List>
      </CardContent>
    </Card>
  );
}
