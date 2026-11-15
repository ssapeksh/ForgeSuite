import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../../api/client';
import { useApi } from '../../../api/apiContext';
import type { Flow } from './flowForm';

export const flowKeys = {
  all: ['approval-flows'] as const,
  list: ['approval-flows', 'list'] as const,
  detail: (key: string) => ['approval-flows', 'detail', key] as const,
  versions: (key: string) => ['approval-flows', 'detail', key, 'versions'] as const,
  // Shared with Admin › Organisation's keys, so an org change refreshes the position names here too.
  positions: ['org', 'positions', 'all'] as const,
  departments: ['org', 'departments'] as const,
};

/** The current version of every flow, active and deactivated, by key. */
export function useFlows() {
  const api = useApi();
  return useQuery({ queryKey: flowKeys.list, queryFn: () => unwrap(api.GET('/api/approval-flows')) });
}

export function useFlow(key: string) {
  const api = useApi();
  return useQuery({
    queryKey: flowKeys.detail(key),
    queryFn: () => unwrap(api.GET('/api/approval-flows/{key}', { params: { path: { key } } })),
  });
}

/** Every version, newest first (decision 5a: read-only history). */
export function useFlowVersions(key: string) {
  const api = useApi();
  return useQuery({
    queryKey: flowKeys.versions(key),
    queryFn: () => unwrap(api.GET('/api/approval-flows/{key}/versions', { params: { path: { key } } })),
  });
}

/** Positions and departments: names for fixed-position steps, and the choices in the editor. */
export function useOrgNames() {
  const api = useApi();
  const positions = useQuery({ queryKey: flowKeys.positions, queryFn: () => unwrap(api.GET('/api/org/positions')) });
  const departments = useQuery({
    queryKey: flowKeys.departments,
    queryFn: () => unwrap(api.GET('/api/org/departments')),
  });
  return { positions, departments };
}

/**
 * Refreshes the flows after a command. `keepOnError`: the editor keeps the admin's unsaved form when a save loses a race
 * (it offers Reload instead), so it refreshes only on success; refreshing on the 412 would remount the form on the
 * newer version and lose their edits. The (de)activate dialog has nothing to keep, so it refreshes either way.
 */
function useFlowCommand<TVariables>(send: (variables: TVariables) => Promise<Flow>, keepOnError = false) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSettled: (_data, error) => {
      if (error === null || !keepOnError) void queryClient.invalidateQueries({ queryKey: flowKeys.all });
    },
  });
}

export function useCreateFlow() {
  const api = useApi();
  return useFlowCommand(
    (body: Schemas['CreateApprovalFlowDto']) => unwrap(api.POST('/api/approval-flows', { body })),
    true,
  );
}

/** Saves the next version on top of the one the admin edited (If-Match: its ETag). */
export function useUpdateFlow() {
  const api = useApi();
  return useFlowCommand(
    ({ flow, body }: { flow: Flow; body: Schemas['UpdateApprovalFlowDto'] }) =>
      unwrap(
        api.PUT('/api/approval-flows/{key}', {
          params: { path: { key: flow.key } },
          headers: ifMatch(flow.eTag),
          body,
        }),
      ),
    true,
  );
}

export function useSetFlowActive() {
  const api = useApi();
  return useFlowCommand(({ flow, active }: { flow: Flow; active: boolean }) => {
    const options = { params: { path: { key: flow.key } }, headers: ifMatch(flow.eTag) };
    return unwrap(
      active
        ? api.POST('/api/approval-flows/{key}/reactivate', options)
        : api.POST('/api/approval-flows/{key}/deactivate', options),
    );
  });
}
