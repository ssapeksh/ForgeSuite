import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';
import { ApiError, messageFor } from '../../api/problem';
import { incidentKeys, type Incident } from './queries';

/** The lifecycle commands (ADR-017 §6). Each sends the incident's ETag as If-Match. */
export type IncidentAction =
  | { kind: 'assign'; assigneeId: string }
  | { kind: 'start' | 'close' }
  | { kind: 'resolve' | 'reopen'; note: string }
  | { kind: 'triage'; priority: Schemas['IncidentPriority']; categoryId: number; note: string };

/** After any change, every incident list and this incident's story may be out of date. */
function useRefreshIncidents() {
  const queryClient = useQueryClient();
  return () => void queryClient.invalidateQueries({ queryKey: incidentKeys.all });
}

export function useReportIncident() {
  const api = useApi();
  const refresh = useRefreshIncidents();
  return useMutation({
    mutationFn: (body: Schemas['ReportIncidentDto']) => unwrap(api.POST('/api/incidents', { body })),
    onSuccess: refresh,
  });
}

/**
 * One transition. A refusal also refreshes (the person was evidently looking at an incident that has moved on: 412
 * stale, or 409 not in that state any more).
 */
export function useIncidentAction(incident: Incident) {
  const api = useApi();
  const refresh = useRefreshIncidents();
  return useMutation({
    mutationFn: (action: IncidentAction) => {
      const options = { params: { path: { id: incident.id } }, headers: ifMatch(incident.eTag) };
      switch (action.kind) {
        case 'assign':
          return unwrap(
            api.POST('/api/incidents/{id}/assign', { ...options, body: { assigneeId: action.assigneeId } }),
          );
        case 'start':
          return unwrap(api.POST('/api/incidents/{id}/start', options));
        case 'close':
          return unwrap(api.POST('/api/incidents/{id}/close', options));
        case 'resolve':
          return unwrap(api.POST('/api/incidents/{id}/resolve', { ...options, body: { note: action.note } }));
        case 'reopen':
          return unwrap(api.POST('/api/incidents/{id}/reopen', { ...options, body: { note: action.note } }));
        case 'triage':
          return unwrap(
            api.POST('/api/incidents/{id}/triage', {
              ...options,
              body: { priority: action.priority, categoryId: action.categoryId, note: action.note },
            }),
          );
      }
    },
    onSettled: refresh,
  });
}

/** Comments and escalations add records; no If-Match (ADR-017 §6, §7). */
export function useAddComment(id: string) {
  const api = useApi();
  const refresh = useRefreshIncidents();
  return useMutation({
    mutationFn: (body: string) =>
      unwrap(api.POST('/api/incidents/{id}/comments', { params: { path: { id } }, body: { body } })),
    onSuccess: refresh,
  });
}

export function useEscalate(id: string) {
  const api = useApi();
  const refresh = useRefreshIncidents();
  return useMutation({
    mutationFn: (reason: string) =>
      unwrap(api.POST('/api/incidents/{id}/escalate', { params: { path: { id } }, body: { reason } })),
    onSettled: refresh,
  });
}

const byCode: Record<string, string> = {
  'incident.invalid_transition':
    'The incident has moved on since you loaded it, so that can no longer be done. It has been refreshed.',
  'incident.not_assignee': 'Only the assignee (or an admin) can do that. Assign it to yourself first.',
  'incident.assignee_not_in_team': 'That person is no longer in the support team. Choose someone else.',
  'incident.already_assigned': 'The incident is already assigned to that person.',
  'incident.triage_unchanged': 'Priority and category are already set to those values.',
  'incident.fully_escalated': 'Every escalation stage has already been recorded for this incident.',
  'incident.escalation_race': 'Someone escalated this incident at the same moment. It has been refreshed.',
  'incident.closed': 'This incident is closed. Report a new one instead.',
};

/** IncidentHub's messages first, then the app-wide ones (401, 403, 412 "someone else changed this"…). */
export function incidentMessage(error: unknown): string {
  if (error instanceof ApiError && error.code) {
    const known = byCode[error.code];
    if (known) return known;
    if (error.code.startsWith('incident.') && error.problem.detail) return error.problem.detail;
  }
  return messageFor(error);
}
