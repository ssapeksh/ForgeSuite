import { useQuery } from '@tanstack/react-query';
import { unwrap } from '../../api/client';
import { useApi } from '../../api/apiContext';

/** How many rows each Dashboard panel shows; the count comes from the page's totalCount. */
export const previewSize = 5;

// Each tile asks its own module (P6-3 decision 1a), so one slow or failing module never blanks the others. The keys
// start with each feature's root key, so a change made on that feature's pages (which invalidates the root) refreshes
// the tile too. The Dashboard keeps its own hooks: importing the features' would pull their lazy chunks into the first
// download (decision 6a).
export const requestKeys = {
  mine: ['requests', 'mine', previewSize] as const,
  awaitingMe: ['requests', 'awaiting-me', previewSize] as const,
};

export const dashboardKeys = {
  myOpenIncidents: ['incidents', 'dashboard', 'mine-open'] as const,
  openIncidents: ['incidents', 'dashboard', 'open'] as const,
  overdueIncidents: ['incidents', 'dashboard', 'overdue'] as const,
  lowStock: ['inventory', 'dashboard', 'low-stock'] as const,
  usageSummary: ['api-clients', 'usage-summary'] as const,
};

/** SLA and usage numbers move on their own: refetch every minute and on focus, like the incident and usage screens (decision 5a). */
const live = { refetchInterval: 60_000, refetchOnWindowFocus: true } as const;

/** My own requests, newest first (only ever the requests I may see: ADR-013). */
export function useMyRequests() {
  const api = useApi();
  return useQuery({
    queryKey: requestKeys.mine,
    queryFn: () =>
      unwrap(api.GET('/api/requests', { params: { query: { createdByMe: true, pageSize: previewSize } } })),
  });
}

/** Requests whose current step waits for a position I hold, longest-waiting first. */
export function useAwaitingMyApproval() {
  const api = useApi();
  return useQuery({
    queryKey: requestKeys.awaitingMe,
    queryFn: () =>
      unwrap(api.GET('/api/requests/awaiting-my-approval', { params: { query: { pageSize: previewSize } } })),
  });
}

/** Incidents I reported that are still somebody's job (not Resolved or Closed), newest first. */
export function useMyOpenIncidents() {
  const api = useApi();
  return useQuery({
    queryKey: dashboardKeys.myOpenIncidents,
    queryFn: () =>
      unwrap(
        api.GET('/api/incidents', { params: { query: { reportedByMe: true, open: true, pageSize: previewSize } } }),
      ),
    ...live,
  });
}

/** Support: how many incidents are open (the count only; one row is the smallest page). */
export function useOpenIncidentCount() {
  const api = useApi();
  return useQuery({
    queryKey: dashboardKeys.openIncidents,
    queryFn: () => unwrap(api.GET('/api/incidents', { params: { query: { open: true, pageSize: 1 } } })),
    select: (page) => page.totalCount,
    ...live,
  });
}

/** Support: open incidents past a deadline, the most overdue first. */
export function useOverdueIncidents() {
  const api = useApi();
  return useQuery({
    queryKey: dashboardKeys.overdueIncidents,
    queryFn: () => unwrap(api.GET('/api/incidents/sla/overdue', { params: { query: { pageSize: previewSize } } })),
    ...live,
  });
}

/** Operators: products at or below their reorder threshold, the furthest below first. */
export function useLowStockPreview() {
  const api = useApi();
  return useQuery({
    queryKey: dashboardKeys.lowStock,
    queryFn: () =>
      unwrap(api.GET('/api/inventory/low-stock', { params: { query: { page: 1, pageSize: previewSize } } })),
  });
}

/** Admins: this month's API usage across every client (ISSUE-080). */
export function useUsageSummary() {
  const api = useApi();
  return useQuery({ queryKey: dashboardKeys.usageSummary, queryFn: () => unwrap(api.GET('/api/usage')), ...live });
}
