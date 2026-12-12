import { Chip, Link, List, ListItem, ListItemText } from '@mui/material';
import type { UseQueryResult } from '@tanstack/react-query';
import type { ReactNode } from 'react';
import { Link as RouterLink } from 'react-router';
import type { Schemas } from '../../api/client';
import { requestPath } from '../../auth/accountRouting';
import { Tile, TileLink } from './Tile';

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
  icon,
  empty,
  query,
  seeAll,
}: {
  id: string;
  title: string;
  icon?: ReactNode;
  empty: string;
  query: UseQueryResult<Page>;
  seeAll: string;
}) {
  return (
    <Tile
      id={id}
      title={title}
      icon={icon}
      count={query.data?.totalCount}
      query={query}
      isEmpty={query.data?.items.length === 0}
      empty={empty}
      footer={<TileLink to={seeAll} />}
    >
      <List dense aria-label={title}>
        {query.data?.items.map((request) => (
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
    </Tile>
  );
}
