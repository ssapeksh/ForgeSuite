import { describe as group, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import { admin, heidi, ivan, makeIncident, reporter } from '../../test/incidents';
import { availableActions } from './actions';
import { percentElapsed, relativeTo, slaLabel, slaState } from './sla';
import { describe, mergeTimeline } from './timeline';

const at = (iso: string) => new Date(iso);

group('slaState', () => {
  // A P1 reported at 10:00: response due 10:15, resolution due 14:00.
  const base = {
    status: 'New' as const,
    createdAtUtc: '2026-11-04T10:00:00Z',
    responseDueAtUtc: '2026-11-04T10:15:00Z',
    resolutionDueAtUtc: '2026-11-04T14:00:00Z',
    firstRespondedAtUtc: null,
    resolvedAtUtc: null,
  };

  it('is on track early, at risk from 80 % of the target, overdue once it passes', () => {
    expect(slaState(base, at('2026-11-04T10:05:00Z')).kind).toBe('onTrack');
    expect(slaState(base, at('2026-11-04T10:12:00Z'))).toMatchObject({ kind: 'atRisk', target: 'response' });
    expect(slaState(base, at('2026-11-04T10:16:00Z'))).toMatchObject({ kind: 'overdue', target: 'response' });
  });

  it('moves on to the resolution target once someone responded', () => {
    const responded = { ...base, status: 'Assigned' as const, firstRespondedAtUtc: '2026-11-04T10:10:00Z' };
    expect(slaState(responded, at('2026-11-04T10:30:00Z'))).toMatchObject({ kind: 'onTrack', target: 'resolution' });
    expect(slaState(responded, at('2026-11-04T13:20:00Z')).kind).toBe('atRisk'); // 83 % of 4 h
    expect(slaState(responded, at('2026-11-04T14:01:00Z'))).toMatchObject({ kind: 'overdue', target: 'resolution' });
  });

  it('is overdue on resolution even before anyone responded', () => {
    expect(slaState(base, at('2026-11-04T15:00:00Z'))).toMatchObject({ kind: 'overdue', target: 'resolution' });
  });

  it('says met or missed once resolved, and nothing without an SLA', () => {
    expect(
      slaState({ ...base, status: 'Resolved', resolvedAtUtc: '2026-11-04T13:00:00Z' }, at('2026-11-05T00:00:00Z')).kind,
    ).toBe('met');
    expect(
      slaState({ ...base, status: 'Closed', resolvedAtUtc: '2026-11-04T15:00:00Z' }, at('2026-11-05T00:00:00Z')).kind,
    ).toBe('missed');
    expect(
      slaState({ ...base, responseDueAtUtc: null, resolutionDueAtUtc: null }, at('2026-11-04T10:00:00Z')).kind,
    ).toBe('none');
  });

  it('labels and relative times read naturally', () => {
    const now = at('2026-11-04T10:05:00Z');
    expect(slaLabel(slaState(base, now), now)).toBe('On track (response) · due in 10 min');
    expect(relativeTo('2026-11-04T07:00:00Z', now)).toBe('3 h 5 min ago');
    expect(relativeTo('2026-11-06T12:05:00Z', now)).toBe('in 2 d 2 h');
    expect(percentElapsed('2026-11-04T10:00:00Z', '2026-11-04T10:15:00Z', at('2026-11-04T10:12:00Z'))).toBe(80);
  });
});

group('availableActions', () => {
  it('follows the transition table and who may act (ADR-017)', () => {
    expect(availableActions(makeIncident(), reporter)).toEqual(['comment']);
    expect(availableActions(makeIncident(), heidi)).toEqual(['assign', 'triage', 'escalate', 'comment']);

    const heidis = makeIncident({ status: 'Assigned', assigneeId: heidi.id });
    expect(availableActions(heidis, heidi)).toContain('start');
    expect(availableActions(heidis, ivan)).not.toContain('start'); // not the assignee
    expect(availableActions(heidis, admin)).toContain('start');

    const resolved = makeIncident({ status: 'Resolved', assigneeId: heidi.id });
    expect(availableActions(resolved, reporter)).toEqual(['reopen', 'close', 'comment']);
    expect(availableActions(makeIncident({ status: 'Closed' }), heidi)).toEqual([]);
  });
});

group('the timeline', () => {
  const status = (
    at: string,
    from: Schemas['IncidentStatus'] | null,
    to: Schemas['IncidentStatus'],
    note: string | null = null,
  ) => ({
    fromStatus: from,
    toStatus: to,
    actorId: 'u',
    actorName: 'Heidi',
    note,
    occurredAtUtc: at,
  });

  it('merges the four histories oldest first, a status line before its assignment line', () => {
    const entries = mergeTimeline(
      [status('2026-11-04T10:00:00Z', null, 'New', 'Reported'), status('2026-11-04T10:10:00Z', 'New', 'Assigned')],
      [
        {
          previousAssigneeId: null,
          previousAssigneeName: null,
          newAssigneeId: 'u-heidi',
          newAssigneeName: 'Heidi',
          actorId: 'u-heidi',
          actorName: 'Heidi',
          occurredAtUtc: '2026-11-04T10:10:00Z',
        },
      ],
      [
        {
          id: 1,
          targetType: 'Resolution',
          stage: 1,
          dueAtUtc: '2026-11-04T13:12:00Z',
          escalatedAtUtc: '2026-11-04T13:13:00Z',
          triggeredBy: 'System',
          actorId: null,
          actorName: null,
          targetPositionId: 7,
          action: 'Warning (80 % of the resolution target): escalated to Support Engineer',
        },
      ],
      [{ id: 1, authorId: 'u-alice', authorName: 'Alice', body: 'Still broken', createdAtUtc: '2026-11-04T11:00:00Z' }],
    );

    expect(entries.map((e) => [e.kind, e.who])).toEqual([
      ['status', 'Heidi'],
      ['status', 'Heidi'],
      ['assignment', 'Heidi'],
      ['comment', 'Alice'],
      ['escalation', 'SLA monitor'],
    ]);
    expect(entries.map(describe)).toEqual([
      'Reported',
      'New → Assigned',
      'Assigned to Heidi',
      'Still broken',
      'Escalation: Warning (80 % of the resolution target): escalated to Support Engineer',
    ]);
  });
});
