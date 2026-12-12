import { Box, Card, CardContent, Link, Skeleton, Stack, Typography } from '@mui/material';
import type { ReactNode } from 'react';
import { Link as RouterLink } from 'react-router';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { numberFormat } from './format';

/** What a tile needs from its main query: whether it's loading or failed, and how to try again. */
interface TileQuery {
  isPending: boolean;
  isError: boolean;
  error: unknown;
  refetch: () => unknown;
}

/**
 * One Dashboard tile (P6-3): a heading, its number, then a loading, error, empty or filled body. Each tile has its own
 * query, so a failing module shows its error and a retry here while the other tiles carry on.
 */
export function Tile({
  id,
  title,
  icon,
  count,
  countLabel = 'total',
  summary,
  query,
  isEmpty,
  empty,
  footer,
  children,
}: {
  id: string;
  title: string;
  /** A decorative icon before the heading (the heading names the tile). */
  icon?: ReactNode;
  /** The tile's number; a dash until it has loaded (or when it couldn't). */
  count: number | undefined;
  countLabel?: string;
  /** A line under the heading, e.g. "3 overdue". */
  summary?: ReactNode;
  query: TileQuery;
  isEmpty: boolean;
  empty: string;
  footer: ReactNode;
  children?: ReactNode;
}) {
  const headingId = `${id}-heading`;

  return (
    <Card component="section" aria-labelledby={headingId} variant="outlined" sx={{ height: '100%' }}>
      <CardContent>
        <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'baseline', gap: 2 }}>
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
            {icon && <Box sx={{ display: 'flex', color: 'primary.main' }}>{icon}</Box>}
            <Typography id={headingId} variant="h6" component="h2">
              {title}
            </Typography>
          </Stack>
          <Typography variant="h4" component="p" aria-label={`${title}: ${countLabel}`} data-testid={`${id}-count`}>
            {count === undefined ? '–' : numberFormat.format(count)}
          </Typography>
        </Stack>
        {summary}

        {/* A plain span may not carry a name (axe aria-prohibited-attr, P6-6); an indeterminate progressbar may. */}
        {query.isPending && (
          <Skeleton variant="rounded" height={96} sx={{ mt: 2 }} role="progressbar" aria-label={`Loading ${title}`} />
        )}
        {query.isError && <ErrorPanel error={query.error} onRetry={() => void query.refetch()} />}
        {!query.isPending && !query.isError && isEmpty && (
          <Typography color="text.secondary" sx={{ mt: 2 }}>
            {empty}
          </Typography>
        )}
        {!query.isPending && !query.isError && !isEmpty && children}

        <Stack direction="row" spacing={2} sx={{ mt: 1, flexWrap: 'wrap' }}>
          {footer}
        </Stack>
      </CardContent>
    </Card>
  );
}

/** A link at the bottom of a tile, to the page that has everything. */
export function TileLink({ to, children = 'See all' }: { to: string; children?: ReactNode }) {
  return (
    <Link component={RouterLink} to={to}>
      {children}
    </Link>
  );
}
