// Dashboard fixtures (P6-3): the tiles beyond the ones everyone sees, answering 200 unless a test overrides one.
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, server } from './server';

export const paged = <T>(items: T[], totalCount = items.length) => ({
  items,
  page: 1,
  pageSize: 5,
  totalCount,
  totalPages: Math.ceil(totalCount / 5),
});

export const lowStockItem = (overrides: Partial<Schemas['LowStockDto']> = {}): Schemas['LowStockDto'] => ({
  productId: crypto.randomUUID(),
  sku: 'CAB-USB-C',
  name: 'USB-C cable',
  unitOfMeasureCode: 'EA',
  reorderThreshold: 20,
  quantityOnHand: 8,
  quantityAvailable: 5,
  ...overrides,
});

export const clientUsage = (
  overrides: Partial<Schemas['ClientMonthUsageDto']> = {},
): Schemas['ClientMonthUsageDto'] => ({
  clientId: crypto.randomUUID(),
  name: 'Partner',
  isActive: true,
  plan: 'FREE',
  requests: 0,
  units: 0,
  monthlyQuota: 10_000,
  percentUsed: 0,
  ...overrides,
});

export const usageSummary = (
  clients: Schemas['ClientMonthUsageDto'][] = [],
  totals: Partial<Schemas['UsageTotalsDto']> = {},
): Schemas['UsageSummaryDto'] => ({
  monthStart: '2026-11-01',
  asOfUtc: '2026-11-11T10:00:00Z',
  totals: { requests: 0, units: 0, succeeded: 0, clientErrors: 0, rateLimited: 0, serverErrors: 0, ...totals },
  clients,
});

/**
 * Every role tile's endpoint, empty. `/api/incidents` (the open count and my open incidents) is in activeUserHandlers.
 * Call serveRoleTiles() first: a later server.use(...) goes in front, so a test's own handler for a tile still wins.
 */
export function roleTileHandlers() {
  return [
    http.get(api('/api/incidents/sla/overdue'), () => HttpResponse.json(paged([]))),
    http.get(api('/api/inventory/low-stock'), () => HttpResponse.json(paged([]))),
    http.get(api('/api/usage'), () => HttpResponse.json(usageSummary())),
    http.get(api('/api/users'), () => HttpResponse.json([])),
  ];
}

export function serveRoleTiles() {
  server.use(...roleTileHandlers());
}
