import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, makeMe, makeUser, problem } from './server';

// A fake DevGate admin API (P4-4) with state, so a test sees its own writes on the next read.

export const admin = makeMe({ displayName: 'Ada Admin', roles: ['Admin', 'Requester'], assignments: [] });
export const adminUser = makeUser({
  id: admin.id,
  displayName: 'Ada Admin',
  email: 'ada@forgesuite.local',
  status: 'Active',
});

/** The plaintext an issue or a rotation returns: tests look for it everywhere it must not be. */
export const issuedSecret = 'fsk_7GqK2mXv9TbA_S3cr3t-only-shown-once-0123456789abcdefABCD';

export function makeClient(overrides: Partial<Schemas['ClientDto']> = {}): Schemas['ClientDto'] {
  return {
    id: 'c1',
    name: 'Partner shop',
    description: 'Online shop',
    ownerUserId: admin.id,
    ownerName: 'Ada Admin',
    contactEmail: 'dev@partner.example',
    isActive: true,
    scopes: ['stock.read'],
    planId: 1,
    planCode: 'FREE',
    createdAtUtc: '2026-11-01T09:00:00Z',
    updatedAtUtc: '2026-11-01T09:00:00Z',
    eTag: '"5"',
    ...overrides,
  };
}

export function makeKey(overrides: Partial<Schemas['ApiKeyDto']> = {}): Schemas['ApiKeyDto'] {
  return {
    keyId: 'AbCdEfGh1234',
    display: 'fsk_AbCdEfGh1234_…wxyz',
    status: 'Active',
    createdAtUtc: '2026-11-01T09:05:00Z',
    createdBy: admin.id,
    expiresAtUtc: '2027-11-01T09:05:00Z',
    revokedAtUtc: null,
    revokeReason: null,
    replacedByKeyId: null,
    lastUsedAtUtc: null,
    ...overrides,
  };
}

export const scopes: Schemas['ApiScopeDto'][] = [
  { id: 1, name: 'stock.read', description: 'Read stock balances', isActive: true },
  { id: 2, name: 'stock.reserve', description: 'Reserve and release stock', isActive: true },
  { id: 5, name: 'usage.read', description: "Read this client's own usage", isActive: true },
  { id: 9, name: 'legacy.export', description: 'Old export', isActive: false },
];

export const plans: Schemas['SubscriptionPlanDto'][] = [
  {
    id: 1,
    code: 'FREE',
    name: 'Free',
    monthlyQuota: 10_000,
    algorithm: 'FixedWindow',
    permitLimit: 60,
    windowSeconds: 60,
    isActive: true,
  },
  {
    id: 2,
    code: 'STANDARD',
    name: 'Standard',
    monthlyQuota: 1_000_000,
    algorithm: 'SlidingWindow',
    permitLimit: 600,
    windowSeconds: 60,
    isActive: true,
  },
  {
    id: 3,
    code: 'ENTERPRISE',
    name: 'Enterprise',
    monthlyQuota: null,
    algorithm: 'TokenBucket',
    permitLimit: 3000,
    windowSeconds: 60,
    isActive: true,
  },
];

export interface Sent {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

/** Every DevGate admin endpoint the screens use, over `state`; `sent` records the writes. */
export function devGateHandlers(state: { clients: Schemas['ClientDto'][]; keys: Schemas['ApiKeyDto'][] }) {
  const sent: Sent[] = [];
  const record = async (request: Request, path: string) => {
    const body: unknown = request.headers.get('Content-Type')?.includes('json') ? await request.json() : null;
    sent.push({ method: request.method, path, ifMatch: request.headers.get('If-Match'), body });
    return body as Record<string, unknown> | null;
  };
  const find = (id: string) => state.clients.find((c) => c.id === id);
  const replace = (next: Schemas['ClientDto']) => {
    state.clients = state.clients.map((c) => (c.id === next.id ? next : c));
    return HttpResponse.json(next);
  };
  const bump = (client: Schemas['ClientDto']) => `"${String(Number(client.eTag.replaceAll('"', '')) + 1)}"`;

  const handlers = [
    http.get(api('/api/users/me'), () => HttpResponse.json(admin)),
    http.get(api('/api/users'), () => HttpResponse.json([adminUser])),
    http.get(api('/api/scopes'), () => HttpResponse.json(scopes)),
    http.get(api('/api/plans'), () => HttpResponse.json(plans)),
    http.get(api('/api/clients'), () => HttpResponse.json(state.clients)),
    http.get(api('/api/clients/:id'), ({ params }) => {
      const client = find(String(params.id));
      return client ? HttpResponse.json(client) : problem(404, 'client.not_found');
    }),
    http.post(api('/api/clients'), async ({ request }) => {
      const body = (await record(request, '/api/clients')) as Schemas['CreateClientDto'];
      const created = makeClient({
        id: 'c-new',
        name: body.name,
        description: body.description,
        contactEmail: body.contactEmail,
        scopes: [],
        eTag: '"1"',
      });
      state.clients = [...state.clients, created];
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(api('/api/clients/:id'), async ({ request, params }) => {
      const body = (await record(request, `/api/clients/${String(params.id)}`)) as Schemas['UpdateClientDto'];
      const client = find(String(params.id));
      if (!client) return problem(404, 'client.not_found');
      if (request.headers.get('If-Match') !== client.eTag) return problem(412, 'concurrency.stale');
      return replace({
        ...client,
        name: body.name,
        description: body.description,
        contactEmail: body.contactEmail,
        eTag: bump(client),
      });
    }),
    http.put(api('/api/clients/:id/scopes'), async ({ request, params }) => {
      const body = (await record(request, `/api/clients/${String(params.id)}/scopes`)) as { scopes: string[] };
      const client = find(String(params.id));
      if (!client) return problem(404, 'client.not_found');
      if (request.headers.get('If-Match') !== client.eTag) return problem(412, 'concurrency.stale');
      return replace({ ...client, scopes: [...body.scopes].sort(), eTag: bump(client) });
    }),
    http.put(api('/api/clients/:id/plan'), async ({ request, params }) => {
      const body = (await record(request, `/api/clients/${String(params.id)}/plan`)) as { planId: number };
      const client = find(String(params.id));
      const plan = plans.find((p) => p.id === body.planId);
      if (!client || !plan) return problem(404, 'client.not_found');
      return replace({ ...client, planId: plan.id, planCode: plan.code, eTag: bump(client) });
    }),
    http.post(api('/api/clients/:id/deactivate'), async ({ request, params }) => {
      await record(request, `/api/clients/${String(params.id)}/deactivate`);
      const client = find(String(params.id));
      return client ? replace({ ...client, isActive: false, eTag: bump(client) }) : problem(404, 'client.not_found');
    }),
    http.get(api('/api/clients/:id/keys'), () => HttpResponse.json(state.keys)),
    http.post(api('/api/clients/:id/keys'), async ({ request, params }) => {
      await record(request, `/api/clients/${String(params.id)}/keys`);
      const key = makeKey({ keyId: 'NewKey000001', display: 'fsk_NewKey000001_…ABCD' });
      state.keys = [...state.keys, key];
      return HttpResponse.json(
        { key, apiKey: issuedSecret, warning: 'This is the only time the key is shown.' },
        { status: 201 },
      );
    }),
    http.post(api('/api/clients/:id/keys/:keyId/rotate'), async ({ request, params }) => {
      await record(request, `/api/clients/${String(params.id)}/keys/${String(params.keyId)}/rotate`);
      const key = makeKey({ keyId: 'Rotated00001', display: 'fsk_Rotated00001_…ABCD' });
      state.keys = [
        ...state.keys.map((k) =>
          k.keyId === params.keyId ? { ...k, status: 'Retiring' as const, replacedByKeyId: key.keyId } : k,
        ),
        key,
      ];
      return HttpResponse.json(
        { key, apiKey: issuedSecret, warning: 'This is the only time the key is shown.' },
        { status: 201 },
      );
    }),
    http.post(api('/api/clients/:id/keys/:keyId/revoke'), async ({ request, params }) => {
      const body = (await record(request, `/api/clients/${String(params.id)}/keys/${String(params.keyId)}/revoke`)) as {
        reason: string | null;
      };
      const key = state.keys.find((k) => k.keyId === params.keyId);
      if (!key) return problem(404, 'key.not_found');
      if (key.status === 'Revoked') return problem(409, 'key.already_revoked');
      const revoked = {
        ...key,
        status: 'Revoked' as const,
        revokeReason: body.reason,
        revokedAtUtc: '2026-11-10T10:00:00Z',
      };
      state.keys = state.keys.map((k) => (k.keyId === key.keyId ? revoked : k));
      return HttpResponse.json(revoked);
    }),
  ];
  return { handlers, sent };
}

export function makeUsage(overrides: Partial<Schemas['ClientUsageDto']> = {}): Schemas['ClientUsageDto'] {
  const day = (date: string, requests: number, rateLimited = 0): Schemas['UsageDayDto'] => ({
    date,
    requests,
    units: requests - rateLimited,
    succeeded: requests - rateLimited,
    clientErrors: 0,
    rateLimited,
    serverErrors: 0,
    averageDurationMs: 12,
    maxDurationMs: 40,
  });
  return {
    clientId: 'c1',
    plan: 'FREE',
    fromUtc: '2026-11-08T00:00:00Z',
    toUtc: '2026-11-10T12:00:00Z',
    days: [day('2026-11-08', 0), day('2026-11-09', 5), day('2026-11-10', 12, 2)],
    topRoutes: [
      { httpMethod: 'GET', routeTemplate: 'external/v1/whoami', requests: 10, averageDurationMs: 8 },
      { httpMethod: 'GET', routeTemplate: 'external/v1/stock/balances', requests: 7, averageDurationMs: 21 },
    ],
    monthToDate: { monthStart: '2026-11-01', units: 8_500, monthlyQuota: 10_000, percentUsed: 85 },
    ...overrides,
  };
}
