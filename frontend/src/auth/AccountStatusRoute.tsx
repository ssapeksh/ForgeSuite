import { useAuth } from 'react-oidc-context';
import { Navigate, Outlet, useLocation } from 'react-router';
import { ErrorPanel } from '../layout/ErrorPanel';
import { PageLoading } from '../layout/PageLoading';
import { paths, routeForStatus } from './accountRouting';
import { useMe } from './useMe';

/**
 * For the "awaiting approval" and "account closed" pages: each is shown only to accounts in that state, so an
 * approved user who reloads "awaiting approval" lands on the Dashboard instead.
 */
export function AccountStatusRoute() {
  const { isAuthenticated, isLoading } = useAuth();
  const me = useMe();
  const { pathname } = useLocation();

  if (isLoading) return <PageLoading label="Signing you in" />;
  if (!isAuthenticated) return <Navigate to={paths.home} replace />;
  if (me.isPending) return <PageLoading label="Loading your account" />;
  if (me.isError) return <ErrorPanel error={me.error} onRetry={() => void me.refetch()} />;

  const target = routeForStatus(me.data.status);
  return target === pathname ? <Outlet /> : <Navigate to={target} replace />;
}
