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

/** /me, both Dashboard lists, all answering 200. */
export function activeUserHandlers(me = makeMe(), mine = page([]), awaiting = page([])) {
  return [
    http.get(api('/api/users/me'), () => HttpResponse.json(me)),
    http.get(api('/api/requests'), () => HttpResponse.json(mine)),
    http.get(api('/api/requests/awaiting-my-approval'), () => HttpResponse.json(awaiting)),
  ];
}

export const notActive = (accountStatus: string) =>
  HttpResponse.json(
    { title: 'Your account is not active.', status: 403, code: 'user.not_active', accountStatus },
    { status: 403, headers: { 'Content-Type': 'application/problem+json' } },
  );
