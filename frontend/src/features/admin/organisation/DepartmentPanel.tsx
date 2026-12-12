import {
  Button,
  Card,
  CardContent,
  Chip,
  Link,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { Link as RouterLink } from 'react-router';
import { userPath } from '../../../auth/accountRouting';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { ActiveDialog, DepartmentDialog, PositionDialog, type Outcome } from './Dialogs';
import { holdersByPosition, pathTo, type FlatDepartment } from './logic';
import { useAllPositions, useDepartment, useHolders, type Department, type Position } from './queries';
import { AddIcon } from '../../../layout/icons';

type Open =
  | { kind: 'edit-department' }
  | { kind: 'new-sub-department' }
  | { kind: 'department-active' }
  | { kind: 'new-position' }
  | { kind: 'edit-position'; position: Position }
  | { kind: 'position-active'; position: Position }
  | null;

const who = (name: string | null) => name ?? 'System';

/** The selected department: details with Edit / Deactivate / Reactivate / New sub-department, then its positions. */
export function DepartmentPanel({
  id,
  flat,
  onSelect,
  onOutcome,
}: {
  id: number;
  flat: FlatDepartment[];
  onSelect: (id: number) => void;
  onOutcome: (o: Outcome) => void;
}) {
  const department = useDepartment(id);
  const positions = useAllPositions();
  const holders = useHolders();
  const [open, setOpen] = useState<Open>(null);

  if (department.isPending) return <Card variant="outlined" aria-busy="true" />;
  if (department.isError) return <ErrorPanel error={department.error} onRetry={() => void department.refetch()} />;
  const d: Department = department.data;
  const all = positions.data ?? [];
  const mine = all.filter((p) => p.departmentId === d.id);
  const byPosition = holdersByPosition(holders.data ?? []);
  const titles = new Map(all.map((p) => [p.id, p.title]));
  const parent = d.parentDepartmentId === null ? null : flat.find((x) => x.id === d.parentDepartmentId);

  const close = () => {
    setOpen(null);
  };
  const done = (result: Outcome) => {
    setOpen(null);
    onOutcome(result);
  };

  return (
    <Stack spacing={2}>
      <Card component="section" aria-labelledby="department-heading" variant="outlined">
        <CardContent>
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ alignItems: { sm: 'center' } }}>
            <Typography id="department-heading" variant="h5" component="h2" sx={{ flexGrow: 1 }}>
              {d.name}
            </Typography>
            {d.isActive ? <Chip label="Active" color="success" size="small" /> : <Chip label="Inactive" size="small" />}
          </Stack>
          <Typography color="text.secondary">
            {d.code} · {pathTo(flat, d.id)}
          </Typography>
          <Typography color="text.secondary">
            {parent ? (
              <>
                Part of{' '}
                <Link
                  component="button"
                  type="button"
                  onClick={() => {
                    onSelect(parent.id);
                  }}
                >
                  {parent.name}
                </Link>
              </>
            ) : (
              'Top level'
            )}{' '}
            · created by {who(d.createdByName)} · last changed by {who(d.updatedByName)}
          </Typography>
          <Stack direction="row" spacing={1} sx={{ mt: 2, flexWrap: 'wrap' }}>
            <Button
              onClick={() => {
                setOpen({ kind: 'edit-department' });
              }}
            >
              Edit
            </Button>
            {d.isActive && (
              <Button
                startIcon={<AddIcon />}
                onClick={() => {
                  setOpen({ kind: 'new-sub-department' });
                }}
              >
                New sub-department
              </Button>
            )}
            <Button
              color={d.isActive ? 'error' : 'primary'}
              onClick={() => {
                setOpen({ kind: 'department-active' });
              }}
            >
              {d.isActive ? 'Deactivate' : 'Reactivate'}
            </Button>
          </Stack>
        </CardContent>
      </Card>

      <Card component="section" aria-labelledby="positions-heading" variant="outlined">
        <CardContent>
          <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
            <Typography id="positions-heading" variant="h6" component="h2">
              Positions
            </Typography>
            {d.isActive && (
              <Button
                startIcon={<AddIcon />}
                onClick={() => {
                  setOpen({ kind: 'new-position' });
                }}
              >
                New position
              </Button>
            )}
          </Stack>
          {(positions.isError || holders.isError) && (
            <ErrorPanel
              error={positions.error ?? holders.error}
              onRetry={() => {
                void positions.refetch();
                void holders.refetch();
              }}
            />
          )}
          {positions.data && mine.length === 0 && (
            <Typography color="text.secondary" sx={{ mt: 1 }}>
              No positions in this department yet.
            </Typography>
          )}
          {mine.length > 0 && (
            <TableContainer>
              <Table size="small" aria-label={`Positions in ${d.name}`}>
                <TableHead>
                  <TableRow>
                    <TableCell>Title</TableCell>
                    <TableCell>Rank</TableCell>
                    <TableCell>Reports to</TableCell>
                    <TableCell>Held by</TableCell>
                    <TableCell>Status</TableCell>
                    <TableCell align="right">Actions</TableCell>
                  </TableRow>
                </TableHead>
                <TableBody>
                  {mine.map((p) => {
                    const held = byPosition.get(p.id) ?? [];
                    return (
                      <TableRow key={p.id}>
                        <TableCell>{p.title}</TableCell>
                        <TableCell>{p.rank}</TableCell>
                        <TableCell>
                          {p.reportsToPositionId === null ? '—' : (titles.get(p.reportsToPositionId) ?? '—')}
                        </TableCell>
                        <TableCell>
                          {held.length === 0 ? (
                            <Typography component="span" color="text.secondary">
                              Vacant
                            </Typography>
                          ) : (
                            held.map((a, i) => (
                              <span key={a.id}>
                                {i > 0 && ', '}
                                <Link component={RouterLink} to={userPath(a.userId)}>
                                  {a.userDisplayName}
                                </Link>
                              </span>
                            ))
                          )}
                        </TableCell>
                        <TableCell>{p.isActive ? 'Active' : 'Inactive'}</TableCell>
                        <TableCell align="right">
                          <Button
                            size="small"
                            aria-label={`Edit ${p.title}`}
                            onClick={() => {
                              setOpen({ kind: 'edit-position', position: p });
                            }}
                          >
                            Edit
                          </Button>
                          <Button
                            size="small"
                            color={p.isActive ? 'error' : 'primary'}
                            aria-label={`${p.isActive ? 'Deactivate' : 'Reactivate'} ${p.title}`}
                            onClick={() => {
                              setOpen({ kind: 'position-active', position: p });
                            }}
                          >
                            {p.isActive ? 'Deactivate' : 'Reactivate'}
                          </Button>
                        </TableCell>
                      </TableRow>
                    );
                  })}
                </TableBody>
              </Table>
            </TableContainer>
          )}
        </CardContent>
      </Card>

      {open?.kind === 'edit-department' && (
        <DepartmentDialog flat={flat} department={d} onClose={close} onDone={done} />
      )}
      {open?.kind === 'new-sub-department' && (
        <DepartmentDialog
          flat={flat}
          parentId={d.id}
          onClose={close}
          onDone={(result, created) => {
            done(result);
            if (created) onSelect(created.id);
          }}
        />
      )}
      {open?.kind === 'department-active' && (
        <ActiveDialog target={{ kind: 'department', item: d }} onClose={close} onDone={done} />
      )}
      {open?.kind === 'new-position' && (
        <PositionDialog flat={flat} positions={all} departmentId={d.id} onClose={close} onDone={done} />
      )}
      {open?.kind === 'edit-position' && (
        <PositionDialog
          flat={flat}
          positions={all}
          position={open.position}
          departmentId={d.id}
          onClose={close}
          onDone={done}
        />
      )}
      {open?.kind === 'position-active' && (
        <ActiveDialog target={{ kind: 'position', item: open.position }} onClose={close} onDone={done} />
      )}
    </Stack>
  );
}
