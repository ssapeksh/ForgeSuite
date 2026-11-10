// Inventory fixtures shared by the inventory page tests (P2-6a/P2-6b): warehouses, balances, ledger lines, a
// transfer and a reservation, plus helpers that record what the pages ask the fake API.
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { activeUserHandlers, api, makeMe, server } from './server';

export const requester = makeMe({ roles: ['Requester'] });
export const operator = makeMe({ displayName: 'Grace Operator', roles: ['Requester', 'InventoryOperator'] });

export const pune: Schemas['WarehouseDto'] = {
  id: 'w-pun',
  code: 'WH-PUN',
  name: 'Pune',
  location: null,
  isActive: true,
  createdAtUtc: '2026-10-31T08:00:00Z',
  updatedAtUtc: '2026-10-31T08:00:00Z',
  createdBy: 'u-grace',
  updatedBy: 'u-grace',
  eTag: '"1"',
};
export const mumbai: Schemas['WarehouseDto'] = { ...pune, id: 'w-mum', code: 'WH-MUM', name: 'Mumbai' };

export const balance = (overrides: Partial<Schemas['InventoryBalanceDto']> = {}): Schemas['InventoryBalanceDto'] => ({
  productId: 'p-lap',
  sku: 'LAP-001',
  productName: 'Laptop',
  unitOfMeasureCode: 'EA',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  quantityOnHand: 10,
  quantityReserved: 4,
  quantityAvailable: 6,
  updatedAtUtc: '2026-11-01T09:00:00Z',
  ...overrides,
});

export const movement = (overrides: Partial<Schemas['StockMovementDto']> = {}): Schemas['StockMovementDto'] => ({
  id: 1,
  productId: 'p-lap',
  sku: 'LAP-001',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  type: 'Receipt',
  quantity: 10,
  onHandAfter: 10,
  reservedAfter: 0,
  availableAfter: 10,
  adjustmentReasonCode: null,
  reference: null,
  note: null,
  actorId: 'grace',
  occurredAtUtc: '2026-11-01T09:00:00Z',
  transferId: null,
  reservationId: null,
  ...overrides,
});

export const transfer: Schemas['StockTransferDto'] = {
  id: 't-1',
  productId: 'p-lap',
  sku: 'LAP-001',
  fromWarehouseId: pune.id,
  fromWarehouseCode: pune.code,
  toWarehouseId: mumbai.id,
  toWarehouseCode: mumbai.code,
  quantity: 4,
  reference: 'TR-1001',
  note: null,
  actorId: 'grace',
  occurredAtUtc: '2026-11-01T10:00:00Z',
  out: movement({ id: 2, type: 'TransferOut', quantity: 4, onHandAfter: 6, transferId: 't-1' }),
  in: movement({
    id: 3,
    type: 'TransferIn',
    quantity: 4,
    onHandAfter: 4,
    warehouseId: mumbai.id,
    warehouseCode: mumbai.code,
    transferId: 't-1',
  }),
};

export const reservation = (
  overrides: Partial<Schemas['StockReservationDto']> = {},
): Schemas['StockReservationDto'] => ({
  id: 'r-1',
  productId: 'p-lap',
  sku: 'LAP-001',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  quantity: 3,
  status: 'Active',
  reference: 'REQ-1001',
  note: null,
  expiresAtUtc: null,
  actorId: 'grace',
  createdAtUtc: '2026-11-01T11:00:00Z',
  closedAtUtc: null,
  closedById: null,
  // Made by hand; a stock request's hold names its request here (ADR-008).
  sourceType: null,
  sourceId: null,
  sourceLine: null,
  movements: [movement({ id: 4, type: 'Reserve', quantity: 3, reservedAfter: 3, reservationId: 'r-1' })],
  ...overrides,
});

export const paged = <T>(items: T[], totalCount = items.length, page = 1, pageSize = 25) => ({
  items,
  page,
  pageSize,
  totalCount,
  totalPages: Math.ceil(totalCount / pageSize),
});

/** Records the query string of every call to <paramref name="path"/> and answers with <paramref name="reply"/>. */
export function recording(path: string, reply: (query: URLSearchParams) => object) {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(api(path), ({ request }) => {
      const query = new URL(request.url).searchParams;
      calls.push(query);
      return HttpResponse.json(reply(query));
    }),
  );
  return calls;
}

export function signedInAs(me: Schemas['MeDto']) {
  server.use(
    ...activeUserHandlers(me),
    http.get(api('/api/warehouses'), () => HttpResponse.json([pune, mumbai])),
    http.get(api('/api/inventory/low-stock'), () => HttpResponse.json(paged([]))),
  );
}
