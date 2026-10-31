import { useQuery } from '@tanstack/react-query';
import { unwrap } from '../../api/client';
import { useApi } from '../../api/apiContext';

/** How many rows each Dashboard panel shows; the count comes from the page's totalCount. */
export const previewSize = 5;

export const requestKeys = {
  mine: ['requests', 'mine', previewSize] as const,
  awaitingMe: ['requests', 'awaiting-me', previewSize] as const,
};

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
