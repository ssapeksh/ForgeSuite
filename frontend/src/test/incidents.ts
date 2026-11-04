// Incident fixtures (P3-3): an incident whose times are relative to "now", and the people who look at it.
import type { Schemas } from '../api/client';
import { makeMe } from './server';

const minutes = (n: number) => new Date(Date.now() + n * 60_000).toISOString();

export const reporter = makeMe({ id: 'u-alice', displayName: 'Alice', roles: ['Requester'] });
export const heidi = makeMe({ id: 'u-heidi', displayName: 'Heidi', roles: ['Requester', 'SupportAgent'] });
export const ivan = makeMe({ id: 'u-ivan', displayName: 'Ivan', roles: ['Requester', 'SupportAgent'] });
export const admin = makeMe({ id: 'u-admin', displayName: 'Ada Admin', roles: ['Admin'] });

/** A P1 reported <paramref name="reportedMinutesAgo"/> minutes ago: response due 15 min after, resolution 4 h after. */
export function makeIncident(
  overrides: Partial<Schemas['IncidentDto']> = {},
  reportedMinutesAgo = 5,
): Schemas['IncidentDto'] {
  return {
    id: 'inc-1',
    number: 'INC-1001',
    title: 'Checkout is down',
    description: 'Every payment fails with 502.',
    categoryId: 1,
    categoryName: 'Application',
    priority: 'P1Critical',
    status: 'New',
    reportedBy: reporter.id,
    reportedByName: 'Alice',
    assigneeId: null,
    assigneeName: null,
    slaPolicyId: 1,
    responseDueAtUtc: minutes(15 - reportedMinutesAgo),
    resolutionDueAtUtc: minutes(240 - reportedMinutesAgo),
    firstRespondedAtUtc: null,
    resolvedAtUtc: null,
    closedAtUtc: null,
    isOverdue: false,
    createdAtUtc: minutes(-reportedMinutesAgo),
    updatedAtUtc: minutes(-reportedMinutesAgo),
    eTag: '"v1"',
    ...overrides,
  };
}
