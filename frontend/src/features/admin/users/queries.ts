import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../../api/client';
import { useApi } from '../../../api/apiContext';
import { meQueryKey } from '../../../auth/useMe';

export type User = Schemas['UserDto'];
export type Assignment = Schemas['AssignmentDto'];

// Under the 'users' root that Registrations also uses: a decision on either page refreshes the other.
export const userAdminKeys = {
  all: ['users'] as const,
  list: ['users', 'admin-list'] as const,
  activeAssignments: ['users', 'admin-list', 'assignments'] as const,
  detail: (id: string) => ['users', 'detail', id] as const,
  assignments: (id: string) => ['users', 'detail', id, 'assignments'] as const,
};

/** Every account, by name (decision 3a: dozens to hundreds, so the grid filters and sorts in the browser). */
export function useAllUsers() {
  const api = useApi();
  return useQuery({ queryKey: userAdminKeys.list, queryFn: () => unwrap(api.GET('/api/users')), staleTime: 30_000 });
}

/** Every active assignment, with names: the list's "Primary position" column, one call for all users. */
export function useActiveAssignments() {
  const api = useApi();
  return useQuery({
    queryKey: userAdminKeys.activeAssignments,
    queryFn: () => unwrap(api.GET('/api/org/assignments')),
    staleTime: 30_000,
  });
}

export function useUser(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: userAdminKeys.detail(id),
    queryFn: () => unwrap(api.GET('/api/users/{id}', { params: { path: { id } } })),
  });
}

/** One user's assignments, current and ended (the page shows both). */
export function useUserAssignments(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: userAdminKeys.assignments(id),
    queryFn: () => unwrap(api.GET('/api/org/assignments', { params: { query: { userId: id, includeEnded: true } } })),
  });
}

/**
 * Every command refreshes everything under 'users' when it's done, whether it worked or lost a race: the page then
 * shows what's true now. "Me" too, since an admin may be changing their own positions.
 */
function useUserCommand<TVariables, TResult>(send: (variables: TVariables) => Promise<TResult>) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: userAdminKeys.all });
      void queryClient.invalidateQueries({ queryKey: meQueryKey });
    },
  });
}

export function useSetUserActive() {
  const api = useApi();
  return useUserCommand(({ user, active, reason }: { user: User; active: boolean; reason?: string }) =>
    active
      ? unwrap(
          api.POST('/api/users/{id}/reactivate', { params: { path: { id: user.id } }, headers: ifMatch(user.eTag) }),
        )
      : unwrap(
          api.POST('/api/users/{id}/deactivate', {
            params: { path: { id: user.id } },
            headers: ifMatch(user.eTag),
            body: { reason: reason ?? null },
          }),
        ),
  );
}

export function useAssignPosition() {
  const api = useApi();
  return useUserCommand(
    ({ userId, positionId, makePrimary }: { userId: string; positionId: number; makePrimary: boolean }) =>
      unwrap(api.POST('/api/org/assignments', { body: { userId, positionId, makePrimary } })),
  );
}

export function useMakePrimary() {
  const api = useApi();
  return useUserCommand((assignment: Assignment) =>
    unwrap(api.POST('/api/org/assignments/{id}/make-primary', { params: { path: { id: assignment.id } } })),
  );
}

export function useEndAssignment() {
  const api = useApi();
  return useUserCommand(({ assignment, newPrimaryId }: { assignment: Assignment; newPrimaryId: number | null }) =>
    unwrap(
      api.POST('/api/org/assignments/{id}/end', {
        params: { path: { id: assignment.id } },
        body: { newPrimaryAssignmentId: newPrimaryId },
      }),
    ),
  );
}
