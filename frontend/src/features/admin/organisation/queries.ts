import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../../api/client';
import { useApi } from '../../../api/apiContext';

export type DepartmentNode = Schemas['DepartmentNodeDto'];
export type Department = Schemas['DepartmentDto'];
export type Position = Schemas['PositionDto'];
export type Assignment = Schemas['AssignmentDto'];

// Under 'org', which the approve dialog's position options also use: a change here refreshes them too.
export const orgKeys = {
  all: ['org'] as const,
  tree: ['org', 'departments'] as const,
  department: (id: number) => ['org', 'department', id] as const,
  positions: ['org', 'positions', 'all'] as const,
  holders: ['org', 'holders'] as const,
};

export function useDepartmentTree() {
  const api = useApi();
  return useQuery({ queryKey: orgKeys.tree, queryFn: () => unwrap(api.GET('/api/org/departments')) });
}

/** One department with its version (to edit) and who created and last changed it. */
export function useDepartment(id: number | null) {
  const api = useApi();
  return useQuery({
    queryKey: orgKeys.department(id ?? 0),
    queryFn: () => unwrap(api.GET('/api/org/departments/{id}', { params: { path: { id: id ?? 0 } } })),
    enabled: id !== null,
  });
}

/** Every position (one call): the selected department's list and the "reports to" choices both come from it. */
export function useAllPositions() {
  const api = useApi();
  return useQuery({ queryKey: orgKeys.positions, queryFn: () => unwrap(api.GET('/api/org/positions')) });
}

/** Every active assignment with names: who holds each position (decision 11a, joined in the browser). */
export function useHolders() {
  const api = useApi();
  return useQuery({ queryKey: orgKeys.holders, queryFn: () => unwrap(api.GET('/api/org/assignments')) });
}

/** Every command refreshes the organisation, and the users' pages (their positions' titles), whether it worked or lost a race. */
function useOrgCommand<TVariables, TResult>(send: (variables: TVariables) => Promise<TResult>) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: orgKeys.all });
      void queryClient.invalidateQueries({ queryKey: ['users'] });
    },
  });
}

export function useCreateDepartment() {
  const api = useApi();
  return useOrgCommand((body: Schemas['CreateDepartmentDto']) => unwrap(api.POST('/api/org/departments', { body })));
}

export function useUpdateDepartment() {
  const api = useApi();
  return useOrgCommand(({ department, body }: { department: Department; body: Schemas['UpdateDepartmentDto'] }) =>
    unwrap(
      api.PUT('/api/org/departments/{id}', {
        params: { path: { id: department.id } },
        headers: ifMatch(department.eTag),
        body,
      }),
    ),
  );
}

export function useSetDepartmentActive() {
  const api = useApi();
  return useOrgCommand(({ department, active }: { department: Department; active: boolean }) => {
    const options = { params: { path: { id: department.id } }, headers: ifMatch(department.eTag) };
    return unwrap(
      active
        ? api.POST('/api/org/departments/{id}/reactivate', options)
        : api.POST('/api/org/departments/{id}/deactivate', options),
    );
  });
}

export function useCreatePosition() {
  const api = useApi();
  return useOrgCommand((body: Schemas['CreatePositionDto']) => unwrap(api.POST('/api/org/positions', { body })));
}

export function useUpdatePosition() {
  const api = useApi();
  return useOrgCommand(({ position, body }: { position: Position; body: Schemas['UpdatePositionDto'] }) =>
    unwrap(
      api.PUT('/api/org/positions/{id}', {
        params: { path: { id: position.id } },
        headers: ifMatch(position.eTag),
        body,
      }),
    ),
  );
}

export function useSetPositionActive() {
  const api = useApi();
  return useOrgCommand(({ position, active }: { position: Position; active: boolean }) => {
    const options = { params: { path: { id: position.id } }, headers: ifMatch(position.eTag) };
    return unwrap(
      active
        ? api.POST('/api/org/positions/{id}/reactivate', options)
        : api.POST('/api/org/positions/{id}/deactivate', options),
    );
  });
}
