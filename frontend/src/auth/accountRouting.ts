import type { Schemas } from '../api/client';

export type UserStatus = Schemas['UserStatus'];

export const paths = {
  home: '/',
  dashboard: '/dashboard',
  awaitingApproval: '/account/pending',
  accountClosed: '/account/closed',
  registrations: '/admin/registrations',
  users: '/admin/users',
  organisation: '/admin/organisation',
  approvalFlows: '/admin/approval-flows',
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

/** One request's page (P6-1), its edit page and the new-request page (P6-2). */
export const requestPath = (id: string) => `${paths.requests}/${id}`;
export const requestEditPath = (id: string) => `${paths.requests}/${id}/edit`;
export const newRequestPath = `${paths.requests}/new`;

/** One incident's page. */
export const incidentPath = (id: string) => `${paths.incidents}/${id}`;

/** Admin › Organisation with one department selected (P6-4b). */
export const organisationPath = (departmentId: number) => `${paths.organisation}?department=${String(departmentId)}`;

/** One approval flow's page, its editor, and the new-flow page (P6-5a). */
export const flowPath = (key: string) => `${paths.approvalFlows}/${encodeURIComponent(key)}`;
export const flowEditPath = (key: string) => `${flowPath(key)}/edit`;
export const newFlowPath = `${paths.approvalFlows}/new`;

/** One user's page in Admin › Users (P6-4a). */
export const userPath = (id: string) => `${paths.users}/${id}`;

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
