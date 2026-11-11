import { ApiError, isConcurrencyConflict } from '../../../api/problem';
import type { Assignment, User } from './queries';

export type UserTab = 'active' | 'deactivated' | 'all';

export const userTabs: Record<UserTab, string> = { active: 'Active', deactivated: 'Deactivated', all: 'All' };

export const isUserTab = (value: string | null): value is UserTab => value !== null && value in userTabs;

/** The accounts a tab shows. Pending and Rejected ones only under All: Registrations is where they're decided (decision 2a). */
export function usersOnTab(users: readonly User[], tab: UserTab): User[] {
  if (tab === 'all') return [...users];
  const status = tab === 'active' ? 'Active' : 'Deactivated';
  return users.filter((u) => u.status === status);
}

/** "Head of Finance, Finance" for each user's primary assignment (the list column). */
export function primaryPositions(assignments: readonly Assignment[]): Map<string, string> {
  const byUser = new Map<string, string>();
  for (const a of assignments)
    if (a.isPrimary && a.endsOnUtc === null) byUser.set(a.userId, `${a.positionTitle}, ${a.departmentName}`);
  return byUser;
}

/** Current assignments first (primary on top, then oldest first), then ended ones (most recently ended first). */
export function splitAssignments(assignments: readonly Assignment[]): { current: Assignment[]; ended: Assignment[] } {
  const current = assignments
    .filter((a) => a.endsOnUtc === null)
    .sort((a, b) => Number(b.isPrimary) - Number(a.isPrimary) || a.startsOnUtc.localeCompare(b.startsOnUtc));
  const ended = assignments
    .filter((a): a is Assignment & { endsOnUtc: string } => a.endsOnUtc !== null)
    .sort((a, b) => b.endsOnUtc.localeCompare(a.endsOnUtc));
  return { current, ended };
}

/** Who did it, for people: the system (seeders, rows from before the audit columns) has no name. */
export const actorName = (name: string | null) => name ?? 'System';

/**
 * A command that lost to another admin's change: a stale account version (412, or a status that has moved on), an
 * assignment someone else ended, or the one-primary rule tripped by a simultaneous promotion. The dialog closes and
 * the page shows what's true now; any other error stays in the dialog to be fixed there.
 */
export function lostARace(error: unknown): boolean {
  if (isConcurrencyConflict(error)) return true;
  return error instanceof ApiError && (error.code === 'conflict.duplicate' || error.code === 'assignment.ended');
}

export const staleMessage =
  'Another administrator changed this account at the same time. The page shows it as it is now.';
