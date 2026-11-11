// Admin › Users fixtures (P6-4a): a small in-memory Core that checks If-Match and records every write.
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, makeMe, makeUser, orgHandlers, problem, server } from './server';

type User = Schemas['UserDto'];
type Assignment = Schemas['AssignmentDto'];

export const ada = makeMe({ id: 'u-ada', displayName: 'Ada Admin', roles: ['Admin', 'Requester'], assignments: [] });
export const adaUser = makeUser({
  id: 'u-ada',
  displayName: 'Ada Admin',
  status: 'Active',
  email: 'ada@example.com',
  eTag: '"1"',
});

export const dan = makeUser({
  id: 'u-dan',
  displayName: 'Dan Finance',
  email: 'dan@example.com',
  status: 'Active',
  eTag: '"5"',
  lastSeenAtUtc: '2026-11-10T09:00:00Z',
});
export const eve = makeUser({
  id: 'u-eve',
  displayName: 'Eve Former',
  email: 'eve@example.com',
  status: 'Deactivated',
  statusReason: 'Left the company',
  eTag: '"9"',
});
export const pat = makeUser({ id: 'u-pat', displayName: 'Pat Pending', status: 'Pending', eTag: '"2"' });

// The positions orgHandlers() serves: 11 Finance Analyst and 12 Head of Finance (Finance), 21 Infra Engineer (IT).
const positions: Record<number, { title: string; departmentId: number; departmentName: string }> = {
  11: { title: 'Finance Analyst', departmentId: 1, departmentName: 'Finance' },
  12: { title: 'Head of Finance', departmentId: 1, departmentName: 'Finance' },
  21: { title: 'Infra Engineer', departmentId: 2, departmentName: 'IT' },
};

export function makeAssignment(overrides: Partial<Assignment> & { positionId: number; userId: string }): Assignment {
  const position = positions[overrides.positionId] ?? {
    title: 'Somewhere',
    departmentId: 9,
    departmentName: 'Elsewhere',
  };
  return {
    id: 100 + overrides.positionId,
    userDisplayName: 'Someone',
    positionTitle: position.title,
    departmentId: position.departmentId,
    departmentName: position.departmentName,
    isPrimary: false,
    startsOnUtc: '2026-10-01T09:00:00Z',
    endsOnUtc: null,
    createdBy: 'u-ada',
    createdByName: 'Ada Admin',
    updatedBy: 'u-ada',
    updatedByName: 'Ada Admin',
    ...overrides,
  };
}

export interface Sent {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

export interface CoreState {
  users: User[];
  assignments: Assignment[];
}

const bump = (eTag: string) => `"${String(Number(eTag.replaceAll('"', '')) + 1)}"`;

/** Serves `state` (changed by the commands, so a refetch shows the result); `sent` records each write in order. */
export function serveCore(state: CoreState, me = ada) {
  const sent: Sent[] = [];
  const record = async (request: Request) => {
    const body: unknown = request.headers.get('Content-Type')?.includes('json') ? await request.json() : null;
    sent.push({
      method: request.method,
      path: new URL(request.url).pathname,
      ifMatch: request.headers.get('If-Match'),
      body,
    });
    return body as Record<string, unknown> | null;
  };
  const userOf = (id: string) => state.users.find((u) => u.id === id);
  const setStatus = async (request: Request, id: string, status: Schemas['UserStatus']) => {
    const body = await record(request);
    const user = userOf(id);
    if (!user) return problem(404, 'user.not_found');
    if (request.headers.get('If-Match') !== user.eTag) return problem(412, 'concurrency.stale');
    const next: User = {
      ...user,
      status,
      statusReason: status === 'Deactivated' && typeof body?.reason === 'string' ? body.reason : null,
      eTag: bump(user.eTag),
    };
    state.users = state.users.map((u) => (u.id === id ? next : u));
    return HttpResponse.json(next);
  };
  const setPrimary = (userId: string, assignmentId: number) => {
    state.assignments = state.assignments.map((a) =>
      a.userId === userId && a.endsOnUtc === null ? { ...a, isPrimary: a.id === assignmentId } : a,
    );
  };

  server.use(
    http.get(api('/api/users/me'), () => HttpResponse.json(me)),
    http.get(api('/api/users'), ({ request }) => {
      const status = new URL(request.url).searchParams.get('status');
      return HttpResponse.json(status ? state.users.filter((u) => u.status === status) : state.users);
    }),
    http.get(api('/api/users/:id'), ({ params }) => {
      const user = userOf(String(params.id));
      return user ? HttpResponse.json(user) : problem(404, 'user.not_found');
    }),
    http.post(api('/api/users/:id/deactivate'), ({ request, params }) =>
      setStatus(request, String(params.id), 'Deactivated'),
    ),
    http.post(api('/api/users/:id/reactivate'), ({ request, params }) =>
      setStatus(request, String(params.id), 'Active'),
    ),
    http.get(api('/api/org/assignments'), ({ request }) => {
      const query = new URL(request.url).searchParams;
      const userId = query.get('userId');
      const includeEnded = query.get('includeEnded') === 'true';
      return HttpResponse.json(
        state.assignments.filter((a) => (!userId || a.userId === userId) && (includeEnded || a.endsOnUtc === null)),
      );
    }),
    http.post(api('/api/org/assignments'), async ({ request }) => {
      const body = (await record(request)) as Schemas['AssignPositionDto'];
      const userId = body.userId;
      const first = !state.assignments.some((a) => a.userId === userId && a.endsOnUtc === null);
      const added = makeAssignment({ userId, positionId: body.positionId, isPrimary: false });
      state.assignments = [...state.assignments, added];
      if (first || body.makePrimary) setPrimary(userId, added.id);
      return HttpResponse.json(
        state.assignments.find((a) => a.id === added.id),
        { status: 201 },
      );
    }),
    http.post(api('/api/org/assignments/:id/make-primary'), async ({ request, params }) => {
      await record(request);
      const target = state.assignments.find((a) => a.id === Number(params.id));
      if (!target) return problem(404, 'assignment.not_found');
      setPrimary(target.userId, target.id);
      return HttpResponse.json(state.assignments.find((a) => a.id === target.id));
    }),
    http.post(api('/api/org/assignments/:id/end'), async ({ request, params }) => {
      const body = await record(request);
      const target = state.assignments.find((a) => a.id === Number(params.id));
      if (!target) return problem(404, 'assignment.not_found');
      const newPrimary = typeof body?.newPrimaryAssignmentId === 'number' ? body.newPrimaryAssignmentId : null;
      state.assignments = state.assignments.map((a) =>
        a.id === target.id
          ? { ...a, endsOnUtc: '2026-11-11T10:00:00Z', isPrimary: false, updatedByName: 'Ada Admin' }
          : a,
      );
      if (newPrimary !== null) setPrimary(target.userId, newPrimary);
      return HttpResponse.json(state.assignments.find((a) => a.id === target.id));
    }),
    ...orgHandlers(),
  );
  return sent;
}
