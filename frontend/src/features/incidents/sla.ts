import type { Schemas } from '../../api/client';

type SlaFields = Pick<
  Schemas['IncidentDto'],
  'status' | 'createdAtUtc' | 'responseDueAtUtc' | 'resolutionDueAtUtc' | 'firstRespondedAtUtc' | 'resolvedAtUtc'
>;

/** The share of a target's time at which escalation warns (the first escalation level, ADR-017 §7). */
export const atRiskPercent = 80;

export type SlaState =
  | { kind: 'none' }
  | { kind: 'met' | 'missed' }
  | { kind: 'onTrack' | 'atRisk' | 'overdue'; target: 'response' | 'resolution'; dueAt: string };

/**
 * Where an incident stands against its SLA at <paramref name="now"/> (P3-3 decision 4a). A pure function, so the badge
 * is easy to test and changes as the clock moves, between refetches too.
 * - No deadlines: no SLA.
 * - Resolved or closed: met if it was resolved by the resolution deadline, otherwise missed.
 * - Open: the target that matters next is the response until someone responded, then the resolution. Overdue once an
 *   unmet deadline has passed; at risk from 80 % of that target's time (when escalation warns); on track before.
 */
export function slaState(incident: SlaFields, now: Date): SlaState {
  const { responseDueAtUtc: response, resolutionDueAtUtc: resolution } = incident;
  if (!response || !resolution) return { kind: 'none' };

  if (incident.status === 'Resolved' || incident.status === 'Closed') {
    const resolvedAt = incident.resolvedAtUtc ? Date.parse(incident.resolvedAtUtc) : now.getTime();
    return { kind: resolvedAt <= Date.parse(resolution) ? 'met' : 'missed' };
  }

  const responded = incident.firstRespondedAtUtc !== null;
  const t = now.getTime();
  // The resolution deadline can pass before anyone responds: that's overdue too.
  if (t > Date.parse(resolution)) return { kind: 'overdue', target: 'resolution', dueAt: resolution };
  if (!responded && t > Date.parse(response)) return { kind: 'overdue', target: 'response', dueAt: response };

  const target = responded ? 'resolution' : 'response';
  const dueAt = responded ? resolution : response;
  const elapsed = percentElapsed(incident.createdAtUtc, dueAt, now);
  return { kind: elapsed >= atRiskPercent ? 'atRisk' : 'onTrack', target, dueAt };
}

/** Whole percent of the time from <paramref name="start"/> to <paramref name="due"/> that has passed. */
export function percentElapsed(start: string, due: string, now: Date): number {
  const total = Date.parse(due) - Date.parse(start);
  if (total <= 0) return 100;
  return Math.floor(((now.getTime() - Date.parse(start)) * 100) / total);
}

/** "in 12 min", "3 h 5 min ago", "2 d 4 h": how far a deadline is from now, rounded down to whole minutes. */
export function relativeTo(dueAt: string, now: Date): string {
  const minutes = Math.floor(Math.abs(Date.parse(dueAt) - now.getTime()) / 60_000);
  const days = Math.floor(minutes / 1440);
  const hours = Math.floor((minutes % 1440) / 60);
  const rest = minutes % 60;
  const [d, h, m] = [String(days), String(hours), String(rest)];
  const span = days > 0 ? `${d} d ${h} h` : hours > 0 ? `${h} h ${m} min` : `${m} min`;
  return Date.parse(dueAt) >= now.getTime() ? `in ${span}` : `${span} ago`;
}

/** A short label for the badge. */
export function slaLabel(state: SlaState, now: Date): string {
  switch (state.kind) {
    case 'none':
      return 'No SLA';
    case 'met':
      return 'SLA met';
    case 'missed':
      return 'SLA missed';
    case 'overdue':
      return `Overdue (${state.target}) · ${relativeTo(state.dueAt, now)}`;
    case 'atRisk':
      return `At risk (${state.target}) · due ${relativeTo(state.dueAt, now)}`;
    case 'onTrack':
      return `On track (${state.target}) · due ${relativeTo(state.dueAt, now)}`;
  }
}
