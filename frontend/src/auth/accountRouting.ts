import type { Schemas } from '../api/client';

export type UserStatus = Schemas['UserStatus'];

export const paths = {
  home: '/',
  dashboard: '/dashboard',
  awaitingApproval: '/account/pending',
  accountClosed: '/account/closed',
  registrations: '/admin/registrations',
  stock: '/inventory/stock',
  products: '/inventory/products',
  warehouses: '/inventory/warehouses',
  movements: '/inventory/movements',
  transfers: '/inventory/transfers',
  reservations: '/inventory/reservations',
} as const;

/**
 * Where a signed-in person belongs, by their ForgeSuite account status (ADR-012). Only Active gets into the app.
 * Anything unexpected is treated as closed: the UI fails closed, like the API's gate.
 */
export function routeForStatus(status: UserStatus | undefined): string {
  switch (status) {
    case 'Active':
      return paths.dashboard;
    case 'Pending':
      return paths.awaitingApproval;
    default:
      return paths.accountClosed;
  }
}
