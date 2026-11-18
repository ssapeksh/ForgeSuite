// The API answers errors as RFC 9457 ProblemDetails, plus a stable "code" (Cross-cutting L1-01). The UI keys its
// messages on that code, never on the English title, which may change.

export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  code?: string;
  traceId?: string;
  /** Only on 403 user.not_active (ADR-012). */
  accountStatus?: string;
  /** Only on 400 validation problems: field → messages. */
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  readonly status: number;
  readonly problem: ProblemDetails;

  constructor(status: number, problem: ProblemDetails) {
    super(problem.title ?? `Request failed with status ${String(status)}`);
    this.name = 'ApiError';
    this.status = status;
    this.problem = problem;
  }

  get code(): string | undefined {
    return this.problem.code;
  }
}

/** Reads whatever came back (ProblemDetails JSON, plain text, nothing) into one shape. */
export function toProblem(body: unknown): ProblemDetails {
  if (typeof body === 'object' && body !== null) return body;
  if (typeof body === 'string' && body.trim() !== '') return { detail: body };
  return {};
}

export const isNotActive = (error: unknown): boolean => error instanceof ApiError && error.code === 'user.not_active';

/**
 * Someone else changed the item first: a stale If-Match (412, ADR-004), or a transition that no longer applies because
 * it already happened (409 user.invalid_transition). Reloading, not retrying, is the answer.
 */
export const isConcurrencyConflict = (error: unknown): boolean =>
  error instanceof ApiError && (error.status === 412 || error.code === 'user.invalid_transition');

const byCode: Record<string, string> = {
  'user.not_active': 'Your account is not active yet. An administrator has to approve it first.',
  'user.invalid_transition':
    'This account is no longer in a state where that can be done. The list has been refreshed.',
  'user.reason_required': "Give a reason. It's kept on the account for other administrators.",
  'user.self_action': "You can't change your own account's status.",
  'assignment.position_inactive': 'That position has been deactivated. Choose another one.',
  'assignment.duplicate': 'They already hold that position.',
  'assignment.primary_required': 'This is their primary position. Choose which remaining position becomes primary.',
  'assignment.primary_invalid': 'Choose another of their current positions as the new primary.',
  'assignment.ended': 'That assignment has already ended. The page has been refreshed.',
  'conflict.duplicate':
    'Another administrator saved a conflicting change at the same moment. The page has been refreshed.',
  'position.not_found': "That position doesn't exist any more. Choose another one.",
  'department.cycle': "A department can't move under itself or one of its own sub-departments.",
  'department.code_taken': 'That code is already used by another department.',
  'department.has_active_children': 'Deactivate or move its sub-departments first.',
  'department.has_active_positions': 'Deactivate or move its positions first.',
  'department.parent_inactive': 'Its parent department is inactive. Reactivate that one first.',
  'position.cycle': "A position can't report to itself or to a position that reports to it.",
  'position.has_holders': 'Someone still holds this position. End their assignment first (Admin › Users).',
  'position.has_reports': 'Other positions still report to this one. Point them elsewhere first.',
  'position.department_inactive': 'Its department is inactive. Reactivate the department first.',
  'position.manager_inactive': 'The position it reports to is inactive. Reactivate that one, or choose another.',
  'flow.default_required': "The default flow is used when no rule matches, so it can't be deactivated.",
  'flow.in_use': 'Active rules still route requests to this flow. Deactivate them or point them elsewhere first.',
  'flow.inactive': 'This flow is deactivated. Reactivate it before editing it.',
  'flow.key_taken': 'Another flow already uses that key.',
  'flow_rule.order_taken': 'Another active rule already has that order. Choose a free number.',
  'flow_rule.flow_inactive': 'That flow is deactivated. Reactivate it, or choose another flow.',
  'flow_rule.department_inactive': 'That department is inactive. Reactivate it, or choose another.',
  'flow_rule.inactive': 'This rule is deactivated. Reactivate it before changing it.',
  'flow_rule.amount_range': 'The minimum must be less than the maximum, and neither can be negative.',
  'flow.not_current': 'A newer version of this flow exists. Reload to see it.',
  'org.change_in_progress': 'Another change to the organisation structure is being saved. Try again in a moment.',
  'request.no_assignment': 'You need a position before you can submit requests. Ask an administrator to assign one.',
  'request.no_approver': 'Nobody can approve this request yet: the approving position is vacant.',
};

const byStatus: Record<number, string> = {
  400: 'Some of the information is not valid. Check the highlighted fields.',
  401: 'Your session has ended. Sign in again.',
  403: "You don't have permission to do that.",
  404: "We couldn't find that. It may have been removed, or you may not have access to it.",
  409: "That can't be done in the item's current state. Reload and try again.",
  412: 'Someone else changed this while you were editing. Reload to see their changes, then try again.',
  428: 'This change needs the version you were editing. Reload and try again.',
};

/** A message a person can act on. Unknown codes fall back to the status, then to a generic message. */
export function messageFor(error: unknown): string {
  if (error instanceof ApiError) {
    const known = (error.code && byCode[error.code]) ?? byStatus[error.status];
    if (known) return known;
    if (error.status >= 500) {
      const reference = error.problem.traceId ? ` (Reference: ${error.problem.traceId})` : '';
      return `Something went wrong on our side. Please try again.${reference}`;
    }
    return error.problem.detail ?? error.message;
  }
  if (error instanceof TypeError) return "Can't reach the ForgeSuite API. Check that it is running, then try again.";
  return 'Something unexpected happened. Please try again.';
}
