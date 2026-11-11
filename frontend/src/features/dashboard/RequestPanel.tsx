import {
  Card,
  CardContent,
  Chip,
  Link,
  List,
  ListItem,
  ListItemText,
  Skeleton,
  Stack,
  Typography,
} from '@mui/material';
import type { UseQueryResult } from '@tanstack/react-query';
import { Link as RouterLink } from 'react-router';
import type { Schemas } from '../../api/client';
import { requestPath } from '../../auth/accountRouting';
import { ErrorPanel } from '../../layout/ErrorPanel';

type Page = Schemas['PagedResultOfRequestResponseDto'];
type Status = Schemas['RequestStatus'];

const statusLabel: Record<Status, string> = {
  Draft: 'Draft',
  PendingApproval: 'Pending approval',
  Approved: 'Approved',
  Rejected: 'Rejected',
};

const statusColor: Record<Status, 'default' | 'warning' | 'success' | 'error'> = {
  Draft: 'default',
  PendingApproval: 'warning',
  Approved: 'success',
  Rejected: 'error',
};

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' });

/** A Dashboard card: the total, then the first few requests, each opening its page (P6-1), and a link to all of them. */
export function RequestPanel({
  id,
  title,
  empty,
  query,
  seeAll,
}: {
  id: string;
  title: string;
  empty: string;
  query: UseQueryResult<Page>;
  seeAll: string;
}) {
  const headingId = `${id}-heading`;

  return (
    <Card component="section" aria-labelledby={headingId} variant="outlined">
      <CardContent>
        <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'baseline' }}>
          <Typography id={headingId} variant="h6" component="h2">
            {title}
          </Typography>
          <Typography variant="h4" component="p" aria-label={`${title}: total`} data-testid={`${id}-count`}>
            {query.data ? query.data.totalCount : '–'}
          </Typography>
        </Stack>

        {query.isPending && <Skeleton variant="rounded" height={96} sx={{ mt: 2 }} aria-label="Loading" />}
        {query.isError && <ErrorPanel error={query.error} onRetry={() => void query.refetch()} />}
        {query.data?.items.length === 0 && (
          <Typography color="text.secondary" sx={{ mt: 2 }}>
            {empty}
          </Typography>
        )}
        {query.data && query.data.items.length > 0 && (
          <List dense aria-label={title}>
            {query.data.items.map((request) => (
              <ListItem
                key={request.id}
                disableGutters
                secondaryAction={
                  <Chip size="small" label={statusLabel[request.status]} color={statusColor[request.status]} />
                }
              >
                <ListItemText
                  primary={
                    <Link component={RouterLink} to={requestPath(request.id)}>
                      {request.title}
                    </Link>
                  }
                  secondary={`${request.priority ?? 'Normal'} priority · ${dateFormat.format(new Date(request.createdAtUtc))}`}
                />
              </ListItem>
            ))}
          </List>
        )}
        <Link component={RouterLink} to={seeAll} sx={{ display: 'inline-block', mt: 1 }}>
          See all
        </Link>
      </CardContent>
    </Card>
  );
}
