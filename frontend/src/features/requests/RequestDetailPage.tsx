import { usePageTitle } from '../../layout/pageTitle';
import {
  Button,
  Card,
  CardContent,
  Chip,
  Divider,
  Link,
  List,
  ListItem,
  ListItemText,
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
import { Link as RouterLink, useLocation, useParams } from 'react-router';
import { ApiError } from '../../api/problem';
import { paths, requestEditPath } from '../../auth/accountRouting';
import { useMe } from '../../auth/useMe';
import { ErrorPanel } from '../../layout/ErrorPanel';
import { PageLoading } from '../../layout/PageLoading';
import { OutcomeSnackbar, type Outcome } from '../inventory/shared';
import { formatDateTime, formatQuantity } from '../inventory/urlState';
import { availableRequestActions } from './actions';
import { movedOn, requestMessage, useRequestCommand, type RequestCommand } from './commands';
import { DecisionDialog } from './DecisionDialogs';
import {
  actionLabels,
  priorityLabels,
  statusColors,
  statusLabels,
  useRequest,
  useRequestHistory,
  useRequestLines,
  type Request,
} from './queries';

const currency = (amount: number, code: string) =>
  new Intl.NumberFormat(undefined, { style: 'currency', currency: code }).format(amount);

/** One request: what it is, where approval stands, what it needs from stock, what you can do, and its story. */
export function RequestDetailPage() {
  const { id = '' } = useParams();
  const request = useRequest(id);
  usePageTitle(request.data?.title);

  if (request.isPending) return <PageLoading label="Loading the request" />;
  if (request.isError) {
    if (request.error instanceof ApiError && request.error.status === 404)
      return (
        <Stack spacing={2}>
          <Typography variant="h4" component="h1">
            Request not found
          </Typography>
          <Typography>It doesn't exist, or it isn't one you can see.</Typography>
          <Link component={RouterLink} to={paths.requests}>
            Back to requests
          </Link>
        </Stack>
      );
    return <ErrorPanel error={request.error} onRetry={() => void request.refetch()} />;
  }
  return <RequestView request={request.data} />;
}

function RequestView({ request }: { request: Request }) {
  const { data: me } = useMe();
  const command = useRequestCommand(request);
  const [dialog, setDialog] = useState<'approve' | 'reject' | null>(null);
  // The form hands over what its save did (P6-2), e.g. "Saved, but it couldn't be submitted: …".
  const handedOver = (useLocation().state as { outcome?: Outcome } | null)?.outcome ?? null;
  const [outcome, setOutcome] = useState<Outcome | null>(handedOver);
  const actions = availableRequestActions(request, me);

  /** Runs one command; a request that moved on closes the dialog and says so, other errors go back to the caller. */
  const run = async (change: RequestCommand, success: string) => {
    try {
      await command.mutateAsync(change);
      setDialog(null);
      setOutcome({ severity: 'success', message: success });
    } catch (error) {
      if (!movedOn(error)) throw error;
      setDialog(null);
      setOutcome({ severity: 'warning', message: requestMessage(error) });
    }
  };

  return (
    <Stack spacing={3}>
      <Link component={RouterLink} to={paths.requests}>
        ← All requests
      </Link>
      <Stack spacing={1}>
        <Typography variant="h4" component="h1">
          {request.title}
        </Typography>
        <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', rowGap: 1 }}>
          <Chip size="small" label={statusLabels[request.status]} color={statusColors[request.status]} />
          <Chip size="small" label={request.requestTypeCode} variant="outlined" />
          <Chip size="small" label={`${priorityLabels[request.priority ?? 'Normal']} priority`} variant="outlined" />
          {request.amount !== null && (
            <Chip size="small" label={currency(request.amount, request.currency)} variant="outlined" />
          )}
        </Stack>
        <Typography color="text.secondary">
          Raised by {request.createdByName ?? 'someone'} on {formatDateTime(request.createdAtUtc)}
          {request.submittedAtUtc ? ` · submitted ${formatDateTime(request.submittedAtUtc)}` : ''}
        </Typography>
      </Stack>

      <Typography sx={{ whiteSpace: 'pre-wrap' }}>{request.description}</Typography>

      {actions.length > 0 && (
        <Stack direction="row" spacing={1} aria-label="Actions">
          {actions.includes('edit') && (
            <Button variant="outlined" component={RouterLink} to={requestEditPath(request.id)}>
              Edit
            </Button>
          )}
          {actions.includes('submit') && (
            <Button
              variant="contained"
              disabled={command.isPending}
              onClick={() =>
                void run({ kind: 'submit' }, 'Submitted for approval.').catch((error: unknown) => {
                  setOutcome({ severity: 'error', message: requestMessage(error) });
                })
              }
            >
              Submit for approval
            </Button>
          )}
          {actions.includes('approve') && (
            <Button
              variant="contained"
              onClick={() => {
                setDialog('approve');
              }}
            >
              Approve
            </Button>
          )}
          {actions.includes('reject') && (
            <Button
              variant="outlined"
              color="error"
              onClick={() => {
                setDialog('reject');
              }}
            >
              Reject
            </Button>
          )}
        </Stack>
      )}

      <Steps request={request} />
      <Lines requestId={request.id} />
      <Divider />
      <Timeline requestId={request.id} />

      {dialog && (
        <DecisionDialog
          kind={dialog}
          onClose={() => {
            setDialog(null);
          }}
          onSubmit={(comment) =>
            dialog === 'approve'
              ? run(comment ? { kind: 'approve', comment } : { kind: 'approve' }, 'Approved.')
              : run({ kind: 'reject', comment }, 'Rejected.')
          }
        />
      )}
      <OutcomeSnackbar
        outcome={outcome}
        onClose={() => {
          setOutcome(null);
        }}
      />
    </Stack>
  );
}

const stepStatus: Record<Request['approvalSteps'][number]['status'], string> = {
  Waiting: 'Waiting',
  Pending: 'Waiting for a decision',
  Approved: 'Approved',
  Rejected: 'Rejected',
  Skipped: 'Skipped',
};

/** The approval route, step by step: which position decides, and who did, when, with what comment. */
function Steps({ request }: { request: Request }) {
  if (request.approvalSteps.length === 0)
    return (
      <Typography color="text.secondary">
        {request.status === 'Draft'
          ? 'The approval route is chosen when the request is submitted.'
          : 'No approval steps.'}
      </Typography>
    );

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" component="h2" gutterBottom>
          Approval
        </Typography>
        <List dense aria-label="Approval steps">
          {request.approvalSteps.map((step) => (
            <ListItem key={step.stepNumber} divider>
              <ListItemText
                primary={`${String(step.stepNumber)}. ${step.name} · ${step.approverPositionTitle ?? 'a position'} · ${stepStatus[step.status]}`}
                secondary={[
                  step.decidedByName && step.decidedAtUtc
                    ? `${step.decidedByName}, ${formatDateTime(step.decidedAtUtc)}`
                    : null,
                  step.comment ? `“${step.comment}”` : null,
                  step.note,
                ]
                  .filter(Boolean)
                  .join(' · ')}
              />
            </ListItem>
          ))}
        </List>
      </CardContent>
    </Card>
  );
}

/** A stock request's lines (ADR-008), with whether each is held yet. Other requests have none and show nothing. */
function Lines({ requestId }: { requestId: string }) {
  const lines = useRequestLines(requestId);
  if (lines.isError) return <ErrorPanel error={lines.error} onRetry={() => void lines.refetch()} />;
  if (lines.isPending || lines.data.length === 0) return null;

  return (
    <Card variant="outlined">
      <CardContent>
        <Typography variant="h6" component="h2" gutterBottom>
          Stock needed
        </Typography>
        <TableContainer>
          <Table size="small" aria-label="Lines">
            <TableHead>
              <TableRow>
                <TableCell>Line</TableCell>
                <TableCell>Product</TableCell>
                <TableCell>Warehouse</TableCell>
                <TableCell align="right">Quantity</TableCell>
                <TableCell>Held</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {lines.data.map((line) => (
                <TableRow key={line.lineNumber}>
                  <TableCell>{line.lineNumber}</TableCell>
                  <TableCell>
                    {line.sku ?? 'Unknown'} {line.productName ? `· ${line.productName}` : ''}
                    {line.productIsActive === false && ' (discontinued)'}
                  </TableCell>
                  <TableCell>
                    {line.warehouseCode ?? 'Unknown'}
                    {line.warehouseIsActive === false && ' (closed)'}
                  </TableCell>
                  <TableCell align="right">
                    {formatQuantity(line.quantity)} {line.unitCode ?? ''}
                  </TableCell>
                  <TableCell>{line.reservationId ? 'Reserved' : 'Not yet'}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        </TableContainer>
      </CardContent>
    </Card>
  );
}

/** The request's story, oldest first, with names. */
function Timeline({ requestId }: { requestId: string }) {
  const history = useRequestHistory(requestId);
  if (history.isError) return <ErrorPanel error={history.error} onRetry={() => void history.refetch()} />;
  if (history.isPending) return <PageLoading label="Loading the history" />;

  return (
    <Stack spacing={1}>
      <Typography variant="h5" component="h2">
        History
      </Typography>
      <List aria-label="History" dense>
        {history.data.map((entry, index) => (
          <ListItem key={index} divider>
            <ListItemText
              primary={[
                actionLabels[entry.action] + (entry.stepNumber ? ` (step ${String(entry.stepNumber)})` : ''),
                entry.comment ? `“${entry.comment}”` : null,
                entry.details,
              ]
                .filter(Boolean)
                .join(' · ')}
              secondary={`${entry.actorName ?? 'Someone'} · ${formatDateTime(entry.occurredAtUtc)}`}
            />
          </ListItem>
        ))}
      </List>
    </Stack>
  );
}
