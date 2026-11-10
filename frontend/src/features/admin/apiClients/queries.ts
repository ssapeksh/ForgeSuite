import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../../api/client';
import { useApi } from '../../../api/apiContext';
import { isConcurrencyConflict } from '../../../api/problem';

export type ApiClient = Schemas['ClientDto'];
export type ApiKey = Schemas['ApiKeyDto'];
export type IssuedKey = Schemas['IssuedKeyDto'];
export type AuditRecord = Schemas['AdminAuditRecordDto'];
export type Scope = Schemas['ApiScopeDto'];
export type Plan = Schemas['SubscriptionPlanDto'];
export type ClientUsage = Schemas['ClientUsageDto'];
export type UsageDay = Schemas['UsageDayDto'];
export type ClientInput = Schemas['UpdateClientDto'];

export const clientKeys = {
  all: ['api-clients'] as const,
  list: ['api-clients', 'list'] as const,
  detail: (id: string) => ['api-clients', id] as const,
  keys: (id: string) => ['api-clients', id, 'keys'] as const,
  audit: (id: string) => ['api-clients', id, 'audit'] as const,
  usage: (id: string, days: number) => ['api-clients', id, 'usage', days] as const,
  scopes: ['devgate', 'scopes'] as const,
  plans: ['devgate', 'plans'] as const,
  activeUsers: ['users', 'Active'] as const,
};

/** Every client, by name (P4-4 decision 8a: dozens, not thousands, so the grid sorts and filters in the browser). */
export function useClients() {
  const api = useApi();
  return useQuery({ queryKey: clientKeys.list, queryFn: () => unwrap(api.GET('/api/clients')), staleTime: 30_000 });
}

export function useClient(id: string) {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.detail(id),
    queryFn: () => unwrap(api.GET('/api/clients/{id}', { params: { path: { id } } })),
    staleTime: 30_000,
  });
}

/** Keys by id and hint, never secrets. Refetched on focus (decision 7a): a key may have expired since. */
export function useClientKeys(id: string, enabled: boolean) {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.keys(id),
    queryFn: () => unwrap(api.GET('/api/clients/{id}/keys', { params: { path: { id } } })),
    enabled,
  });
}

export function useClientAudit(id: string, enabled: boolean) {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.audit(id),
    queryFn: () => unwrap(api.GET('/api/clients/{id}/audit', { params: { path: { id } } })),
    enabled,
  });
}

export const usageRanges = [7, 30, 90] as const;
export type UsageRange = (typeof usageRanges)[number];

/** Usage over the last <paramref name="days"/> days; every 60 s while its tab is open (records arrive within ~2 s). */
export function useClientUsage(id: string, days: UsageRange, enabled: boolean) {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.usage(id, days),
    queryFn: () => {
      const to = new Date();
      const from = new Date(to.getTime() - days * 24 * 60 * 60 * 1000);
      return unwrap(
        api.GET('/api/clients/{id}/usage', {
          params: { path: { id }, query: { fromUtc: from.toISOString(), toUtc: to.toISOString() } },
        }),
      );
    },
    enabled,
    refetchInterval: 60_000,
  });
}

export function useScopes() {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.scopes,
    queryFn: () => unwrap(api.GET('/api/scopes')),
    staleTime: 5 * 60_000,
  });
}

export function usePlans() {
  const api = useApi();
  return useQuery({ queryKey: clientKeys.plans, queryFn: () => unwrap(api.GET('/api/plans')), staleTime: 5 * 60_000 });
}

/** Who can own a client (decision 3a): Active ForgeSuite users, by name. Also names the actors in the audit. */
export function useActiveUsers() {
  const api = useApi();
  return useQuery({
    queryKey: clientKeys.activeUsers,
    queryFn: async () => {
      const users = await unwrap(api.GET('/api/users', { params: { query: { status: 'Active' } } }));
      return [...users].sort((a, b) => a.displayName.localeCompare(b.displayName));
    },
    staleTime: 5 * 60_000,
  });
}

/**
 * A change to one client. Success or a conflict (someone else changed it first: 412, ADR-004) refreshes everything
 * about the client, so the screen shows the current state; other errors stay in the dialog to be fixed.
 */
function useClientChange<TVariables, TResult>(
  clientId: (variables: TVariables) => string,
  send: (v: TVariables) => Promise<TResult>,
) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: send,
    onSettled: (_data, error, variables) => {
      if (!error || isConcurrencyConflict(error)) {
        void queryClient.invalidateQueries({ queryKey: clientKeys.detail(clientId(variables)) });
        void queryClient.invalidateQueries({ queryKey: clientKeys.list });
      }
    },
  });
}

export function useRegisterClient() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (body: ClientInput & { planId: number | null }) => unwrap(api.POST('/api/clients', { body })),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: clientKeys.list }),
  });
}

export function useUpdateClient() {
  const api = useApi();
  return useClientChange(
    ({ client }: { client: ApiClient; body: ClientInput }) => client.id,
    ({ client, body }) =>
      unwrap(
        api.PUT('/api/clients/{id}', { params: { path: { id: client.id } }, headers: ifMatch(client.eTag), body }),
      ),
  );
}

export function useSetClientActive() {
  const api = useApi();
  return useClientChange(
    ({ client }: { client: ApiClient; active: boolean }) => client.id,
    ({ client, active }) =>
      unwrap(
        api.POST(active ? '/api/clients/{id}/reactivate' : '/api/clients/{id}/deactivate', {
          params: { path: { id: client.id } },
          headers: ifMatch(client.eTag),
        }),
      ),
  );
}

export function useSetScopes() {
  const api = useApi();
  return useClientChange(
    ({ client }: { client: ApiClient; scopes: string[] }) => client.id,
    ({ client, scopes }) =>
      unwrap(
        api.PUT('/api/clients/{id}/scopes', {
          params: { path: { id: client.id } },
          headers: ifMatch(client.eTag),
          body: { scopes },
        }),
      ),
  );
}

export function useChangePlan() {
  const api = useApi();
  return useClientChange(
    ({ client }: { client: ApiClient; planId: number }) => client.id,
    ({ client, planId }) =>
      unwrap(
        api.PUT('/api/clients/{id}/plan', {
          params: { path: { id: client.id } },
          headers: ifMatch(client.eTag),
          body: { planId },
        }),
      ),
  );
}

/**
 * Issuing and rotating return the key's plaintext, the only time it ever exists outside the partner's hands. It must
 * not linger in TanStack Query's caches (decision 2a): gcTime 0 removes the finished mutation (and its result) as soon
 * as nothing observes it, and the dialog that shows the key calls reset() once it has copied the key into its own state.
 */
const secretMutation = { gcTime: 0 } as const;

export function useIssueKey() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    ...secretMutation,
    mutationFn: ({ clientId, expiresAtUtc }: { clientId: string; expiresAtUtc: string | null }) =>
      unwrap(api.POST('/api/clients/{id}/keys', { params: { path: { id: clientId } }, body: { expiresAtUtc } })),
    onSettled: (_data, _error, { clientId }) =>
      void queryClient.invalidateQueries({ queryKey: clientKeys.detail(clientId) }),
  });
}

export function useRotateKey() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    ...secretMutation,
    mutationFn: ({ clientId, keyId, graceHours }: { clientId: string; keyId: string; graceHours: number }) =>
      unwrap(
        api.POST('/api/clients/{id}/keys/{keyId}/rotate', {
          params: { path: { id: clientId, keyId } },
          body: { graceHours, expiresAtUtc: null },
        }),
      ),
    onSettled: (_data, _error, { clientId }) =>
      void queryClient.invalidateQueries({ queryKey: clientKeys.detail(clientId) }),
  });
}

export function useRevokeKey() {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ clientId, keyId, reason }: { clientId: string; keyId: string; reason: string | null }) =>
      unwrap(
        api.POST('/api/clients/{id}/keys/{keyId}/revoke', {
          params: { path: { id: clientId, keyId } },
          body: { reason },
        }),
      ),
    onSettled: (_data, _error, { clientId }) =>
      void queryClient.invalidateQueries({ queryKey: clientKeys.detail(clientId) }),
  });
}
