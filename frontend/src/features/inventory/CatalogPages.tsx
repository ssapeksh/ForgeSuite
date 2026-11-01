import Inventory2Outlined from '@mui/icons-material/Inventory2Outlined';
import { Box, Button, Chip, Stack, TextField, Typography } from '@mui/material';
import { DataGrid, GridActionsCellItem, type GridColDef } from '@mui/x-data-grid';
import { useMemo, useState, type SyntheticEvent } from 'react';
import { useNavigate } from 'react-router';
import { paths } from '../../auth/accountRouting';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { useProducts, useWarehouses, type Product, type Warehouse } from './queries';
import { PagedGrid } from './shared';
import { formatQuantity, useUrlState } from './urlState';

const statusColumn = <T extends { isActive: boolean }>(): GridColDef<T> => ({
  field: 'isActive',
  headerName: 'Status',
  width: 110,
  renderCell: ({ value }) =>
    value ? (
      <Chip label="Active" size="small" color="success" variant="outlined" />
    ) : (
      <Chip label="Inactive" size="small" />
    ),
});

/** Inventory › Products: search by SKU or name (server-side, paged). "Stock" opens that product's balances. */
export function ProductsPage() {
  const navigate = useNavigate();
  const { page, pageSize, get, setFilters } = useUrlState();
  const search = get('search');
  const [draft, setDraft] = useState(search ?? '');
  const products = useProducts({ search, page, pageSize });

  const columns = useMemo<GridColDef<Product>[]>(
    () => [
      { field: 'sku', headerName: 'SKU', width: 130 },
      { field: 'name', headerName: 'Name', flex: 1, minWidth: 180 },
      { field: 'categoryName', headerName: 'Category', width: 150 },
      { field: 'unitOfMeasureCode', headerName: 'Unit', width: 80 },
      {
        field: 'reorderThreshold',
        headerName: 'Reorder at',
        type: 'number',
        width: 110,
        valueFormatter: (value: number) => formatQuantity(value),
      },
      statusColumn<Product>(),
      {
        field: 'actions',
        type: 'actions',
        headerName: 'Stock',
        width: 80,
        getActions: ({ row }) => [
          <GridActionsCellItem
            key="stock"
            icon={<Inventory2Outlined />}
            label={`Stock of ${row.sku}`}
            onClick={() => void navigate(`${paths.stock}?productId=${row.id}`)}
          />,
        ],
      },
    ],
    [navigate],
  );

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    setFilters({ search: draft.trim() || undefined });
  };

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Products
      </Typography>
      <Box component="form" role="search" onSubmit={submit} sx={{ display: 'flex', gap: 1 }}>
        <TextField
          size="small"
          label="Search SKU or name"
          value={draft}
          onChange={(event) => {
            setDraft(event.target.value);
          }}
          sx={{ minWidth: 280 }}
        />
        <Button type="submit" variant="outlined">
          Search
        </Button>
      </Box>
      <PagedGrid
        label="Products"
        query={products}
        columns={columns}
        empty={search ? `No products match “${search}”.` : 'No products yet.'}
      />
    </Stack>
  );
}

/** Inventory › Warehouses: the whole list (it's short and the API doesn't page it). "Stock" opens its balances. */
export function WarehousesPage() {
  const navigate = useNavigate();
  const warehouses = useWarehouses();

  const columns = useMemo<GridColDef<Warehouse>[]>(
    () => [
      { field: 'code', headerName: 'Code', width: 120 },
      { field: 'name', headerName: 'Name', flex: 1, minWidth: 180 },
      { field: 'location', headerName: 'Location', flex: 1, minWidth: 160 },
      statusColumn<Warehouse>(),
      {
        field: 'actions',
        type: 'actions',
        headerName: 'Stock',
        width: 80,
        getActions: ({ row }) => [
          <GridActionsCellItem
            key="stock"
            icon={<Inventory2Outlined />}
            label={`Stock in ${row.code}`}
            onClick={() => void navigate(`${paths.stock}?warehouseId=${row.id}`)}
          />,
        ],
      },
    ],
    [navigate],
  );

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Warehouses
      </Typography>
      {warehouses.isError ? (
        <ErrorPanel error={warehouses.error} onRetry={() => void warehouses.refetch()} />
      ) : (
        <DataGrid
          label="Warehouses"
          rows={warehouses.data ?? []}
          columns={columns}
          loading={warehouses.isPending}
          autoHeight
          disableRowSelectionOnClick
          initialState={{ pagination: { paginationModel: { pageSize: 25 } } }}
          pageSizeOptions={[10, 25, 50]}
          localeText={{ noRowsLabel: 'No warehouses yet.' }}
        />
      )}
    </Stack>
  );
}
