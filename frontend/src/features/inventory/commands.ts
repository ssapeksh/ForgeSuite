import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { ifMatch, unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';
import { ApiError, isConcurrencyConflict } from '../../api/problem';
import { inventoryKeys, type Product, type Warehouse } from './queries';

/**
 * One Idempotency-Key per opened dialog (ADR-005, P2-6b decision 2a). Every retry of that dialog's submit sends the
 * same key, so a request that timed out but reached the server isn't applied twice. A dialog opened again starts
 * with a new key: that's a new action.
 */
export function useIdempotencyKey(): string {
  const [key] = useState(() => crypto.randomUUID());
  return key;
}

interface FetchResult<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

/** The body, and whether the server replayed an earlier answer instead of doing the work again. */
async function withReplay<T>(call: Promise<FetchResult<T>>): Promise<{ data: T; replayed: boolean }> {
  const result = await call;
  const data = await unwrap(Promise.resolve(result));
  // Readable cross-origin because the API's CORS policy exposes it (Program.cs).
  return { data, replayed: result.response.headers.get('Idempotent-Replayed') === 'true' };
}

export type StockCommand =
  | { kind: 'receipt' | 'issue'; body: Schemas['StockMovementInputDto'] }
  | { kind: 'adjustment'; body: Schemas['StockAdjustmentInputDto'] }
  | { kind: 'transfer'; body: Schemas['StockTransferInputDto'] }
  | { kind: 'reserve'; body: Schemas['StockReservationInputDto'] };

/** After anything that moves stock, every inventory list may be out of date. */
function useRefreshInventory() {
  const queryClient = useQueryClient();
  return () => void queryClient.invalidateQueries({ queryKey: inventoryKeys.all });
}

/**
 * Receipts, issues, adjustments, transfers and reservations. A refusal (409 not enough stock…) also refreshes the
 * lists, since the person was evidently looking at numbers that are no longer true. The key is a documented header
 * parameter (P2-3's OpenAPI transformer), so the client's types insist on it.
 */
export function useStockCommand() {
  const api = useApi();
  const refresh = useRefreshInventory();
  return useMutation({
    mutationFn: async ({ command, key }: { command: StockCommand; key: string }): Promise<{ replayed: boolean }> => {
      const params = { header: { 'Idempotency-Key': key } };
      switch (command.kind) {
        case 'receipt':
          return withReplay(api.POST('/api/inventory/receipts', { params, body: command.body }));
        case 'issue':
          return withReplay(api.POST('/api/inventory/issues', { params, body: command.body }));
        case 'adjustment':
          return withReplay(api.POST('/api/inventory/adjustments', { params, body: command.body }));
        case 'transfer':
          return withReplay(api.POST('/api/inventory/transfers', { params, body: command.body }));
        case 'reserve':
          return withReplay(api.POST('/api/inventory/reservations', { params, body: command.body }));
      }
    },
    onSettled: (_data, error) => {
      if (!error || (error instanceof ApiError && error.status === 409)) refresh();
    },
  });
}

/** Release or consume an Active reservation. A lost race (409 reservation.not_active) refreshes it too. */
export function useReservationAction() {
  const api = useApi();
  const refresh = useRefreshInventory();
  return useMutation({
    mutationFn: async ({
      id,
      action,
      key,
    }: {
      id: string;
      action: 'release' | 'consume';
      key: string;
    }): Promise<{ replayed: boolean }> => {
      const options = { params: { path: { id }, header: { 'Idempotency-Key': key } } };
      return withReplay(
        action === 'release'
          ? api.POST('/api/inventory/reservations/{id}/release', options)
          : api.POST('/api/inventory/reservations/{id}/consume', options),
      );
    },
    onSettled: (_data, error) => {
      if (!error || (error instanceof ApiError && error.status === 409)) refresh();
    },
  });
}

/** Products and warehouses: create, edit (If-Match, ADR-004), deactivate and reactivate. */
export function useCatalogChange() {
  const api = useApi();
  const refresh = useRefreshInventory();
  return useMutation({
    mutationFn: async (change: CatalogChange): Promise<unknown> => {
      switch (change.kind) {
        case 'create-product':
          return unwrap(api.POST('/api/products', { body: change.body }));
        case 'update-product':
          return unwrap(
            api.PUT('/api/products/{id}', {
              params: { path: { id: change.product.id } },
              headers: ifMatch(change.product.eTag),
              body: change.body,
            }),
          );
        case 'product-active': {
          const options = { params: { path: { id: change.product.id } }, headers: ifMatch(change.product.eTag) };
          return unwrap(
            change.active
              ? api.POST('/api/products/{id}/reactivate', options)
              : api.POST('/api/products/{id}/deactivate', options),
          );
        }
        case 'create-warehouse':
          return unwrap(api.POST('/api/warehouses', { body: change.body }));
        case 'update-warehouse':
          return unwrap(
            api.PUT('/api/warehouses/{id}', {
              params: { path: { id: change.warehouse.id } },
              headers: ifMatch(change.warehouse.eTag),
              body: change.body,
            }),
          );
        case 'warehouse-active': {
          const options = { params: { path: { id: change.warehouse.id } }, headers: ifMatch(change.warehouse.eTag) };
          return unwrap(
            change.active
              ? api.POST('/api/warehouses/{id}/reactivate', options)
              : api.POST('/api/warehouses/{id}/deactivate', options),
          );
        }
      }
    },
    onSettled: (_data, error) => {
      if (!error || isConcurrencyConflict(error)) refresh();
    },
  });
}

export type CatalogChange =
  | { kind: 'create-product'; body: Schemas['CreateProductDto'] }
  | { kind: 'update-product'; product: Product; body: Schemas['UpdateProductDto'] }
  | { kind: 'product-active'; product: Product; active: boolean }
  | { kind: 'create-warehouse'; body: Schemas['CreateWarehouseDto'] }
  | { kind: 'update-warehouse'; warehouse: Warehouse; body: Schemas['UpdateWarehouseDto'] }
  | { kind: 'warehouse-active'; warehouse: Warehouse; active: boolean };

const referencePaths = {
  units: '/api/units-of-measure',
  categories: '/api/product-categories',
  reasons: '/api/adjustment-reasons',
} as const;

/** Units, categories or adjustment reasons: seeded reference data that rarely changes. */
export function useReferenceItems(kind: keyof typeof referencePaths) {
  const api = useApi();
  return useQuery({
    queryKey: ['inventory', 'reference', kind] as const,
    queryFn: () => unwrap(api.GET(referencePaths[kind])),
    staleTime: 10 * 60_000,
  });
}

/** The value a few hundred milliseconds after it stopped changing (so search doesn't fire on every key press). */
export function useDebounced<T>(value: T, delayMs = 300): T {
  const [settled, setSettled] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => {
      setSettled(value);
    }, delayMs);
    return () => {
      clearTimeout(timer);
    };
  }, [value, delayMs]);
  return settled;
}

/** Products matching what's typed (SKU or name), once there are at least 2 characters (decision 5a). */
export function useProductSearch(text: string) {
  const api = useApi();
  const search = useDebounced(text.trim());
  return useQuery({
    queryKey: ['inventory', 'product-search', search] as const,
    queryFn: async () =>
      (await unwrap(api.GET('/api/products', { params: { query: { search, page: 1, pageSize: 20 } } }))).items,
    enabled: search.length >= 2,
    staleTime: 30_000,
  });
}
