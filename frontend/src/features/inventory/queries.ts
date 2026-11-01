import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';

export type Balance = Schemas['InventoryBalanceDto'];
export type LowStock = Schemas['LowStockDto'];
export type Product = Schemas['ProductDto'];
export type Warehouse = Schemas['WarehouseDto'];
export type Movement = Schemas['StockMovementDto'];
export type Transfer = Schemas['StockTransferDto'];
export type Reservation = Schemas['StockReservationDto'];
export type ReservationStatus = Schemas['ReservationStatus'];

/** One page of a server-paged list (the API's PagedResult). */
export interface Paging {
  page: number;
  pageSize: number;
}

// Filters come from the URL, so each may be missing (undefined); `defined` drops those before the call.
export interface StockFilters {
  productId?: string | undefined;
  warehouseId?: string | undefined;
}

export interface MovementFilters extends StockFilters {
  from?: string | undefined;
  to?: string | undefined;
}

type ReservationFilters = StockFilters & { status?: ReservationStatus | undefined };

/** The parameters that have a value: query strings have no "undefined", and the API types don't allow it either. */
function defined<T extends object>(params: T): { [K in keyof T]?: Exclude<T[K], undefined> } {
  return Object.fromEntries(Object.entries(params).filter(([, value]) => value !== undefined)) as {
    [K in keyof T]?: Exclude<T[K], undefined>;
  };
}

export const inventoryKeys = {
  all: ['inventory'] as const,
  balances: (filters: StockFilters & Paging) => ['inventory', 'balances', filters] as const,
  lowStock: (paging: Paging) => ['inventory', 'low-stock', paging] as const,
  products: (filters: { search?: string | undefined } & Paging) => ['inventory', 'products', filters] as const,
  warehouses: ['inventory', 'warehouses'] as const,
  movements: (filters: MovementFilters & Paging) => ['inventory', 'movements', filters] as const,
  transfers: (filters: StockFilters & Paging) => ['inventory', 'transfers', filters] as const,
  transfer: (id: string) => ['inventory', 'transfer', id] as const,
  reservations: (filters: ReservationFilters & Paging) => ['inventory', 'reservations', filters] as const,
  reservation: (id: string) => ['inventory', 'reservation', id] as const,
};

// Server-paged lists keep showing the previous page while the next one loads, instead of flashing empty.
const paged = { placeholderData: keepPreviousData, staleTime: 15_000 } as const;

/** Balances by SKU, then warehouse code. Readable by any active account. */
export function useBalances(filters: StockFilters & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.balances(filters),
    queryFn: () => unwrap(api.GET('/api/inventory/balances', { params: { query: defined(filters) } })),
    ...paged,
  });
}

/** Products at or below their reorder threshold, furthest below first. */
export function useLowStock(paging: Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.lowStock(paging),
    queryFn: () => unwrap(api.GET('/api/inventory/low-stock', { params: { query: paging } })),
    ...paged,
  });
}

/** Products by SKU, searched by SKU or name; inactive ones included, so the list matches what's in stock. */
export function useProducts(filters: { search?: string | undefined } & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.products(filters),
    queryFn: () =>
      unwrap(api.GET('/api/products', { params: { query: { ...defined(filters), includeInactive: true } } })),
    ...paged,
  });
}

/** Every warehouse, active or not (a short list; the API doesn't page it). */
export function useWarehouses() {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.warehouses,
    queryFn: async () => {
      const warehouses = await unwrap(api.GET('/api/warehouses', { params: { query: { includeInactive: true } } }));
      return [...warehouses].sort((a, b) => a.code.localeCompare(b.code));
    },
    staleTime: 60_000,
  });
}

/** The ledger, newest first. Operators and admins only (the page is guarded by RequireRole). */
export function useMovements(filters: MovementFilters & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.movements(filters),
    queryFn: () => unwrap(api.GET('/api/inventory/movements', { params: { query: defined(filters) } })),
    ...paged,
  });
}

export function useTransfers(filters: StockFilters & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.transfers(filters),
    queryFn: () => unwrap(api.GET('/api/inventory/transfers', { params: { query: defined(filters) } })),
    ...paged,
  });
}

/** One transfer with both of its ledger lines; off until there's an id to show. */
export function useTransfer(id: string | undefined) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.transfer(id ?? ''),
    queryFn: () => unwrap(api.GET('/api/inventory/transfers/{id}', { params: { path: { id: id ?? '' } } })),
    enabled: id !== undefined,
  });
}

export function useReservations(filters: ReservationFilters & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.reservations(filters),
    queryFn: () => unwrap(api.GET('/api/inventory/reservations', { params: { query: defined(filters) } })),
    ...paged,
  });
}

/** One reservation with its ledger lines; off until there's an id to show. */
export function useReservation(id: string | undefined) {
  const api = useApi();
  return useQuery({
    queryKey: inventoryKeys.reservation(id ?? ''),
    queryFn: () => unwrap(api.GET('/api/inventory/reservations/{id}', { params: { path: { id: id ?? '' } } })),
    enabled: id !== undefined,
  });
}
