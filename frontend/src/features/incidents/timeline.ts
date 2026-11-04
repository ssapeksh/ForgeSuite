import type { Schemas } from '../../api/client';

export type TimelineEntry =
  | { kind: 'status'; at: string; who: string; change: Schemas['IncidentStatusChangeDto'] }
  | { kind: 'assignment'; at: string; who: string; change: Schemas['IncidentAssignmentChangeDto'] }
  | { kind: 'escalation'; at: string; who: string; record: Schemas['EscalationRecordDto'] }
  | { kind: 'comment'; at: string; who: string; comment: Schemas['IncidentCommentDto'] };

// Within the same instant (an assignment writes a status line and an assignment line together), keep a natural order.
const order: Record<TimelineEntry['kind'], number> = { status: 0, assignment: 1, escalation: 2, comment: 3 };

const nameOf = (name: string | null | undefined, fallback: string) => name ?? fallback;

/**
 * One chronological story from the incident's four histories (P3-3 decision 2a): status changes, assignee changes,
 * escalations and comments, oldest first. Each source is already sorted; merging them here keeps the API simple.
 */
export function mergeTimeline(
  history: readonly Schemas['IncidentStatusChangeDto'][],
  assignments: readonly Schemas['IncidentAssignmentChangeDto'][],
  escalations: readonly Schemas['EscalationRecordDto'][],
  comments: readonly Schemas['IncidentCommentDto'][],
): TimelineEntry[] {
  const entries: TimelineEntry[] = [
    ...history.map((change) => ({
      kind: 'status' as const,
      at: change.occurredAtUtc,
      who: nameOf(change.actorName, 'Someone'),
      change,
    })),
    ...assignments.map((change) => ({
      kind: 'assignment' as const,
      at: change.occurredAtUtc,
      who: nameOf(change.actorName, 'Someone'),
      change,
    })),
    ...escalations.map((record) => ({
      kind: 'escalation' as const,
      at: record.escalatedAtUtc,
      who: record.triggeredBy === 'System' ? 'SLA monitor' : nameOf(record.actorName, 'Someone'),
      record,
    })),
    ...comments.map((comment) => ({
      kind: 'comment' as const,
      at: comment.createdAtUtc,
      who: nameOf(comment.authorName, 'Someone'),
      comment,
    })),
  ];
  return entries.sort((a, b) => Date.parse(a.at) - Date.parse(b.at) || order[a.kind] - order[b.kind]);
}

const statusText: Record<Schemas['IncidentStatus'], string> = {
  New: 'New',
  Assigned: 'Assigned',
  InProgress: 'In progress',
  Resolved: 'Resolved',
  Closed: 'Closed',
};

/** One line of the story in words. */
export function describe(entry: TimelineEntry): string {
  switch (entry.kind) {
    case 'status': {
      const { fromStatus, toStatus, note } = entry.change;
      if (fromStatus === null) return note ?? 'Reported the incident';
      if (fromStatus === toStatus) return note ?? 'Updated the incident';
      return `${statusText[fromStatus]} → ${statusText[toStatus]}${note ? `: ${note}` : ''}`;
    }
    case 'assignment': {
      const to = entry.change.newAssigneeName ?? 'someone';
      return entry.change.previousAssigneeId
        ? `Reassigned from ${entry.change.previousAssigneeName ?? 'someone'} to ${to}`
        : `Assigned to ${to}`;
    }
    case 'escalation':
      return `Escalation: ${entry.record.action}`;
    case 'comment':
      return entry.comment.body;
  }
}
