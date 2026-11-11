import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';

export type Request = Schemas['RequestResponseDto'];
export type RequestStatus = Schemas['RequestStatus'];
// The generated enum includes null (ISSUE-032); a request always has one.
export type RequestPriority = NonNullable<Schemas['RequestPriority']>;
export type RequestLine = Schemas['RequestLineDto'];
export type HistoryEntry = Schemas['RequestHistoryEntryDto'];

/** The list's three views (P6-1 decision 2a): everything I may see (ADR-013), my own, or waiting for me. */
export type RequestView = 'all' | 'mine' | 'awaiting';

export interface RequestListQuery {
  view: RequestView;
  status?: RequestStatus | undefined;
  page: number;
  pageSize: number;
}

export const requestKeys = {
  // The Dashboard's two panels use ['requests', …] too, so invalidating `all` refreshes them as well.
  all: ['requests'] as const,
  list: (query: RequestListQuery) => ['requests', 'list', query] as const,
  detail: (id: string) => ['requests', 'detail', id] as const,
  part: (id: string, part: 'lines' | 'history') => ['requests', 'detail', id, part] as const,
};

/** One page of requests for the view. "Waiting for me" has its own endpoint, oldest first, and no status filter. */
export function useRequests(query: RequestListQuery) {
  const api = useApi();
  const paging = { page: query.page, pageSize: query.pageSize };
  return useQuery({
    queryKey: requestKeys.list(query),
    queryFn: () =>
      unwrap(
        query.view === 'awaiting'
          ? api.GET('/api/requests/awaiting-my-approval', { params: { query: paging } })
          : api.GET('/api/requests', {
              params: {
                query: {
                  ...paging,
                  ...(query.view === 'mine' ? { createdByMe: true } : {}),
                  ...(query.status ? { status: query.status } : {}),
                },
              },
            }),
      ),
    placeholderData: keepPreviousData,
    staleTime: 15_000,
  });
}

export function useRequest(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: requestKeys.detail(id),
    queryFn: () => unwrap(api.GET('/api/requests/{id}', { params: { path: { id } } })),
    retry: false, // a 404 (not there, or not yours to see, ADR-013) won't get better by asking again
  });
}

/** A stock request's lines, as StockPilot's catalog describes them now (ADR-008); other requests have none. */
export function useRequestLines(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: requestKeys.part(id, 'lines'),
    queryFn: () => unwrap(api.GET('/api/requests/{id}/lines', { params: { path: { id } } })),
  });
}

/** The kinds of request (P6-2): which exist, and which need stock lines (ADR-008). Reference data: cached for a while. */
export function useRequestTypes() {
  const api = useApi();
  return useQuery({
    queryKey: ['request-types'] as const,
    queryFn: () => unwrap(api.GET('/api/request-types')),
    staleTime: 10 * 60_000,
  });
}

export function useRequestHistory(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: requestKeys.part(id, 'history'),
    queryFn: () => unwrap(api.GET('/api/requests/{id}/history', { params: { path: { id } } })),
  });
}

export const statusLabels: Record<RequestStatus, string> = {
  Draft: 'Draft',
  PendingApproval: 'Pending approval',
  Approved: 'Approved',
  Rejected: 'Rejected',
};

export const statusColors: Record<RequestStatus, 'default' | 'warning' | 'success' | 'error'> = {
  Draft: 'default',
  PendingApproval: 'warning',
  Approved: 'success',
  Rejected: 'error',
};

export const priorityLabels: Record<RequestPriority, string> = {
  Low: 'Low',
  Normal: 'Normal',
  High: 'High',
  Urgent: 'Urgent',
};

export const actionLabels: Record<Schemas['RequestAction'], string> = {
  Created: 'Created',
  Updated: 'Edited',
  Submitted: 'Submitted for approval',
  StepApproved: 'Step approved',
  Approved: 'Approved',
  Rejected: 'Rejected',
};

/** The step waiting for a decision now, if any. */
export const currentStep = (request: Request) => request.approvalSteps.find((step) => step.status === 'Pending');
