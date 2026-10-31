import { useAuth } from 'react-oidc-context';
import { Navigate, Outlet } from 'react-router';
import { ErrorPanel } from '../layout/ErrorPanel';
import { PageLoading } from '../layout/PageLoading';
import { paths, routeForStatus } from './accountRouting';
import { useMe } from './useMe';

/**
 * Lets only signed-in, Active accounts through to the pages inside it. Signed out → Home. Pending → "awaiting
 * approval". Rejected or Deactivated → "account closed". The API enforces the same rule (ADR-012); this only
 * spares people a screen full of errors.
 */
export function AccountGate() {
  const { isAuthenticated, isLoading } = useAuth();
  const me = useMe();

  // Still reading the session (or finishing the sign-in redirect): don't send anyone to Home yet.
  if (isLoading) return <PageLoading label="Signing you in" />;
  if (!isAuthenticated) return <Navigate to={paths.home} replace />;
  if (me.isPending) return <PageLoading label="Loading your account" />;
  if (me.isError) return <ErrorPanel error={me.error} onRetry={() => void me.refetch()} />;
  if (me.data.status === 'Active') return <Outlet />;

  return <Navigate to={routeForStatus(me.data.status)} replace />;
}
