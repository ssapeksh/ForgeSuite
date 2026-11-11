import type { Schemas } from '../../api/client';

type Incident = Schemas['IncidentDto'];

export const numberFormat = new Intl.NumberFormat();

const dateTimeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });

/** "P1Critical" → "P1": the short form the incident screens use in lists. */
export const priorityShort = (priority: Schemas['IncidentPriority']) => priority.slice(0, 2);

/** The deadline an overdue incident missed: the response one while nobody has responded, else the resolution one. */
export function missedDeadline(incident: Incident, now = Date.now()): string {
  const response = incident.responseDueAtUtc;
  if (incident.firstRespondedAtUtc === null && response !== null && new Date(response).getTime() < now)
    return `Response was due ${dateTimeFormat.format(new Date(response))}`;
  return incident.resolutionDueAtUtc === null
    ? 'Overdue'
    : `Resolution was due ${dateTimeFormat.format(new Date(incident.resolutionDueAtUtc))}`;
}
