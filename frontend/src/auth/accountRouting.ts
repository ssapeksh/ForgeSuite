import type { Schemas } from '../api/client';

export type UserStatus = Schemas['UserStatus'];

export const paths = {
  home: '/',
  dashboard: '/dashboard',
  awaitingApproval: '/account/pending',
  accountClosed: '/account/closed',
  registrations: '/admin/registrations',
  apiClients: '/admin/api-clients',
  stock: '/inventory/stock',
  products: '/inventory/products',
  warehouses: '/inventory/warehouses',
  movements: '/inventory/movements',
  transfers: '/inventory/transfers',
  reservations: '/inventory/reservations',
  incidents: '/incidents',
  incidentsOverdue: '/incidents/overdue',
  incidentsApproaching: '/incidents/approaching',
  incidentsEscalated: '/incidents/escalated',
  requests: '/requests',
} as const;

/** One request's page (P6-1). */
export const requestPath = (id: string) => `${paths.requests}/${id}`;

/** One incident's page. */
export const incidentPath = (id: string) => `${paths.incidents}/${id}`;

/** One API client's page (P4-4), optionally on a tab. */
export const apiClientPath = (id: string, tab?: string) => `${paths.apiClients}/${id}${tab ? `?tab=${tab}` : ''}`;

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
