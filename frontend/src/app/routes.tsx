import type { RouteObject } from 'react-router';
import { AccountGate } from '../auth/AccountGate';
import { AccountStatusRoute } from '../auth/AccountStatusRoute';
import { AccountClosedPage } from '../features/account/AccountClosedPage';
import { AwaitingApprovalPage } from '../features/account/AwaitingApprovalPage';
import { DashboardPage } from '../features/dashboard/DashboardPage';
import { HomePage } from '../features/home/HomePage';
import { NotFoundPage } from '../features/NotFoundPage';
import { AppShell } from '../layout/AppShell';

/**
 * Public: Home. Active accounts only (AccountGate): Dashboard. One page per inactive status (AccountStatusRoute).
 * Paths match accountRouting.paths.
 */
export const routes: RouteObject[] = [
  {
    element: <AppShell />,
    children: [
      { index: true, element: <HomePage /> },
      { element: <AccountGate />, children: [{ path: 'dashboard', element: <DashboardPage /> }] },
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
