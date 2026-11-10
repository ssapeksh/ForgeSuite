import type { Plan } from './queries';

// Plain helpers for the API clients screens, kept out of the component files so fast refresh works.

/** What a dialog reports to the page when it closes, shown as a snackbar. */
export interface Outcome {
  severity: 'success' | 'warning';
  message: string;
}

export const staleClientOutcome: Outcome = {
  severity: 'warning',
  message: 'Someone else changed this client while you were editing. It has been refreshed: check it and try again.',
};

/** "60 per minute", "3,000 per minute", "10 per hour". */
export function describeLimit(plan: Pick<Plan, 'permitLimit' | 'windowSeconds'>): string {
  const units: Record<number, string> = { 60: 'minute', 3600: 'hour' };
  const per = units[plan.windowSeconds] ?? `${String(plan.windowSeconds)} seconds`;
  return `${plan.permitLimit.toLocaleString('en-GB')} per ${per}`;
}

export function describeQuota(quota: number | null): string {
  return quota === null ? 'unlimited' : `${quota.toLocaleString('en-GB')} a month`;
}

function show(value: unknown): string {
  if (Array.isArray(value)) return value.length ? value.map(show).join(', ') : 'none';
  switch (typeof value) {
    case 'string':
      return value;
    case 'number':
    case 'boolean':
      return String(value);
    case 'undefined':
      return '—';
    default:
      return value === null ? '—' : JSON.stringify(value);
  }
}

/** An audit record's JSON details as a line a person reads: "added: stock.read, usage.read · removed: none". */
export function describeDetails(details: string): string {
  try {
    const parsed = JSON.parse(details) as Record<string, unknown>;
    return Object.entries(parsed)
      .map(([name, value]) => `${name}: ${show(value)}`)
      .join(' · ');
  } catch {
    return details;
  }
}
