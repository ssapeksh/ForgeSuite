// Admin › Approval flows fixtures (P6-5a): in-memory flows with versions, If-Match, the API's refusals, and a record of
// every write. Positions and departments come from orgHandlers() (11, 12 active in Finance; 13 inactive; 21 in IT).
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, orgHandlers, problem, server } from './server';
import { ada } from './users';

type Flow = Schemas['ApprovalFlowDto'];
type Step = Schemas['ApprovalFlowStepDto'];

export const reportingLine = (stepNumber: number, name: string, levelsUp = 1): Step => ({
  stepNumber,
  name,
  kind: 'ReportingLine',
  levelsUp,
  minRank: null,
  positionId: null,
});

export const fixedPosition = (stepNumber: number, name: string, positionId: number): Step => ({
  stepNumber,
  name,
  kind: 'FixedPosition',
  levelsUp: null,
  minRank: null,
  positionId,
});

export const upToRank = (stepNumber: number, name: string, minRank: number): Step => ({
  stepNumber,
  name,
  kind: 'UpToRank',
  levelsUp: null,
  minRank,
  positionId: null,
});

export function makeFlow(fields: Pick<Flow, 'key' | 'name'> & Partial<Flow>): Flow {
  const version = fields.version ?? 1;
  return {
    version,
    isCurrent: true,
    isActive: true,
    isDefault: fields.key === 'default',
    createdAtUtc: '2026-11-10T09:00:00Z',
    steps: [reportingLine(1, 'Manager approval')],
    eTag: `"${fields.key}-${String(version)}"`,
    createdBy: 'u-ada',
    createdByName: 'Ada Admin',
    updatedBy: 'u-ada',
    updatedByName: 'Ada Admin',
    ...fields,
  };
}

export interface FlowState {
  /** Every version of every flow; the current one has isCurrent. */
  versions: Flow[];
  /** Keys that active rules point at (deactivate → 409 flow.in_use). */
  inUse: Set<string>;
}

/** The default flow (by the system), a two-step purchase flow at version 2, and an inactive one. */
export function sampleFlows(): FlowState {
  const purchaseV1 = makeFlow({
    key: 'large-purchase',
    name: 'Large purchase',
    version: 1,
    isCurrent: false,
    createdAtUtc: '2026-11-01T09:00:00Z',
  });
  return {
    versions: [
      makeFlow({
        key: 'default',
        name: 'Default: manager approval',
        createdBy: '00000000-0000-0000-0000-000000000000',
        createdByName: null,
      }),
      purchaseV1,
      makeFlow({
        key: 'large-purchase',
        name: 'Large purchase',
        version: 2,
        steps: [
          reportingLine(1, 'Manager'),
          fixedPosition(2, 'Finance approval', 12),
          upToRank(3, 'Senior sign-off', 30),
        ],
        createdByName: 'Bo Admin',
      }),
      makeFlow({ key: 'old-flow', name: 'Old flow', isActive: false }),
    ],
    inUse: new Set(['large-purchase']),
  };
}

export interface Sent {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

const asSteps = (input: Schemas['ApprovalStepInputDto'][]): Step[] =>
  input.map((s, i) => ({
    stepNumber: i + 1,
    name: s.name,
    kind: s.kind ?? 'ReportingLine',
    levelsUp: s.levelsUp ?? null,
    minRank: s.minRank ?? null,
    positionId: s.positionId ?? null,
  }));

/** Refuses fixed positions the org data says are inactive (13), as the API does (409 flow.position_inactive). */
const inactivePosition = (steps: Step[]) => steps.find((s) => s.positionId === 13)?.positionId;

export function serveFlows(state: FlowState) {
  const sent: Sent[] = [];
  const record = async (request: Request) => {
    const body: unknown = request.headers.get('Content-Type')?.includes('json') ? await request.json() : null;
    sent.push({
      method: request.method,
      path: new URL(request.url).pathname,
      ifMatch: request.headers.get('If-Match'),
      body,
    });
    return body;
  };
  const current = (key: string) => state.versions.find((v) => v.key === key && v.isCurrent);
  const replace = (next: Flow) => {
    state.versions = state.versions.map((v) => (v.key === next.key && v.version === next.version ? next : v));
    return HttpResponse.json(next);
  };

  server.use(
    http.get(api('/api/users/me'), () => HttpResponse.json(ada)),
    http.get(api('/api/users'), () => HttpResponse.json([])),
    http.get(api('/api/approval-flows'), () => HttpResponse.json(state.versions.filter((v) => v.isCurrent))),
    http.get(api('/api/approval-flows/:key'), ({ params }) => {
      const flow = current(String(params.key));
      return flow ? HttpResponse.json(flow) : problem(404, 'flow.not_found');
    }),
    http.get(api('/api/approval-flows/:key/versions'), ({ params }) =>
      HttpResponse.json(state.versions.filter((v) => v.key === params.key).sort((a, b) => b.version - a.version)),
    ),
    http.post(api('/api/approval-flows'), async ({ request }) => {
      const body = (await record(request)) as Schemas['CreateApprovalFlowDto'];
      if (state.versions.some((v) => v.key === body.key)) return problem(409, 'flow.key_taken');
      const steps = asSteps(body.steps);
      const bad = inactivePosition(steps);
      if (bad)
        return HttpResponse.json(
          { status: 409, code: 'flow.position_inactive', detail: `Position ${String(bad)} is inactive.` },
          { status: 409 },
        );
      const created = makeFlow({ key: body.key, name: body.name, steps });
      state.versions = [...state.versions, created];
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(api('/api/approval-flows/:key'), async ({ request, params }) => {
      const body = (await record(request)) as Schemas['UpdateApprovalFlowDto'];
      const flow = current(String(params.key));
      if (!flow) return problem(404, 'flow.not_found');
      if (request.headers.get('If-Match') !== flow.eTag) return problem(412, 'concurrency.stale');
      if (!flow.isActive) return problem(409, 'flow.inactive');
      const steps = asSteps(body.steps);
      const bad = inactivePosition(steps);
      if (bad)
        return HttpResponse.json(
          { status: 409, code: 'flow.position_inactive', detail: `Position ${String(bad)} is inactive.` },
          { status: 409 },
        );
      const next = makeFlow({ key: flow.key, name: body.name, version: flow.version + 1, steps });
      state.versions = [...state.versions.map((v) => (v === flow ? { ...v, isCurrent: false } : v)), next];
      return HttpResponse.json(next);
    }),
    http.post(api('/api/approval-flows/:key/:action'), async ({ request, params }) => {
      await record(request);
      const flow = current(String(params.key));
      if (!flow) return problem(404, 'flow.not_found');
      const sentTag = request.headers.get('If-Match');
      if (sentTag !== null && sentTag !== flow.eTag) return problem(412, 'concurrency.stale');
      const activate = params.action === 'reactivate';
      if (!activate && flow.isDefault) return problem(409, 'flow.default_required');
      if (!activate && state.inUse.has(flow.key)) return problem(409, 'flow.in_use');
      return replace({
        ...flow,
        isActive: activate,
        eTag: `"${flow.key}-${String(flow.version)}-${activate ? 'on' : 'off'}"`,
      });
    }),
    ...orgHandlers(),
  );
  return sent;
}
