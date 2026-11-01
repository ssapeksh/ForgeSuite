import { Outlet } from 'react-router';
import { ForbiddenPage } from '../features/ForbiddenPage';
import { hasAnyRole, type Role } from './roles';
import { useMe } from './useMe';

/**
 * Pages for one role, or any of several. Sits inside AccountGate, so "me" has loaded and the account is Active. The API
 * checks the same role on every call; this only spares people a page of 403s.
 */
export function RequireRole({ role }: { role: Role | readonly Role[] }) {
  const { data: me } = useMe();
  const roles: readonly Role[] = typeof role === 'string' ? [role] : role;
  return hasAnyRole(me, roles) ? <Outlet /> : <ForbiddenPage />;
}
