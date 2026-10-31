import { Outlet } from 'react-router';
import { ForbiddenPage } from '../features/ForbiddenPage';
import { hasRole, type Role } from './roles';
import { useMe } from './useMe';

/**
 * Pages for one role only. Sits inside AccountGate, so "me" has loaded and the account is Active. The API checks the
 * same role on every call; this only spares people a page of 403s.
 */
export function RequireRole({ role }: { role: Role }) {
  const { data: me } = useMe();
  return hasRole(me, role) ? <Outlet /> : <ForbiddenPage />;
}
