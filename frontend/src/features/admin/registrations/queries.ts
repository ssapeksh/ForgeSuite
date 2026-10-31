import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../../api/client';
import { useApi } from '../../../api/apiContext';
import { isConcurrencyConflict } from '../../../api/problem';
import { hasRole, Roles } from '../../../auth/roles';
import { useMe } from '../../../auth/useMe';

export type User = Schemas['UserDto'];
export type RegistrationStatus = Extract<Schemas['UserStatus'], 'Pending' | 'Rejected'>;

export const userKeys = {
  all: ['users'] as const,
  byStatus: (status: RegistrationStatus) => ['users', status] as const,
  positionOptions: ['org', 'position-options'] as const,
};

/** Registrations in one status, oldest first (first come, first served). Admins only: the query stays off for others. */
export function useRegistrations(status: RegistrationStatus) {
  const api = useApi();
  const { data: me } = useMe();
  return useQuery({
    queryKey: userKeys.byStatus(status),
    queryFn: async () => {
      const users = await unwrap(api.GET('/api/users', { params: { query: { status } } }));
      return [...users].sort((a, b) => a.createdAtUtc.localeCompare(b.createdAtUtc));
    },
    enabled: hasRole(me, Roles.Admin),
    staleTime: 30_000,
  });
}

export interface PositionOption {
  id: number;
  title: string;
  departmentName: string;
  rank: number;
}

type Department = Schemas['DepartmentNodeDto'];

function activeDepartmentNames(nodes: Department[], names = new Map<number, string>()): Map<number, string> {
  for (const node of nodes) {
    if (node.isActive) names.set(node.id, node.name);
    activeDepartmentNames(node.children, names);
  }
  return names;
}

/** Active positions in active departments, grouped by department and senior first: what an approval may assign. */
export function usePositionOptions(enabled: boolean) {
  const api = useApi();
  return useQuery({
    queryKey: userKeys.positionOptions,
    queryFn: async (): Promise<PositionOption[]> => {
      const [positions, departments] = await Promise.all([
        unwrap(api.GET('/api/org/positions')),
        unwrap(api.GET('/api/org/departments')),
      ]);
      const departmentNames = activeDepartmentNames(departments);
      return positions
        .flatMap((p) => {
          const departmentName = departmentNames.get(p.departmentId);
          return p.isActive && departmentName ? [{ id: p.id, title: p.title, departmentName, rank: p.rank }] : [];
        })
        .sort((a, b) => a.departmentName.localeCompare(b.departmentName) || b.rank - a.rank);
    },
    enabled,
    staleTime: 5 * 60_000,
  });
}

/**
 * What the screen does after a decision. A conflict (another admin decided first, ADR-004) isn't an error the admin
 * can fix in the dialog: the list is refreshed so they see the current state.
 */
function useDecision<TVariables extends { user: User }>(send: (variables: TVariables) => Promise<User>) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSettled: (_data, error) => {
      if (!error || isConcurrencyConflict(error)) void queryClient.invalidateQueries({ queryKey: userKeys.all });
    },
  });
}

export function useApproveUser() {
  const api = useApi();
  return useDecision(({ user, positionId }: { user: User; positionId: number | null }) =>
    unwrap(
      api.POST('/api/users/{id}/approve', {
        params: { path: { id: user.id } },
        headers: ifMatch(user.eTag),
        body: { positionId },
      }),
    ),
  );
}

export function useRejectUser() {
  const api = useApi();
  return useDecision(({ user, reason }: { user: User; reason: string }) =>
    unwrap(
      api.POST('/api/users/{id}/reject', {
        params: { path: { id: user.id } },
        headers: ifMatch(user.eTag),
        body: { reason },
      }),
    ),
  );
}
