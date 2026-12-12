import { usePageTitle } from '../../../layout/pageTitle';
import {
  Alert,
  Button,
  Card,
  CardContent,
  Chip,
  Link,
  List,
  ListItem,
  ListItemText,
  Snackbar,
  Stack,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { Link as RouterLink, useParams } from 'react-router';
import { messageFor } from '../../../api/problem';
import { paths } from '../../../auth/accountRouting';
import { useMe } from '../../../auth/useMe';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import { AssignDialog, DeactivateDialog, EndAssignmentDialog, ReactivateDialog, type Outcome } from './Dialogs';
import { actorName, lostARace, splitAssignments, staleMessage } from './logic';
import { useMakePrimary, useUser, useUserAssignments, type Assignment } from './queries';
import { StatusChip } from './StatusChip';
import { AddIcon } from '../../../layout/icons';

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium' });
const dateTimeFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const day = (iso: string) => dateFormat.format(new Date(iso));

type Open =
  { kind: 'deactivate' } | { kind: 'reactivate' } | { kind: 'assign' } | { kind: 'end'; assignment: Assignment } | null;

/**
 * One account (P6-4a): who they are, their status with Deactivate / Reactivate (If-Match on the account's version),
 * and the positions they hold: assign, make primary, end. Past positions stay visible with who ended them.
 */
export function UserPage() {
  const { id = '' } = useParams();
  const user = useUser(id);
  usePageTitle(user.data?.displayName);
  const assignments = useUserAssignments(id);
  const makePrimary = useMakePrimary();
  const { data: me } = useMe();
  const [open, setOpen] = useState<Open>(null);
  const [outcome, setOutcome] = useState<Outcome | null>(null);

  if (user.isPending) return <PageLoading label="Loading the user" />;
  if (user.isError) return <ErrorPanel error={user.error} onRetry={() => void user.refetch()} />;
  const u = user.data;
  const isMe = me?.id === u.id;
  const { current, ended } = splitAssignments(assignments.data ?? []);
  const decided = u.status === 'Active' || u.status === 'Deactivated';

  const close = () => {
    setOpen(null);
  };
  const done = (result: Outcome) => {
    setOpen(null);
    setOutcome(result);
  };

  const promote = (assignment: Assignment) => {
    makePrimary.mutate(assignment, {
      onSuccess: () => {
        setOutcome({ severity: 'success', message: `${assignment.positionTitle} is now the primary position.` });
      },
      onError: (error) => {
        setOutcome({ severity: 'warning', message: lostARace(error) ? staleMessage : messageFor(error) });
      },
    });
  };

  return (
    <Stack spacing={3}>
      <Link component={RouterLink} to={paths.users} underline="hover">
        ← All users
      </Link>

      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ alignItems: { sm: 'center' } }}>
        <Typography variant="h4" component="h1" sx={{ flexGrow: 1 }}>
          {u.displayName}
        </Typography>
        <StatusChip status={u.status} size="medium" />
        {u.status === 'Active' && !isMe && (
          <Button
            color="error"
            onClick={() => {
              setOpen({ kind: 'deactivate' });
            }}
          >
            Deactivate
          </Button>
        )}
        {u.status === 'Deactivated' && (
          <Button
            variant="contained"
            onClick={() => {
              setOpen({ kind: 'reactivate' });
            }}
          >
            Reactivate
          </Button>
        )}
      </Stack>

      {!decided && (
        <Alert severity="info">
          This registration hasn&apos;t been approved. Decide it under{' '}
          <Link component={RouterLink} to={paths.registrations}>
            Registrations
          </Link>
          .
        </Alert>
      )}
      {isMe && u.status === 'Active' && (
        <Alert severity="info">This is your account. Another administrator would have to deactivate it.</Alert>
      )}

      <Card component="section" aria-labelledby="account-heading" variant="outlined">
        <CardContent>
          <Typography id="account-heading" variant="h6" component="h2" gutterBottom>
            Account
          </Typography>
          <Typography>{u.email ?? 'No email on file'}</Typography>
          <Typography color="text.secondary">
            Registered {day(u.createdAtUtc)} ·{' '}
            {u.lastSeenAtUtc ? `last seen ${dateTimeFormat.format(new Date(u.lastSeenAtUtc))}` : 'never signed in'}
          </Typography>
          {u.statusReason && (
            <Typography sx={{ mt: 1 }}>
              <strong>Reason:</strong> {u.statusReason}
            </Typography>
          )}
          <Typography color="text.secondary" sx={{ mt: 1 }}>
            Roles are managed in Keycloak.
          </Typography>
        </CardContent>
      </Card>

      <Card component="section" aria-labelledby="positions-heading" variant="outlined">
        <CardContent>
          <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
            <Typography id="positions-heading" variant="h6" component="h2">
              Positions
            </Typography>
            {decided && (
              <Button
                startIcon={<AddIcon />}
                onClick={() => {
                  setOpen({ kind: 'assign' });
                }}
              >
                Assign position
              </Button>
            )}
          </Stack>
          {assignments.isError && <ErrorPanel error={assignments.error} onRetry={() => void assignments.refetch()} />}
          {assignments.data && current.length === 0 && (
            <Typography color="text.secondary" sx={{ mt: 1 }}>
              No position. They can sign in, but can&apos;t raise or approve requests until they have one.
            </Typography>
          )}
          <List aria-label="Current positions">
            {current.map((a) => (
              <ListItem
                key={a.id}
                disableGutters
                secondaryAction={
                  <Stack direction="row" spacing={1}>
                    {!a.isPrimary && (
                      <Button
                        size="small"
                        disabled={makePrimary.isPending}
                        onClick={() => {
                          promote(a);
                        }}
                        aria-label={`Make ${a.positionTitle} primary`}
                      >
                        Make primary
                      </Button>
                    )}
                    <Button
                      size="small"
                      color="error"
                      onClick={() => {
                        setOpen({ kind: 'end', assignment: a });
                      }}
                      aria-label={`End ${a.positionTitle}`}
                    >
                      End
                    </Button>
                  </Stack>
                }
              >
                <ListItemText
                  primary={
                    <>
                      {a.positionTitle}, {a.departmentName}
                      {a.isPrimary && <Chip size="small" label="Primary" color="primary" sx={{ ml: 1 }} />}
                    </>
                  }
                  secondary={`Since ${day(a.startsOnUtc)} · assigned by ${actorName(a.createdByName)}`}
                />
              </ListItem>
            ))}
          </List>

          {ended.length > 0 && (
            <>
              <Typography variant="subtitle2" component="h3" sx={{ mt: 2 }}>
                Past positions
              </Typography>
              <List dense aria-label="Past positions">
                {ended.map((a) => (
                  <ListItem key={a.id} disableGutters>
                    <ListItemText
                      primary={`${a.positionTitle}, ${a.departmentName}`}
                      secondary={`${day(a.startsOnUtc)} – ${a.endsOnUtc ? day(a.endsOnUtc) : ''} · ended by ${actorName(a.updatedByName)}`}
                    />
                  </ListItem>
                ))}
              </List>
            </>
          )}
        </CardContent>
      </Card>

      {open?.kind === 'deactivate' && <DeactivateDialog user={u} onClose={close} onDone={done} />}
      {open?.kind === 'reactivate' && <ReactivateDialog user={u} onClose={close} onDone={done} />}
      {open?.kind === 'assign' && <AssignDialog user={u} current={current} onClose={close} onDone={done} />}
      {open?.kind === 'end' && (
        <EndAssignmentDialog user={u} assignment={open.assignment} current={current} onClose={close} onDone={done} />
      )}

      <Snackbar
        open={outcome !== null}
        autoHideDuration={6000}
        onClose={() => {
          setOutcome(null);
        }}
        anchorOrigin={{ vertical: 'bottom', horizontal: 'center' }}
      >
        {outcome ? (
          <Alert
            severity={outcome.severity}
            variant="filled"
            onClose={() => {
              setOutcome(null);
            }}
          >
            {outcome.message}
          </Alert>
        ) : undefined}
      </Snackbar>
    </Stack>
  );
}
