import { Alert, Card, CardContent, Link, List, ListItem, ListItemText, Stack, Typography } from '@mui/material';
import type { GridColDef } from '@mui/x-data-grid';
import { useMemo } from 'react';
import { Link as RouterLink } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { useBalances, useLowStock, type Balance } from './queries';
import { FilterChip, PagedGrid, WarehouseFilter } from './shared';
import { formatQuantity, quantityColumn, useUrlState, dateTimeColumn } from './urlState';

/**
 * Inventory › Stock: every balance (on hand, reserved, available) and the products that need reordering. Readable by
 * any active account, like the API. Filters: a warehouse (picked here) or a product (set by a link from Products).
 */
export function StockPage() {
  const { page, pageSize, get, setFilters } = useUrlState();
  const productId = get('productId');
  const warehouseId = get('warehouseId');
  const balances = useBalances({ productId, warehouseId, page, pageSize });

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
    ],
    [],
  );

  const sku = balances.data?.items[0]?.sku;
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Stock
      </Typography>
      <LowStockPanel />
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
