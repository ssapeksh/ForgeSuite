import type { Schemas } from '../../api/client';
import { hasAnyRole, hasRole, incidentSupport, Roles } from '../../auth/roles';
import type { Incident } from './queries';

export type ActionKind = 'assign' | 'start' | 'resolve' | 'reopen' | 'close' | 'triage' | 'escalate' | 'comment';

const open = (status: Incident['status']) => status === 'New' || status === 'Assigned' || status === 'InProgress';

/**
 * The buttons a person sees on an incident: the ADR-017 transition table and who-may-act rules, mirrored from the API.
 * The API checks again on every call; this only spares people buttons that would answer 403 or 409.
 */
export function availableActions(
  incident: Incident,
  me: Pick<Schemas['MeDto'], 'id' | 'roles'> | undefined,
): ActionKind[] {
  if (!me) return [];
  const support = hasAnyRole(me, incidentSupport);
  const admin = hasRole(me, Roles.Admin);
  const assignee = me.id === incident.assigneeId;
  const reporter = me.id === incident.reportedBy;
  const status = incident.status;

  const actions: ActionKind[] = [];
  if (support && open(status)) actions.push('assign');
  if (status === 'Assigned' && ((assignee && support) || admin)) actions.push('start');
  if (status === 'InProgress' && ((assignee && support) || admin)) actions.push('resolve');
  if (status === 'Resolved' && (reporter || support)) actions.push('reopen', 'close');
  if (support && open(status)) actions.push('triage', 'escalate');
  if (status !== 'Closed') actions.push('comment');
  return actions;
}
