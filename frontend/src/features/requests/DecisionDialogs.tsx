import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogTitle,
  Link,
  Stack,
  Table,
  TableBody,
  TableCell,
  TableContainer,
  TableHead,
  TableRow,
  TextField,
  Typography,
} from '@mui/material';
import { useState } from 'react';
import { Link as RouterLink } from 'react-router';
import { incidentPath } from '../../auth/accountRouting';
import { formatQuantity } from '../inventory/urlState';
import { requestMessage, stockRefusalOf, type StockRefusal } from './commands';

/** The longest decision comment the API takes (RequestHistoryEntry.MaxTextLength). */
const commentMax = 1000;

/**
 * Approve or reject (P6-1). <paramref name="onSubmit"/> throws on failure; a request that moved on is handled by the
 * page (it closes this dialog). A stock shortage keeps the dialog open with what's missing and the incident it became
 * (decision 5a): the approver can read it, follow the link, and close.
 */
export function DecisionDialog({
  kind,
  onSubmit,
  onClose,
}: {
  kind: 'approve' | 'reject';
  onSubmit: (comment: string) => Promise<void>;
  onClose: () => void;
}) {
  const [comment, setComment] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [refusal, setRefusal] = useState<StockRefusal | null>(null);
  const [busy, setBusy] = useState(false);
  const approve = kind === 'approve';
  const titleId = `${kind}-title`;
  const trimmed = comment.trim();
  const canSubmit = !busy && refusal === null && (approve || trimmed.length > 0) && trimmed.length <= commentMax;

  const submit = async (event: { preventDefault: () => void }) => {
    event.preventDefault();
    setBusy(true);
    setError(null);
    try {
      await onSubmit(trimmed);
    } catch (failure) {
      const stock = stockRefusalOf(failure);
      if (stock) setRefusal(stock);
      else setError(requestMessage(failure));
    } finally {
      setBusy(false);
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby={titleId} fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id={titleId}>{approve ? 'Approve the request' : 'Reject the request'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {refusal ? (
              <StockRefusalPanel refusal={refusal} />
            ) : (
              <TextField
                label={approve ? 'Comment (optional)' : 'Why are you rejecting it?'}
                required={!approve}
                multiline
                minRows={3}
                value={comment}
                onChange={(event) => {
                  setComment(event.target.value);
                }}
                error={trimmed.length > commentMax}
                helperText={
                  trimmed.length > commentMax
                    ? `At most ${String(commentMax)} characters.`
                    : 'Kept in the request’s history; the requester sees it.'
                }
                autoFocus
              />
            )}
            {error && <Alert severity="error">{error}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>{refusal ? 'Close' : 'Cancel'}</Button>
          {!refusal && (
            <Button type="submit" variant="contained" color={approve ? 'primary' : 'error'} disabled={!canSubmit}>
              {approve ? 'Approve' : 'Reject'}
            </Button>
          )}
        </DialogActions>
      </form>
    </Dialog>
  );
}

/** What's missing, line by line, and where it was reported (ADR-008). Nothing was held; the request is still pending. */
function StockRefusalPanel({ refusal }: { refusal: StockRefusal }) {
  return (
    <Stack spacing={2}>
      <Alert severity="warning">
        Not enough stock to approve this request. Nothing was reserved, and it stays pending: approve again once the
        stock has arrived.
      </Alert>
      <TableContainer>
        <Table size="small" aria-label="Short lines">
          <TableHead>
            <TableRow>
              <TableCell>Line</TableCell>
              <TableCell>Product</TableCell>
              <TableCell>Warehouse</TableCell>
              <TableCell align="right">Requested</TableCell>
              <TableCell align="right">Available</TableCell>
            </TableRow>
          </TableHead>
          <TableBody>
            {refusal.shortages.map((s) => (
              <TableRow key={s.lineNumber}>
                <TableCell>{s.lineNumber}</TableCell>
                <TableCell>{s.sku ?? 'Unknown product'}</TableCell>
                <TableCell>{s.warehouseCode ?? 'Unknown warehouse'}</TableCell>
                <TableCell align="right">{formatQuantity(s.requested)}</TableCell>
                <TableCell align="right">
                  {s.reason === 'unavailable' ? "Can't be reserved" : formatQuantity(s.available)}
                </TableCell>
              </TableRow>
            ))}
          </TableBody>
        </Table>
      </TableContainer>
      {refusal.incident ? (
        <Typography>
          {refusal.incident.created ? 'Reported to support as ' : 'Added to the open incident '}
          <Link component={RouterLink} to={incidentPath(refusal.incident.id)}>
            {refusal.incident.number}
          </Link>
          .
        </Typography>
      ) : (
        <Typography color="text.secondary">
          The shortage couldn't be reported to support just now; it will be reported when you try again.
        </Typography>
      )}
    </Stack>
  );
}
