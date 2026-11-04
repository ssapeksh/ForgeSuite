import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';

export type Incident = Schemas['IncidentDto'];
export type IncidentStatus = Schemas['IncidentStatus'];
export type IncidentPriority = Schemas['IncidentPriority'];

export interface Paging {
  page: number;
  pageSize: number;
}

/** The list's filters, from the URL; each may be missing. */
export interface IncidentFilters {
  status?: IncidentStatus | undefined;
  priority?: IncidentPriority | undefined;
  categoryId?: number | undefined;
  reportedByMe?: boolean | undefined;
  assignedToMe?: boolean | undefined;
  unassigned?: boolean | undefined;
  overdue?: boolean | undefined;
}

function defined<T extends object>(params: T): { [K in keyof T]?: Exclude<T[K], undefined> } {
  return Object.fromEntries(Object.entries(params).filter(([, value]) => value !== undefined)) as {
    [K in keyof T]?: Exclude<T[K], undefined>;
  };
}

export const incidentKeys = {
  all: ['incidents'] as const,
  list: (filters: IncidentFilters & Paging) => ['incidents', 'list', filters] as const,
  queue: (queue: string, query: object) => ['incidents', 'queue', queue, query] as const,
  detail: (id: string) => ['incidents', 'detail', id] as const,
  part: (id: string, part: string) => ['incidents', 'detail', id, part] as const,
  categories: ['incident-categories'] as const,
  assignees: ['incidents', 'assignees'] as const,
};

/**
 * SLA badges and countdowns go stale with the clock (P3-3 decision 3a): refetch every minute, and when the window gets
 * focus again. Lists keep showing the previous page while the next one loads.
 */
const live = { refetchInterval: 60_000, refetchOnWindowFocus: true } as const;
const paged = { placeholderData: keepPreviousData, staleTime: 15_000 } as const;

/** The incidents you may see, newest first, with the URL's filters. */
export function useIncidents(filters: IncidentFilters & Paging) {
  const api = useApi();
  return useQuery({
    queryKey: incidentKeys.list(filters),
    queryFn: () => unwrap(api.GET('/api/incidents', { params: { query: defined(filters) } })),
    ...paged,
    ...live,
  });
}

/** The SLA queues and "escalated to me" (P3-2), all paged. */
export function useIncidentQueue(queue: 'overdue' | 'approaching' | 'escalated', paging: Paging, withinMinutes = 60) {
  const api = useApi();
  return useQuery({
    queryKey: incidentKeys.queue(queue, queue === 'approaching' ? { ...paging, withinMinutes } : paging),
    queryFn: () =>
      unwrap(
        queue === 'overdue'
          ? api.GET('/api/incidents/sla/overdue', { params: { query: paging } })
          : queue === 'approaching'
            ? api.GET('/api/incidents/sla/approaching', { params: { query: { ...paging, withinMinutes } } })
            : api.GET('/api/incidents/escalated-to-me', { params: { query: paging } }),
      ),
    ...paged,
    ...live,
  });
}

export function useIncident(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: incidentKeys.detail(id),
    queryFn: () => unwrap(api.GET('/api/incidents/{id}', { params: { path: { id } } })),
    retry: false, // a 404 (not there, or not yours to see) won't get better by asking again
    ...live,
  });
}

/** The four histories the timeline merges; refreshed with the incident. */
export function useIncidentStory(id: string) {
  const api = useApi();
  const path = { params: { path: { id } } };
  const history = useQuery({
    queryKey: incidentKeys.part(id, 'history'),
    queryFn: () => unwrap(api.GET('/api/incidents/{id}/history', path)),
    ...live,
  });
  const assignments = useQuery({
    queryKey: incidentKeys.part(id, 'assignments'),
    queryFn: () => unwrap(api.GET('/api/incidents/{id}/assignments', path)),
    ...live,
  });
  const escalations = useQuery({
    queryKey: incidentKeys.part(id, 'escalations'),
    queryFn: () => unwrap(api.GET('/api/incidents/{id}/escalations', path)),
    ...live,
  });
  const comments = useQuery({
    queryKey: incidentKeys.part(id, 'comments'),
    queryFn: () => unwrap(api.GET('/api/incidents/{id}/comments', path)),
    ...live,
  });
  return { history, assignments, escalations, comments };
}

export function useIncidentCategories() {
  const api = useApi();
  return useQuery({
    queryKey: incidentKeys.categories,
    queryFn: () => unwrap(api.GET('/api/incident-categories')),
    staleTime: 10 * 60_000,
  });
}

/** The support team (support and admins only; others don't ask). */
export function useAssignees(enabled: boolean) {
  const api = useApi();
  return useQuery({
    queryKey: incidentKeys.assignees,
    queryFn: () => unwrap(api.GET('/api/incidents/assignees')),
    enabled,
    staleTime: 5 * 60_000,
  });
}

export const statusLabels: Record<IncidentStatus, string> = {
  New: 'New',
  Assigned: 'Assigned',
  InProgress: 'In progress',
  Resolved: 'Resolved',
  Closed: 'Closed',
};

export const priorityLabels: Record<IncidentPriority, string> = {
  P1Critical: 'P1 · Critical',
  P2High: 'P2 · High',
  P3Medium: 'P3 · Medium',
  P4Low: 'P4 · Low',
};
