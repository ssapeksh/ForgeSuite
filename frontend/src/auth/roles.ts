import type { Schemas } from '../api/client';

/** Realm roles from the token (ADR-001), as /api/users/me reports them. */
export const Roles = {
  Admin: 'Admin',
  Requester: 'Requester',
  InventoryOperator: 'InventoryOperator',
  SupportAgent: 'SupportAgent',
} as const;

export type Role = (typeof Roles)[keyof typeof Roles];

export function hasRole(me: Pick<Schemas['MeDto'], 'roles'> | undefined, role: Role): boolean {
  return me?.roles.includes(role) ?? false;
}

/** True when the user has at least one of <paramref name="roles"/>. */
export function hasAnyRole(me: Pick<Schemas['MeDto'], 'roles'> | undefined, roles: readonly Role[]): boolean {
  return roles.some((role) => hasRole(me, role));
}

/** Who may read stock history (movements, transfers, reservations): the API's rule (P2-2 decision 3a). */
export const inventoryHistoryReaders = [Roles.InventoryOperator, Roles.Admin] as const;

/**
 * Who records stock (receive, issue, adjust, transfer, reserve, release, consume): inventory operators, and admins, who
 * hold every role's permissions (2026-11-15). The API's rule (CatalogAccess.StockKeepers).
 */
export const stockKeepers = [Roles.InventoryOperator, Roles.Admin] as const;

/** Who may create, edit and (de)activate products and warehouses: the API's rule (P2-1). */
export const catalogEditors = [Roles.InventoryOperator, Roles.Admin] as const;

/** Who works incidents (assign, start, resolve, triage, escalate) and sees them all: the API's rule (ADR-017). */
export const incidentSupport = [Roles.SupportAgent, Roles.Admin] as const;
