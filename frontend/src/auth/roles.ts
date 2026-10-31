import type { Schemas } from '../api/client';

/** Realm roles from the token (ADR-001), as /api/users/me reports them. */
export const Roles = {
  Admin: 'Admin',
  Requester: 'Requester',
} as const;

export type Role = (typeof Roles)[keyof typeof Roles];

export function hasRole(me: Pick<Schemas['MeDto'], 'roles'> | undefined, role: Role): boolean {
  return me?.roles.includes(role) ?? false;
}
