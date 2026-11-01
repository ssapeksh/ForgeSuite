import Inventory2Outlined from '@mui/icons-material/Inventory2Outlined';
import { Box, Button, Chip, Stack, TextField, Typography } from '@mui/material';
import { DataGrid, GridActionsCellItem, type GridColDef } from '@mui/x-data-grid';
import { useMemo, useState, type SyntheticEvent } from 'react';
import { useNavigate } from 'react-router';
import { isConcurrencyConflict } from '../../api/problem';
import { paths } from '../../auth/accountRouting';
import { catalogEditors, hasAnyRole } from '../../auth/roles';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { ProductDialog, WarehouseDialog } from './CatalogDialogs';
import { useCatalogChange, type CatalogChange } from './commands';
import { inventoryMessage } from './errors';
import { useProducts, useWarehouses, type Product, type Warehouse } from './queries';
import { OutcomeSnackbar, PagedGrid, type Outcome } from './shared';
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

/** Deactivate / reactivate straight from a row; the answer (or why not) goes to the snackbar. */
function useActiveToggle(onOutcome: (outcome: Outcome) => void) {
  const change = useCatalogChange();
  return async (request: Extract<CatalogChange, { kind: 'product-active' | 'warehouse-active' }>, label: string) => {
    try {
      await change.mutateAsync(request);
      onOutcome({ severity: 'success', message: `${label} was ${request.active ? 'reactivated' : 'deactivated'}.` });
    } catch (error) {
      onOutcome({
        severity: 'warning',
        message: isConcurrencyConflict(error)
          ? `${label} was changed by someone else. The list has been refreshed.`
          : inventoryMessage(error),
      });
    }
  };
}

/**
 * Inventory › Products: search by SKU or name (server-side, paged). "Stock" opens that product's balances. Operators
 * and admins also create, edit and (de)activate products here (P2-6b).
 */
export function ProductsPage() {
  const navigate = useNavigate();
  const { page, pageSize, get, setFilters } = useUrlState();
  const search = get('search');
  const [draft, setDraft] = useState(search ?? '');
  const products = useProducts({ search, page, pageSize });
  const { data: me } = useMe();
  const canEdit = hasAnyRole(me, catalogEditors);
  const [editing, setEditing] = useState<{ product?: Product } | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const toggle = useActiveToggle(setOutcome);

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
        headerName: 'Actions',
        width: 100,
        getActions: ({ row }) => [
          <GridActionsCellItem
            key="stock"
            icon={<Inventory2Outlined />}
            label={`Stock of ${row.sku}`}
            onClick={() => void navigate(`${paths.stock}?productId=${row.id}`)}
          />,
          ...(canEdit
            ? [
                <GridActionsCellItem
                  key="edit"
                  label={`Edit ${row.sku}`}
                  showInMenu
                  onClick={() => {
                    setEditing({ product: row });
                  }}
                />,
                <GridActionsCellItem
                  key="active"
                  label={`${row.isActive ? 'Deactivate' : 'Reactivate'} ${row.sku}`}
                  showInMenu
                  onClick={() => void toggle({ kind: 'product-active', product: row, active: !row.isActive }, row.sku)}
                />,
              ]
            : []),
        ],
      },
    ],
    [navigate, canEdit, toggle],
  );

  const submit = (event: SyntheticEvent) => {
    event.preventDefault();
    setFilters({ search: draft.trim() || undefined });
  };

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
        <Typography variant="h4" component="h1">
          Products
        </Typography>
        {canEdit && (
          <Button
            variant="contained"
            onClick={() => {
              setEditing({});
            }}
          >
            New product
          </Button>
        )}
      </Stack>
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
      {editing && (
        <ProductDialog
          product={editing.product}
          onClose={() => {
            setEditing(null);
          }}
          onDone={(result) => {
            setEditing(null);
            setOutcome(result);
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

/**
 * Inventory › Warehouses: the whole list (it's short and the API doesn't page it). "Stock" opens its balances.
 * Operators and admins also create, edit and (de)activate warehouses; one that holds stock can't be deactivated.
 */
export function WarehousesPage() {
  const navigate = useNavigate();
  const warehouses = useWarehouses();
  const { data: me } = useMe();
  const canEdit = hasAnyRole(me, catalogEditors);
  const [editing, setEditing] = useState<{ warehouse?: Warehouse } | null>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  const toggle = useActiveToggle(setOutcome);

  const columns = useMemo<GridColDef<Warehouse>[]>(
    () => [
      { field: 'code', headerName: 'Code', width: 120 },
      { field: 'name', headerName: 'Name', flex: 1, minWidth: 180 },
      { field: 'location', headerName: 'Location', flex: 1, minWidth: 160 },
      statusColumn<Warehouse>(),
      {
        field: 'actions',
        type: 'actions',
        headerName: 'Actions',
        width: 100,
        getActions: ({ row }) => [
          <GridActionsCellItem
            key="stock"
            icon={<Inventory2Outlined />}
            label={`Stock in ${row.code}`}
            onClick={() => void navigate(`${paths.stock}?warehouseId=${row.id}`)}
          />,
          ...(canEdit
            ? [
                <GridActionsCellItem
                  key="edit"
                  label={`Edit ${row.code}`}
                  showInMenu
                  onClick={() => {
                    setEditing({ warehouse: row });
                  }}
                />,
                <GridActionsCellItem
                  key="active"
                  label={`${row.isActive ? 'Deactivate' : 'Reactivate'} ${row.code}`}
                  showInMenu
                  onClick={() =>
                    void toggle({ kind: 'warehouse-active', warehouse: row, active: !row.isActive }, row.code)
                  }
                />,
              ]
            : []),
        ],
      },
    ],
    [navigate, canEdit, toggle],
  );

  return (
    <Stack spacing={3}>
      <Stack direction="row" sx={{ alignItems: 'center', justifyContent: 'space-between' }}>
        <Typography variant="h4" component="h1">
          Warehouses
        </Typography>
        {canEdit && (
          <Button
            variant="contained"
            onClick={() => {
              setEditing({});
            }}
          >
            New warehouse
          </Button>
        )}
      </Stack>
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
      {editing && (
        <WarehouseDialog
          warehouse={editing.warehouse}
          onClose={() => {
            setEditing(null);
          }}
          onDone={(result) => {
            setEditing(null);
            setOutcome(result);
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
