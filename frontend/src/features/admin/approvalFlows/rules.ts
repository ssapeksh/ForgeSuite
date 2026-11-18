import { z } from 'zod';
import type { Schemas } from '../../../api/client';
import { ApiError, messageFor } from '../../../api/problem';

export type Rule = Schemas['ApprovalFlowRuleDto'];
export type Priority = Schemas['RequestPriority'];
export type DepartmentNode = Schemas['DepartmentNodeDto'];

export const priorities = ['Low', 'Normal', 'High', 'Urgent'] as const;

/** Each department's parent, from the tree: what "this department and every one below it" needs. */
export function parentsOf(
  nodes: readonly DepartmentNode[],
  parent: number | null = null,
  map = new Map<number, number | null>(),
) {
  for (const n of nodes) {
    map.set(n.id, parent);
    parentsOf(n.children, n.id, map);
  }
  return map;
}

/** True when department `inner` is `outer` or anywhere below it. */
export function isWithin(inner: number, outer: number, parents: ReadonlyMap<number, number | null>): boolean {
  for (let d: number | null | undefined = inner; d !== null && d !== undefined; d = parents.get(d))
    if (d === outer) return true;
  return false;
}

/**
 * Does `earlier` match every request `later` matches? Then, being tried first, it always wins and `later` is never used
 * (ADR-010: first match wins). Conditions left empty mean "any". A rule with amount limits never matches a request
 * without an amount, so it can't cover a rule without limits.
 */
export function covers(earlier: Rule, later: Rule, parents: ReadonlyMap<number, number | null>): boolean {
  const department =
    earlier.departmentId === null ||
    (later.departmentId !== null && isWithin(later.departmentId, earlier.departmentId, parents));
  const type = earlier.requestTypeCode === null || earlier.requestTypeCode === later.requestTypeCode;
  const priority = earlier.priority === null || earlier.priority === later.priority;
  const earlierHasBand = earlier.minAmount !== null || earlier.maxAmount !== null;
  const laterHasBand = later.minAmount !== null || later.maxAmount !== null;
  const amount =
    !earlierHasBand ||
    (laterHasBand &&
      (earlier.minAmount ?? 0) <= (later.minAmount ?? 0) &&
      (earlier.maxAmount === null || (later.maxAmount !== null && later.maxAmount <= earlier.maxAmount)));
  return department && type && priority && amount;
}

/**
 * For each active rule an earlier active rule always beats, that earlier rule (decision 6a: advisory, the server
 * doesn't refuse it). Rules are compared in evaluation order, the order the server tries them.
 */
export function shadowedBy(rules: readonly Rule[], parents: ReadonlyMap<number, number | null>): Map<number, Rule> {
  const active = rules.filter((r) => r.isActive).sort((a, b) => a.evaluationOrder - b.evaluationOrder);
  const shadowed = new Map<number, Rule>();
  active.forEach((later, i) => {
    const winner = active.slice(0, i).find((earlier) => covers(earlier, later, parents));
    if (winner) shadowed.set(later.id, winner);
  });
  return shadowed;
}

const money = new Intl.NumberFormat(undefined, { maximumFractionDigits: 2 });

/** "IT and below · STOCK · 50,000 – under 200,000 INR · High": a rule's conditions in words. */
export function describeConditions(rule: Rule, departmentName: (id: number) => string): string {
  const parts: string[] = [];
  if (rule.departmentId !== null) parts.push(`${departmentName(rule.departmentId)} and below`);
  if (rule.requestTypeCode !== null) parts.push(rule.requestTypeCode);
  if (rule.minAmount !== null || rule.maxAmount !== null) {
    const from = rule.minAmount === null ? null : money.format(rule.minAmount);
    const to = rule.maxAmount === null ? null : money.format(rule.maxAmount);
    parts.push(
      from && to
        ? `${from} – under ${to} ${rule.currency}`
        : from
          ? `${from} ${rule.currency} or more`
          : `under ${to ?? ''} ${rule.currency}`,
    );
  }
  if (rule.priority !== null) parts.push(`${rule.priority} priority`);
  return parts.length === 0 ? 'Every request' : parts.join(' · ');
}

// ---------- the rule form ----------

const amount = z
  .string()
  .trim()
  .regex(/^(\d+(\.\d{1,2})?)?$/, 'A number with at most 2 decimals, or leave it empty.');

export const ruleSchema = z
  .object({
    name: z.string().trim().min(3, 'At least 3 characters.').max(100, 'Keep it to 100 characters.'),
    evaluationOrder: z
      .string()
      .trim()
      .regex(/^\d+$/, 'A whole number.')
      .refine((v) => Number(v) >= 1, 'At least 1.'),
    flowKey: z.string().min(1, 'Choose the flow.'),
    departmentId: z.string(),
    requestTypeCode: z.string(),
    minAmount: amount,
    maxAmount: amount,
    priority: z.string(),
  })
  .superRefine((form, context) => {
    if (form.minAmount !== '' && form.maxAmount !== '' && Number(form.minAmount) >= Number(form.maxAmount))
      context.addIssue({
        code: 'custom',
        path: ['maxAmount'],
        message: 'More than the minimum (the maximum is "under").',
      });
  });

export type RuleForm = z.infer<typeof ruleSchema>;

/** A new rule goes after the last active one, leaving room (10) to slot others in between later. */
export function nextOrder(rules: readonly Rule[]): number {
  const active = rules.filter((r) => r.isActive).map((r) => r.evaluationOrder);
  return active.length === 0 ? 10 : Math.max(...active) + 10;
}

export const fromRule = (rule: Rule | undefined, rules: readonly Rule[]): RuleForm => ({
  name: rule?.name ?? '',
  evaluationOrder: String(rule?.evaluationOrder ?? nextOrder(rules)),
  flowKey: rule?.flowKey ?? '',
  departmentId: rule?.departmentId === null || rule === undefined ? '' : String(rule.departmentId),
  requestTypeCode: rule?.requestTypeCode ?? '',
  minAmount: rule?.minAmount === null || rule === undefined ? '' : String(rule.minAmount),
  maxAmount: rule?.maxAmount === null || rule === undefined ? '' : String(rule.maxAmount),
  priority: rule?.priority ?? '',
});

/** Empty means "any": sent as null. */
export function toRuleBody(form: RuleForm): Schemas['ApprovalFlowRuleInputDto'] {
  const orNull = (v: string) => (v === '' ? null : v);
  const number = (v: string) => (v === '' ? null : Number(v));
  return {
    name: form.name.trim(),
    evaluationOrder: Number(form.evaluationOrder),
    flowKey: form.flowKey,
    departmentId: number(form.departmentId),
    requestTypeCode: orNull(form.requestTypeCode),
    minAmount: number(form.minAmount),
    maxAmount: number(form.maxAmount),
    priority: orNull(form.priority) as Priority | null,
  };
}

export type RuleField = keyof RuleForm | 'root';

const byCode: Record<string, RuleField> = {
  'flow_rule.order_taken': 'evaluationOrder',
  'flow_rule.flow_unknown': 'flowKey',
  'flow_rule.flow_inactive': 'flowKey',
  'flow_rule.department_unknown': 'departmentId',
  'flow_rule.department_inactive': 'departmentId',
  'flow_rule.order_invalid': 'evaluationOrder',
  'flow_rule.amount_range': 'maxAmount',
  'request_type.unknown': 'requestTypeCode',
};

/** Where the server's answer belongs: validation fields by name, known codes on their field, the rest at the top. */
export function placeRuleErrors(error: unknown): { place: RuleField; message: string }[] {
  if (!(error instanceof ApiError)) return [{ place: 'root', message: messageFor(error) }];
  if (error.problem.errors) {
    const fields = Object.keys(ruleSchema.shape) as (keyof RuleForm)[];
    return Object.entries(error.problem.errors).map(([key, messages]) => ({
      place: fields.find((f) => f.toLowerCase() === key.toLowerCase()) ?? 'root',
      message: messages[0] ?? 'Not valid.',
    }));
  }
  return [{ place: (error.code ? byCode[error.code] : undefined) ?? 'root', message: messageFor(error) }];
}
