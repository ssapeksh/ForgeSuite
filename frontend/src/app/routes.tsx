import type { RouteObject } from 'react-router';
import { AccountGate } from '../auth/AccountGate';
import { AccountStatusRoute } from '../auth/AccountStatusRoute';
import { RequireRole } from '../auth/RequireRole';
import { incidentSupport, inventoryHistoryReaders, Roles } from '../auth/roles';
import { AccountClosedPage } from '../features/account/AccountClosedPage';
import { AwaitingApprovalPage } from '../features/account/AwaitingApprovalPage';
import { DashboardPage } from '../features/dashboard/DashboardPage';
import { HomePage } from '../features/home/HomePage';
import { NotFoundPage } from '../features/NotFoundPage';
import { AppShell } from '../layout/AppShell';
import { PageLoading } from '../layout/PageLoading';

type InventoryPage =
  'StockPage' | 'ProductsPage' | 'WarehousesPage' | 'MovementsPage' | 'TransfersPage' | 'ReservationsPage';

/**
 * An inventory page, loaded on first visit. All six live in one chunk (features/inventory/index.ts) with the data grid,
 * so opening one makes the others instant, and nobody who never opens Inventory downloads it.
 */
const inventoryPage = (path: string, page: InventoryPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/inventory'))[page] }),
});

type ApiClientPage = 'ApiClientsPage' | 'ApiClientPage';

/** An API clients page (P4-4, admins only), from its own chunk with the data grid. */
const apiClientPage = (path: string, page: ApiClientPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/admin/apiClients'))[page] }),
});

type UserAdminPage = 'UsersPage' | 'UserPage';

/** An Admin › Users page (P6-4a, admins only), from its own chunk with the data grid. */
const userAdminPage = (path: string, page: UserAdminPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/admin/users'))[page] }),
});

/** Admin › Organisation (P6-4b, admins only), from its own chunk with the tree view. */
const organisationPage: RouteObject = {
  path: 'admin/organisation',
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/admin/organisation')).OrganisationPage }),
};

type FlowPage = 'FlowsPage' | 'FlowPage' | 'NewFlowPage' | 'EditFlowPage';

/** An Admin › Approval flows page (P6-5a, admins only), from its own chunk. */
const flowPage = (path: string, page: FlowPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/admin/approvalFlows'))[page] }),
});

type IncidentPage = 'IncidentsPage' | 'IncidentDetailPage' | 'OverduePage' | 'ApproachingPage' | 'EscalatedToMePage';

/** An incident page (P3-3), from the incidents chunk: loaded on the first visit to any of them. */
const incidentPage = (path: string, page: IncidentPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/incidents'))[page] }),
});

type RequestPage = 'RequestsPage' | 'RequestDetailPage' | 'NewRequestPage' | 'EditRequestPage';

/** A request page (P6-1), from the requests chunk with the data grid: loaded on the first visit to either. */
const requestPage = (path: string, page: RequestPage): RouteObject => ({
  path,
  hydrateFallbackElement: <PageLoading label="Loading the page" />,
  lazy: async () => ({ Component: (await import('../features/requests'))[page] }),
});

/**
 * Public: Home. Active accounts only (AccountGate): Dashboard, Inventory (stock, products, warehouses) and Incidents;
 * for Admins (RequireRole) Registrations, Users, Organisation, Approval flows and API clients; for inventory operators and admins the stock history; for support and
 * admins the incident SLA queues. One page per inactive status
 * (AccountStatusRoute).
 * Paths match accountRouting.paths.
 */
export const routes: RouteObject[] = [
  {
    element: <AppShell />,
    children: [
      { index: true, element: <HomePage /> },
      {
        element: <AccountGate />,
        children: [
          { path: 'dashboard', element: <DashboardPage /> },
          // Requests (P6-1): everyone sees what ADR-013 allows; the API decides who may submit, approve or reject.
          requestPage('requests', 'RequestsPage'),
          requestPage('requests/new', 'NewRequestPage'),
          requestPage('requests/:id', 'RequestDetailPage'),
          requestPage('requests/:id/edit', 'EditRequestPage'),
          inventoryPage('inventory/stock', 'StockPage'),
          inventoryPage('inventory/products', 'ProductsPage'),
          inventoryPage('inventory/warehouses', 'WarehousesPage'),
          {
            // Who moved what: operators and admins, as in the API (P2-2 decision 3a).
            element: <RequireRole role={inventoryHistoryReaders} />,
            children: [
              inventoryPage('inventory/movements', 'MovementsPage'),
              inventoryPage('inventory/transfers', 'TransfersPage'),
              inventoryPage('inventory/reservations', 'ReservationsPage'),
            ],
          },
          // Incidents (Phase 3): everyone sees their own and can report; the SLA queues are support's (ADR-017).
          incidentPage('incidents', 'IncidentsPage'),
          incidentPage('incidents/escalated', 'EscalatedToMePage'),
          {
            element: <RequireRole role={incidentSupport} />,
            children: [
              incidentPage('incidents/overdue', 'OverduePage'),
              incidentPage('incidents/approaching', 'ApproachingPage'),
            ],
          },
          incidentPage('incidents/:id', 'IncidentDetailPage'),
          {
            element: <RequireRole role={Roles.Admin} />,
            children: [
              {
                path: 'admin/registrations',
                // Shown while the page's code loads when someone opens this address directly (reload, bookmark).
                hydrateFallbackElement: <PageLoading label="Loading the page" />,
                // Admins only, and it brings the data grid: loaded on first visit, so nobody else downloads it.
                lazy: async () => ({
                  Component: (await import('../features/admin/registrations/RegistrationsPage')).RegistrationsPage,
                }),
              },
              userAdminPage('admin/users', 'UsersPage'),
              userAdminPage('admin/users/:id', 'UserPage'),
              organisationPage,
              flowPage('admin/approval-flows', 'FlowsPage'),
              flowPage('admin/approval-flows/new', 'NewFlowPage'),
              flowPage('admin/approval-flows/:key', 'FlowPage'),
              flowPage('admin/approval-flows/:key/edit', 'EditFlowPage'),
              apiClientPage('admin/api-clients', 'ApiClientsPage'),
              apiClientPage('admin/api-clients/:id', 'ApiClientPage'),
            ],
          },
        ],
      },
      {
        element: <AccountStatusRoute />,
        children: [
          { path: 'account/pending', element: <AwaitingApprovalPage /> },
          { path: 'account/closed', element: <AccountClosedPage /> },
        ],
      },
      { path: '*', element: <NotFoundPage /> },
    ],
  },
];
