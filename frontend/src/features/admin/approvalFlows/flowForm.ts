import { z } from 'zod';
import type { Schemas } from '../../../api/client';
import { ApiError, messageFor } from '../../../api/problem';

export type Flow = Schemas['ApprovalFlowDto'];
export type FlowStep = Schemas['ApprovalFlowStepDto'];
export type ApproverKind = Schemas['ApproverKind'];

// Mirrors ApprovalFlow / ApprovalFlowStep (FlowForge, ADR-010). The API checks everything again.
export const maxSteps = 10;
const keyPattern = /^[a-z0-9][a-z0-9-]*$/;

export const kindLabels: Record<ApproverKind, string> = {
  ReportingLine: 'Up the reporting line',
  UpToRank: 'First position with a minimum rank',
  FixedPosition: 'A fixed position',
};

const whole = (min: number, max: number) => (value: string) =>
  /^\d+$/.test(value.trim()) && Number(value) >= min && Number(value) <= max;

export const stepSchema = z
  .object({
    name: z.string().trim().min(1, 'Give the step a name.').max(200, 'Keep it to 200 characters.'),
    kind: z.enum(['ReportingLine', 'UpToRank', 'FixedPosition']),
    // Each kind takes exactly one parameter (flow.step_parameters); the others are ignored when sending.
    levelsUp: z.string(),
    minRank: z.string(),
    positionId: z.string(),
  })
  .superRefine((step, context) => {
    if (step.kind === 'ReportingLine' && !whole(1, 10)(step.levelsUp))
      context.addIssue({ code: 'custom', path: ['levelsUp'], message: 'A whole number from 1 to 10.' });
    if (step.kind === 'UpToRank' && !whole(0, 1000)(step.minRank))
      context.addIssue({ code: 'custom', path: ['minRank'], message: 'A whole number from 0 to 1000.' });
    if (step.kind === 'FixedPosition' && step.positionId === '')
      context.addIssue({ code: 'custom', path: ['positionId'], message: 'Choose the position.' });
  });

/** `creating` adds the key, which can't change after creation. */
export const flowSchema = (creating: boolean) =>
  z.object({
    key: creating
      ? z
          .string()
          .trim()
          .toLowerCase()
          .min(2, 'At least 2 characters.')
          .max(64, 'Keep it to 64 characters.')
          .regex(keyPattern, 'Lower-case letters, digits and hyphens, starting with a letter or digit.')
      : z.string(),
    name: z.string().trim().min(3, 'At least 3 characters.').max(100, 'Keep it to 100 characters.'),
    steps: z
      .array(stepSchema)
      .min(1, 'A flow needs at least one step.')
      .max(maxSteps, `At most ${String(maxSteps)} steps.`),
  });

export type FlowForm = z.infer<ReturnType<typeof flowSchema>>;
export type StepForm = FlowForm['steps'][number];

export const emptyStep = (): StepForm => ({
  name: '',
  kind: 'ReportingLine',
  levelsUp: '1',
  minRank: '',
  positionId: '',
});

export const fromFlow = (flow: Flow): FlowForm => ({
  key: flow.key,
  name: flow.name,
  steps: flow.steps.map((s) => ({
    name: s.name,
    kind: s.kind,
    levelsUp: s.levelsUp === null ? '' : String(s.levelsUp),
    minRank: s.minRank === null ? '' : String(s.minRank),
    positionId: s.positionId === null ? '' : String(s.positionId),
  })),
});

/** The steps as the API wants them: each with only its kind's parameter (the others would be 400 flow.step_parameters). */
export function toSteps(steps: readonly StepForm[]): Schemas['ApprovalStepInputDto'][] {
  return steps.map((s) => ({
    name: s.name.trim(),
    kind: s.kind,
    levelsUp: s.kind === 'ReportingLine' ? Number(s.levelsUp) : null,
    minRank: s.kind === 'UpToRank' ? Number(s.minRank) : null,
    positionId: s.kind === 'FixedPosition' ? Number(s.positionId) : null,
  }));
}

/** "Head of Finance (Finance), a fixed position" etc.: what a step means, in words. */
export function describeStep(step: FlowStep, positionName: (id: number) => string): string {
  switch (step.kind) {
    case 'ReportingLine':
      return step.levelsUp === 1
        ? 'One level up the reporting line'
        : `${String(step.levelsUp ?? '?')} levels up the reporting line`;
    case 'UpToRank':
      return `The first position up the reporting line with rank ${String(step.minRank ?? '?')} or more`;
    case 'FixedPosition':
      return `${step.positionId === null ? 'A position' : positionName(step.positionId)}, wherever it sits`;
  }
}

/** react-hook-form's path to a step's field. Its type wants `steps.${number}…`; the lint wants strings in templates. */
export const stepPath = <F extends keyof StepForm>(index: number, field: F) =>
  `steps.${String(index)}.${field}` as `steps.${number}.${F}`;

export type ErrorPlace = 'root' | 'key' | 'name' | `steps.${number}.${keyof StepForm}`;

const stepField: Record<string, keyof StepForm> = {
  name: 'name',
  kind: 'kind',
  levelsup: 'levelsUp',
  minrank: 'minRank',
  positionid: 'positionId',
};

/**
 * Where the server's answer belongs: validation fields (Steps[1].Name), "Step 2 (…)" problems on that step's kind, a
 * position problem on the step(s) that use that position, key problems on the key; anything else at the top.
 */
export function placeErrors(error: unknown, steps: readonly StepForm[]): { place: ErrorPlace; message: string }[] {
  if (!(error instanceof ApiError)) return [{ place: 'root', message: messageFor(error) }];

  if (error.problem.errors) {
    const placed = Object.entries(error.problem.errors).map(([key, messages]) => {
      const message = messages[0] ?? 'Not valid.';
      const step = /^Steps\[(\d+)]\.(\w+)$/i.exec(key);
      if (step) return { place: stepPath(Number(step[1]), stepField[step[2]?.toLowerCase() ?? ''] ?? 'name'), message };
      const field = key.toLowerCase();
      const place: ErrorPlace = field === 'key' || field === 'name' ? field : 'root';
      return { place, message };
    });
    if (placed.length > 0) return placed;
  }

  const detail = error.problem.detail ?? messageFor(error);
  if (error.code === 'flow.key_taken' || error.code === 'flow.key_invalid') return [{ place: 'key', message: detail }];
  const onStep = /^Step (\d+)/.exec(detail);
  if (error.code === 'flow.step_parameters' && onStep)
    return [{ place: stepPath(Number(onStep[1]) - 1, 'kind'), message: detail }];
  const position = /^Position (\d+)/.exec(detail);
  if ((error.code === 'flow.position_unknown' || error.code === 'flow.position_inactive') && position) {
    const message =
      error.code === 'flow.position_inactive'
        ? 'That position is inactive now. Choose another one.'
        : "That position doesn't exist any more.";
    const rows = steps.flatMap((s, i) => (s.kind === 'FixedPosition' && s.positionId === position[1] ? [i] : []));
    if (rows.length > 0) return rows.map((i) => ({ place: stepPath(i, 'positionId'), message }));
  }
  return [{ place: 'root', message: messageFor(error) }];
}
