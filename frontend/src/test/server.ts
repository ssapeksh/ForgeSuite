import { http, HttpResponse } from 'msw';
import { setupServer } from 'msw/node';
import type { Schemas } from '../api/client';
import { config } from '../config';

/** The fake API every test talks to. Tests add handlers with server.use(...). */
export const server = setupServer();

export const api = (path: string) => `${config.apiBaseUrl}${path}`;

export function makeMe(overrides: Partial<Schemas['MeDto']> = {}): Schemas['MeDto'] {
  return {
    id: '7d1c1b8e-0000-4000-8000-000000000001',
    displayName: 'Alice Requester',
    email: 'alice@forgesuite.local',
    status: 'Active',
    roles: ['Requester'],
    assignments: [
      {
        assignmentId: 1,
        positionId: 10,
        positionTitle: 'Analyst',
        departmentId: 2,
        departmentName: 'Finance',
        isPrimary: true,
      },
    ],
    ...overrides,
  };
}

export function makeRequest(overrides: Partial<Schemas['RequestResponseDto']> = {}): Schemas['RequestResponseDto'] {
  return {
    id: crypto.randomUUID(),
    title: 'New laptop',
    description: 'Developer laptop',
    status: 'Draft',
    requestTypeCode: 'General',
    amount: null,
    currency: 'INR',
    priority: 'Normal',
    createdBy: '7d1c1b8e-0000-4000-8000-000000000001',
    raisedFromAssignmentId: null,
    departmentId: null,
    approvalFlowKey: null,
    approvalFlowVersion: null,
    createdAtUtc: '2026-10-30T09:00:00Z',
    updatedAtUtc: '2026-10-30T09:00:00Z',
    submittedAtUtc: null,
    approvalSteps: [],
    eTag: '"AAAAAAAAB9E="',
    ...overrides,
  };
}

export const page = (items: Schemas['RequestResponseDto'][], totalCount = items.length) => ({
  items,
  page: 1,
  pageSize: 5,
  totalCount,
  totalPages: Math.ceil(totalCount / 5),
});

/** /me, both request lists and my open incidents (the Dashboard tiles everyone sees), all answering 200. */
export function activeUserHandlers(me = makeMe(), mine = page([]), awaiting = page([])) {
  return [
    http.get(api('/api/users/me'), () => HttpResponse.json(me)),
    http.get(api('/api/requests'), () => HttpResponse.json(mine)),
    http.get(api('/api/requests/awaiting-my-approval'), () => HttpResponse.json(awaiting)),
    http.get(api('/api/incidents'), () => HttpResponse.json(page([]))),
  ];
}

export function makeUser(overrides: Partial<Schemas['UserDto']> = {}): Schemas['UserDto'] {
  return {
    id: crypto.randomUUID(),
    externalSubjectId: crypto.randomUUID(),
    displayName: 'Bea Newcomer',
    email: 'bea@example.com',
    status: 'Pending',
    statusReason: null,
    statusChangedBy: null,
    statusChangedAtUtc: null,
    createdAtUtc: '2026-10-30T08:00:00Z',
    lastSeenAtUtc: '2026-10-30T08:00:00Z',
    eTag: '"1"',
    ...overrides,
  };
}

/** GET /api/users?status=…: answers from `byStatus`, so a test can change it between calls. */
export function usersHandler(byStatus: Partial<Record<Schemas['UserStatus'], Schemas['UserDto'][]>>) {
  return http.get(api('/api/users'), ({ request }) => {
    const status = new URL(request.url).searchParams.get('status') as Schemas['UserStatus'];
    return HttpResponse.json(byStatus[status] ?? []);
  });
}

/** A position with its version and audit actors (P6-4b); tests give what matters to them. */
export function makePosition(
  fields: Pick<Schemas['PositionDto'], 'id' | 'departmentId' | 'title'> & Partial<Schemas['PositionDto']>,
): Schemas['PositionDto'] {
  return {
    rank: 1,
    reportsToPositionId: null,
    isActive: true,
    createdBy: 'u-ada',
    createdByName: 'Ada Admin',
    updatedBy: 'u-ada',
    updatedByName: 'Ada Admin',
    eTag: `"p${String(fields.id)}-1"`,
    ...fields,
  };
}

/** The org data the approve dialog's position picker reads. */
export function orgHandlers() {
  const departments: Schemas['DepartmentNodeDto'][] = [
    {
      id: 1,
      code: 'FIN',
      name: 'Finance',
      isActive: true,
      children: [{ id: 3, code: 'OLD', name: 'Closed unit', isActive: false, children: [] }],
    },
    { id: 2, code: 'IT', name: 'IT', isActive: true, children: [] },
  ];
  const positions: Schemas['PositionDto'][] = [
    makePosition({ id: 11, departmentId: 1, title: 'Finance Analyst', rank: 1, reportsToPositionId: 12 }),
    makePosition({ id: 12, departmentId: 1, title: 'Head of Finance', rank: 3 }),
    makePosition({ id: 13, departmentId: 1, title: 'Retired role', rank: 2, reportsToPositionId: 12, isActive: false }),
    makePosition({ id: 21, departmentId: 2, title: 'Infra Engineer', rank: 1 }),
    makePosition({ id: 31, departmentId: 3, title: 'In a closed unit', rank: 1 }),
  ];
  return [
    http.get(api('/api/org/departments'), () => HttpResponse.json(departments)),
    http.get(api('/api/org/positions'), () => HttpResponse.json(positions)),
  ];
}

export const problem = (status: number, code: string, title = 'Request failed') =>
  HttpResponse.json({ title, status, code }, { status, headers: { 'Content-Type': 'application/problem+json' } });

export const notActive = (accountStatus: string) =>
  HttpResponse.json(
    { title: 'Your account is not active.', status: 403, code: 'user.not_active', accountStatus },
    { status: 403, headers: { 'Content-Type': 'application/problem+json' } },
  );
