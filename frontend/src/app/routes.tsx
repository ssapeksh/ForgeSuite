import type { RouteObject } from 'react-router';
import { AccountGate } from '../auth/AccountGate';
import { AccountStatusRoute } from '../auth/AccountStatusRoute';
import { RequireRole } from '../auth/RequireRole';
import { Roles } from '../auth/roles';
import { AccountClosedPage } from '../features/account/AccountClosedPage';
import { AwaitingApprovalPage } from '../features/account/AwaitingApprovalPage';
import { DashboardPage } from '../features/dashboard/DashboardPage';
import { HomePage } from '../features/home/HomePage';
import { NotFoundPage } from '../features/NotFoundPage';
import { AppShell } from '../layout/AppShell';
import { PageLoading } from '../layout/PageLoading';

/**
 * Public: Home. Active accounts only (AccountGate): Dashboard, and for Admins (RequireRole) Registrations. One page per
 * inactive status (AccountStatusRoute).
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
