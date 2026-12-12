import { Box, Button, Chip, LinearProgress, Link, List, ListItem, ListItemText, Typography } from '@mui/material';
import { Link as RouterLink } from 'react-router';
import type { Schemas } from '../../api/client';
import { apiClientPath, incidentPath, paths } from '../../auth/accountRouting';
import { useRegistrations } from '../admin/registrations/queries';
import {
  previewSize,
  useLowStockPreview,
  useMyOpenIncidents,
  useOpenIncidentCount,
  useOverdueIncidents,
  useUsageSummary,
} from './queries';
import { missedDeadline, numberFormat, priorityShort } from './format';
import { Tile, TileLink } from './Tile';
import { IncidentsIcon, InventoryIcon, KeyIcon, RegistrationsIcon } from '../../layout/icons';

type Incident = Schemas['IncidentDto'];

const incidentStatus: Record<Schemas['IncidentStatus'], string> = {
  New: 'New',
  Assigned: 'Assigned',
  InProgress: 'In progress',
  Resolved: 'Resolved',
  Closed: 'Closed',
};

function IncidentList({ label, items, detail }: { label: string; items: Incident[]; detail: (i: Incident) => string }) {
  return (
    <List dense aria-label={label}>
      {items.map((incident) => (
        <ListItem
          key={incident.id}
          disableGutters
          secondaryAction={incident.isOverdue && <Chip size="small" color="error" label="Overdue" />}
        >
          <ListItemText
            primary={
              <Link component={RouterLink} to={incidentPath(incident.id)}>
                {incident.number} · {incident.title}
              </Link>
            }
            secondary={detail(incident)}
          />
        </ListItem>
      ))}
    </List>
  );
}

/** Everyone: the incidents I reported that are still open. */
export function MyIncidentsTile() {
  const query = useMyOpenIncidents();
  return (
    <Tile
      id="my-incidents"
      title="My open incidents"
      icon={<IncidentsIcon />}
      count={query.data?.totalCount}
      query={query}
      isEmpty={query.data?.items.length === 0}
      empty="None of your incidents are open."
      footer={<TileLink to={`${paths.incidents}?view=mine`} />}
    >
      <IncidentList
        label="My open incidents"
        items={query.data?.items ?? []}
        detail={(i) => `${priorityShort(i.priority)} · ${incidentStatus[i.status]}`}
      />
    </Tile>
  );
}

/** Support and admins: how many incidents are open and how many overdue, with the most overdue ones. */
export function SupportIncidentsTile() {
  const open = useOpenIncidentCount();
  const overdue = useOverdueIncidents();
  const overdueCount = overdue.data?.totalCount;

  return (
    <Tile
      id="open-incidents"
      title="Open incidents"
      icon={<IncidentsIcon />}
      count={open.data}
      summary={
        overdueCount !== undefined && (
          <Typography color={overdueCount > 0 ? 'error' : 'text.secondary'} data-testid="overdue-count">
            {numberFormat.format(overdueCount)} overdue
          </Typography>
        )
      }
      query={overdue}
      isEmpty={overdue.data?.items.length === 0}
      empty="Nothing is overdue."
      footer={
        <>
          <TileLink to={paths.incidents}>All incidents</TileLink>
          <TileLink to={paths.incidentsOverdue}>Overdue queue</TileLink>
        </>
      }
    >
      <IncidentList
        label="Most overdue"
        items={overdue.data?.items ?? []}
        detail={(i) => `${priorityShort(i.priority)} · ${missedDeadline(i)}`}
      />
    </Tile>
  );
}

/** Operators and admins: products at or below their reorder threshold. */
export function LowStockTile() {
  const query = useLowStockPreview();
  return (
    <Tile
      id="low-stock"
      title="Low stock"
      icon={<InventoryIcon />}
      count={query.data?.totalCount}
      query={query}
      isEmpty={query.data?.items.length === 0}
      empty="Nothing is at or below its reorder threshold."
      footer={<TileLink to={paths.stock}>Open Stock</TileLink>}
    >
      <List dense aria-label="Low stock">
        {query.data?.items.map((item) => (
          <ListItem key={item.productId} disableGutters>
            <ListItemText
              primary={`${item.sku} · ${item.name}`}
              secondary={`${numberFormat.format(item.quantityAvailable)} ${item.unitOfMeasureCode} available · reorder at ${numberFormat.format(item.reorderThreshold)}`}
            />
          </ListItem>
        ))}
      </List>
    </Tile>
  );
}

/** Admins: this month's API usage across every client, the clients closest to their quota first (ISSUE-080). */
export function UsageTile() {
  const query = useUsageSummary();
  const totals = query.data?.totals;

  return (
    <Tile
      id="usage"
      title="API usage this month"
      icon={<KeyIcon />}
      count={totals?.units}
      countLabel="units"
      summary={
        totals && (
          <Typography color="text.secondary" data-testid="usage-totals">
            {numberFormat.format(totals.requests)} calls · {numberFormat.format(totals.rateLimited)} rate-limited ·{' '}
            {numberFormat.format(totals.serverErrors)} server errors
          </Typography>
        )
      }
      query={query}
      isEmpty={query.data?.clients.length === 0}
      empty="No API clients yet."
      footer={<TileLink to={paths.apiClients}>All API clients</TileLink>}
    >
      <List dense aria-label="Clients by share of quota">
        {query.data?.clients.slice(0, previewSize).map((client) => (
          <ListItem key={client.clientId} disableGutters sx={{ display: 'block' }}>
            <ListItemText
              primary={
                <>
                  <Link component={RouterLink} to={apiClientPath(client.clientId, 'usage')}>
                    {client.name}
                  </Link>
                  {!client.isActive && <Chip size="small" label="Inactive" sx={{ ml: 1 }} />}
                </>
              }
              secondary={
                client.monthlyQuota === null
                  ? `${client.plan ?? 'No plan'} · ${numberFormat.format(client.units)} units (no quota)`
                  : `${client.plan ?? 'No plan'} · ${numberFormat.format(client.units)} of ${numberFormat.format(client.monthlyQuota)} units (${numberFormat.format(client.percentUsed ?? 0)} %)`
              }
            />
            {client.percentUsed !== null && (
              <Box sx={{ pb: 1 }}>
                <LinearProgress
                  variant="determinate"
                  value={Math.min(100, client.percentUsed)}
                  color={client.percentUsed >= 100 ? 'error' : client.percentUsed >= 80 ? 'warning' : 'primary'}
                  aria-label={`${client.name}: ${numberFormat.format(client.percentUsed)} % of the monthly quota`}
                />
              </Box>
            )}
          </ListItem>
        ))}
      </List>
    </Tile>
  );
}

/** Admins: accounts waiting for approval (U5). */
export function RegistrationsTile() {
  const query = useRegistrations('Pending');
  return (
    <Tile
      id="registrations"
      title="Registrations waiting"
      icon={<RegistrationsIcon />}
      count={query.data?.length}
      query={query}
      isEmpty={query.data?.length === 0}
      empty="Nobody is waiting for approval."
      footer={
        <Button component={RouterLink} to={paths.registrations} variant="outlined" size="small">
          Review registrations
        </Button>
      }
    />
  );
}
