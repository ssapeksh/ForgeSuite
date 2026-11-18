// Approval-rule fixtures (P6-5b): in-memory rules with If-Match, the API's order and reactivate checks, and a record of
// every write. Flows come from serveFlows (default, large-purchase, inactive old-flow); departments from orgHandlers()
// (Finance 1 › Closed unit 3 (inactive); IT 2).
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../api/client';
import { api, problem, server } from './server';
import type { FlowState } from './flows';

type Rule = Schemas['ApprovalFlowRuleDto'];

export function makeRule(fields: Pick<Rule, 'id' | 'name' | 'evaluationOrder' | 'flowKey'> & Partial<Rule>): Rule {
  return {
    departmentId: null,
    requestTypeCode: null,
    minAmount: null,
    maxAmount: null,
    currency: 'INR',
    priority: null,
    isActive: true,
    eTag: `"r${String(fields.id)}-1"`,
    createdBy: 'u-ada',
    createdByName: 'Ada Admin',
    updatedBy: 'u-ada',
    updatedByName: 'Ada Admin',
    ...fields,
  };
}

/**
 * 10 Finance purchases (Finance, any type) → large-purchase; 20 Finance stock (Finance, STOCK, from 50,000): never used,
 * rule 10 always matches first; 30 IT urgent (IT, Urgent) → default; 40 Retired (inactive, order 10 is taken now).
 */
export function sampleRules(): Rule[] {
  return [
    makeRule({ id: 1, name: 'Finance purchases', evaluationOrder: 10, flowKey: 'large-purchase', departmentId: 1 }),
    makeRule({
      id: 2,
      name: 'Finance stock',
      evaluationOrder: 20,
      flowKey: 'large-purchase',
      departmentId: 1,
      requestTypeCode: 'STOCK',
      minAmount: 50_000,
    }),
    makeRule({
      id: 3,
      name: 'IT urgent',
      evaluationOrder: 30,
      flowKey: 'default',
      departmentId: 2,
      priority: 'Urgent',
      updatedByName: null,
    }),
    makeRule({ id: 4, name: 'Retired rule', evaluationOrder: 10, flowKey: 'default', isActive: false }),
  ];
}

export const requestTypes: Schemas['RequestTypeDto'][] = [
  { code: 'GENERAL', name: 'General', requiresStock: false },
  { code: 'STOCK', name: 'Stock request', requiresStock: true },
];

export interface Sent {
  method: string;
  path: string;
  ifMatch: string | null;
  body: unknown;
}

const bump = (eTag: string) => eTag.replace(/-(\d+)"$/, (_, n: string) => `-${String(Number(n) + 1)}"`);

/** Serves the rules over `state.rules`; register after serveFlows (it uses the flows for the flow checks). */
export function serveRules(state: { rules: Rule[] }, flows: FlowState) {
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
  const orderTaken = (order: number, except: number | null) =>
    state.rules.some((r) => r.isActive && r.evaluationOrder === order && r.id !== except);
  const flowActive = (key: string) => flows.versions.some((v) => v.key === key && v.isCurrent && v.isActive);
  const save = (next: Rule) => {
    state.rules = state.rules.map((r) => (r.id === next.id ? next : r));
    return HttpResponse.json(next);
  };

  server.use(
    http.get(api('/api/request-types'), () => HttpResponse.json(requestTypes)),
    http.get(api('/api/approval-flow-rules'), () =>
      HttpResponse.json(
        [...state.rules].sort(
          (a, b) => Number(b.isActive) - Number(a.isActive) || a.evaluationOrder - b.evaluationOrder || a.id - b.id,
        ),
      ),
    ),
    http.post(api('/api/approval-flow-rules'), async ({ request }) => {
      const body = (await record(request)) as Schemas['ApprovalFlowRuleInputDto'];
      if (orderTaken(body.evaluationOrder, null)) return problem(409, 'flow_rule.order_taken');
      if (!flowActive(body.flowKey)) return problem(409, 'flow_rule.flow_inactive');
      const created = makeRule({
        id: 100 + state.rules.length,
        name: body.name,
        evaluationOrder: body.evaluationOrder,
        flowKey: body.flowKey,
        departmentId: body.departmentId ?? null,
        requestTypeCode: body.requestTypeCode ?? null,
        minAmount: body.minAmount ?? null,
        maxAmount: body.maxAmount ?? null,
        priority: body.priority ?? null,
      });
      state.rules = [...state.rules, created];
      return HttpResponse.json(created, { status: 201 });
    }),
    http.put(api('/api/approval-flow-rules/:id'), async ({ request, params }) => {
      const body = (await record(request)) as Schemas['ApprovalFlowRuleInputDto'];
      const rule = state.rules.find((r) => r.id === Number(params.id));
      if (!rule) return problem(404, 'flow_rule.not_found');
      if (request.headers.get('If-Match') !== rule.eTag) return problem(412, 'concurrency.stale');
      if (orderTaken(body.evaluationOrder, rule.id)) return problem(409, 'flow_rule.order_taken');
      return save({
        ...rule,
        name: body.name,
        evaluationOrder: body.evaluationOrder,
        flowKey: body.flowKey,
        departmentId: body.departmentId ?? null,
        requestTypeCode: body.requestTypeCode ?? null,
        minAmount: body.minAmount ?? null,
        maxAmount: body.maxAmount ?? null,
        priority: body.priority ?? null,
        eTag: bump(rule.eTag),
      });
    }),
    http.post(api('/api/approval-flow-rules/:id/:action'), async ({ request, params }) => {
      await record(request);
      const rule = state.rules.find((r) => r.id === Number(params.id));
      if (!rule) return problem(404, 'flow_rule.not_found');
      const sentTag = request.headers.get('If-Match');
      if (sentTag !== null && sentTag !== rule.eTag) return problem(412, 'concurrency.stale');
      const activate = params.action === 'reactivate';
      if (activate && orderTaken(rule.evaluationOrder, rule.id)) return problem(409, 'flow_rule.order_taken');
      if (activate && !flowActive(rule.flowKey)) return problem(409, 'flow_rule.flow_inactive');
      return save({ ...rule, isActive: activate, eTag: bump(rule.eTag) });
    }),
  );
  return sent;
}
