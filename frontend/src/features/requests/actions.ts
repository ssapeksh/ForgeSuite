import type { Schemas } from '../../api/client';
import { currentStep, type Request } from './queries';

export type RequestActionKind = 'edit' | 'submit' | 'approve' | 'reject';

/**
 * The buttons a person sees on a request (P6-1, P6-2): the FlowForge state machine and who-may-act rules, mirrored from
 * the API. Edit and submit: the creator, while it's a draft. Approve and reject: a holder of the current step's position, never the
 * creator (separation of duties is about people, ADR-009). The API checks again on every call; this only spares people
 * buttons that would answer 403 or 409.
 */
export function availableRequestActions(
  request: Request,
  me: Pick<Schemas['MeDto'], 'id' | 'assignments'> | undefined,
): RequestActionKind[] {
  if (!me) return [];
  const creator = me.id === request.createdBy;

  if (request.status === 'Draft') return creator ? ['edit', 'submit'] : [];
  if (request.status !== 'PendingApproval' || creator) return [];

  const step = currentStep(request);
  const holdsIt = step !== undefined && me.assignments.some((a) => a.positionId === step.approverPositionId);
  return holdsIt ? ['approve', 'reject'] : [];
}
