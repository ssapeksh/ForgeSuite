// Admin › Organisation fixtures (P6-4b): an in-memory Core org that checks If-Match, applies the API's rules (409s)
// and records every write.
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, makePosition, problem, server } from './server';
import { ada, makeAssignment } from './users';

type Department = Schemas['DepartmentDto'];
type Position = Schemas['PositionDto'];
type Assignment = Schemas['AssignmentDto'];

export function makeDepartment(fields: Pick<Department, 'id' | 'code' | 'name'> & Partial<Department>): Department {
  return {
    parentDepartmentId: null,
    isActive: true,
    createdBy: 'u-ada',
    createdByName: 'Ada Admin',
    updatedBy: 'u-ada',
    updatedByName: 'Ada Admin',
    eTag: `"d${String(fields.id)}-1"`,
    ...fields,
  };
}

export interface OrgState {
  departments: Department[];
  positions: Position[];
  assignments: Assignment[];
}

/** Finance (1) › Payables (4); IT (2); Old unit (3, inactive). Positions in Finance; Dan holds Head of Finance. */
export function sampleOrg(): OrgState {
  return {
    departments: [
      makeDepartment({ id: 1, code: 'FIN', name: 'Finance', createdByName: null, updatedByName: 'Ada Admin' }),
      makeDepartment({ id: 4, code: 'FIN-AP', name: 'Payables', parentDepartmentId: 1 }),
      makeDepartment({ id: 2, code: 'IT', name: 'IT' }),
      makeDepartment({ id: 3, code: 'OLD', name: 'Old unit', isActive: false }),
    ],
    positions: [
      makePosition({ id: 12, departmentId: 1, title: 'Head of Finance', rank: 30 }),
      makePosition({ id: 11, departmentId: 1, title: 'Finance Analyst', rank: 10, reportsToPositionId: 12 }),
      makePosition({ id: 14, departmentId: 1, title: 'Junior Analyst', rank: 5, reportsToPositionId: 11 }),
      makePosition({ id: 41, departmentId: 4, title: 'Payables Clerk', rank: 5, reportsToPositionId: 12 }),
      makePosition({ id: 21, departmentId: 2, title: 'Infra Engineer', rank: 10, isActive: false }),
    ],
    assignments: [
      makeAssignment({ id: 112, userId: 'u-dan', userDisplayName: 'Dan Finance', positionId: 12, isPrimary: true }),
    ],
  };
}

export interface Sent {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

const bump = (eTag: string) => eTag.replace(/-(\d+)"$/, (_, n: string) => `-${String(Number(n) + 1)}"`);

function tree(departments: Department[], parentId: number | null = null): Schemas['DepartmentNodeDto'][] {
  return departments
    .filter((d) => d.parentDepartmentId === parentId)
    .sort((a, b) => a.code.localeCompare(b.code))
    .map((d) => ({ id: d.id, code: d.code, name: d.name, isActive: d.isActive, children: tree(departments, d.id) }));
}

/** Serves `state` as the API would; a command changes it, so a refetch shows the result. `sent` records the writes. */
export function serveOrg(state: OrgState) {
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
  const department = (id: number) => state.departments.find((d) => d.id === id);
  const position = (id: number) => state.positions.find((p) => p.id === id);
  const save = <T extends { id: number; eTag: string }>(list: T[], next: T) =>
    list.map((x) => (x.id === next.id ? next : x));
  const stale = (request: Request, eTag: string) => {
    const sentTag = request.headers.get('If-Match');
    return sentTag !== null && sentTag !== eTag;
  };

  server.use(
    http.get(api('/api/users/me'), () => HttpResponse.json(ada)),
    http.get(api('/api/users'), () => HttpResponse.json([])),
    http.get(api('/api/org/departments'), () => HttpResponse.json(tree(state.departments))),
    http.get(api('/api/org/departments/:id'), ({ params }) => {
      const d = department(Number(params.id));
      return d ? HttpResponse.json(d) : problem(404, 'department.not_found');
    }),
    http.post(api('/api/org/departments'), async ({ request }) => {
      const body = (await record(request)) as Schemas['CreateDepartmentDto'];
      const created = makeDepartment({
        id: 100 + state.departments.length,
        code: body.code.toUpperCase(),
        name: body.name,
        parentDepartmentId: body.parentDepartmentId ?? null,
      });
      state.departments = [...state.departments, created];
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(api('/api/org/departments/:id'), async ({ request, params }) => {
      const body = (await record(request)) as Schemas['UpdateDepartmentDto'];
      const d = department(Number(params.id));
      if (!d) return problem(404, 'department.not_found');
      if (request.headers.get('If-Match') === null) return problem(428, 'concurrency.if_match_required');
      if (stale(request, d.eTag)) return problem(412, 'concurrency.stale');
      const next = { ...d, name: body.name, parentDepartmentId: body.parentDepartmentId ?? null, eTag: bump(d.eTag) };
      state.departments = save(state.departments, next);
      return HttpResponse.json(next);
    }),
    http.post(api('/api/org/departments/:id/:action'), async ({ request, params }) => {
      await record(request);
      const d = department(Number(params.id));
      if (!d) return problem(404, 'department.not_found');
      if (stale(request, d.eTag)) return problem(412, 'concurrency.stale');
      const activate = params.action === 'reactivate';
      if (!activate && state.departments.some((c) => c.parentDepartmentId === d.id && c.isActive))
        return problem(409, 'department.has_active_children');
      if (!activate && state.positions.some((p) => p.departmentId === d.id && p.isActive))
        return problem(409, 'department.has_active_positions');
      if (activate && d.parentDepartmentId !== null && department(d.parentDepartmentId)?.isActive === false)
        return problem(409, 'department.parent_inactive');
      const next = { ...d, isActive: activate, eTag: bump(d.eTag) };
      state.departments = save(state.departments, next);
      return HttpResponse.json(next);
    }),
    http.get(api('/api/org/positions'), () => HttpResponse.json(state.positions)),
    http.post(api('/api/org/positions'), async ({ request }) => {
      const body = (await record(request)) as Schemas['CreatePositionDto'];
      const created = makePosition({
        id: 500 + state.positions.length,
        ...body,
        reportsToPositionId: body.reportsToPositionId ?? null,
      });
      state.positions = [...state.positions, created];
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(api('/api/org/positions/:id'), async ({ request, params }) => {
      const body = (await record(request)) as Schemas['UpdatePositionDto'];
      const p = position(Number(params.id));
      if (!p) return problem(404, 'position.not_found');
      if (request.headers.get('If-Match') === null) return problem(428, 'concurrency.if_match_required');
      if (stale(request, p.eTag)) return problem(412, 'concurrency.stale');
      const next = { ...p, ...body, reportsToPositionId: body.reportsToPositionId ?? null, eTag: bump(p.eTag) };
      state.positions = save(state.positions, next);
      return HttpResponse.json(next);
    }),
    http.post(api('/api/org/positions/:id/:action'), async ({ request, params }) => {
      await record(request);
      const p = position(Number(params.id));
      if (!p) return problem(404, 'position.not_found');
      if (stale(request, p.eTag)) return problem(412, 'concurrency.stale');
      const activate = params.action === 'reactivate';
      if (!activate && state.assignments.some((a) => a.positionId === p.id && a.endsOnUtc === null))
        return problem(409, 'position.has_holders');
      if (!activate && state.positions.some((r) => r.reportsToPositionId === p.id && r.isActive))
        return problem(409, 'position.has_reports');
      if (activate && department(p.departmentId)?.isActive === false)
        return problem(409, 'position.department_inactive');
      const next = { ...p, isActive: activate, eTag: bump(p.eTag) };
      state.positions = save(state.positions, next);
      return HttpResponse.json(next);
    }),
    http.get(api('/api/org/assignments'), () =>
      HttpResponse.json(state.assignments.filter((a) => a.endsOnUtc === null)),
    ),
  );
  return sent;
}
