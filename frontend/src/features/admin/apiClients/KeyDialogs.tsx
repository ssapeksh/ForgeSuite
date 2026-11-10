import { zodResolver } from '@hookform/resolvers/zod';
import ContentCopy from '@mui/icons-material/ContentCopy';
import {
  Alert,
  Button,
  Checkbox,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  FormControlLabel,
  Stack,
  TextField,
} from '@mui/material';
import { useState, type ReactNode } from 'react';
import { useForm } from 'react-hook-form';
import { clientMessage, fieldFor, isStale } from './errors';
import { useIssueKey, useRevokeKey, useRotateKey, type ApiClient, type ApiKey, type IssuedKey } from './queries';
import {
  issueKeySchema,
  orNull,
  revokeKeySchema,
  rotateKeySchema,
  type IssueKeyForm,
  type RevokeKeyForm,
  type RotateKeyForm,
} from './schemas';

/** What a key dialog reports to the page when it closes. */
export interface KeyOutcome {
  severity: 'success' | 'warning';
  message: string;
}

const staleOutcome: KeyOutcome = {
  severity: 'warning',
  message: 'Someone else changed this key first. The list has been refreshed.',
};

/**
 * The only time a key's plaintext is on screen (ADR-006, P4-4 decision 2a). It is read-only, can be copied, and the
 * dialog can't be dismissed (no Escape, no click outside) until the admin confirms they stored it. The plaintext lives
 * in the issuing dialog's state only: once that closes, it is gone from the page, the caches and the URL.
 */
function ShownOnce({ issued, onClose }: { issued: IssuedKey; onClose: () => void }) {
  const [stored, setStored] = useState(false);
  const [copied, setCopied] = useState<'yes' | 'failed' | null>(null);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(issued.apiKey);
      setCopied('yes');
    } catch {
      setCopied('failed'); // e.g. no clipboard permission: the field is still there to select by hand
    }
  };

  return (
    <>
      <DialogTitle id="key-title">Your new API key</DialogTitle>
      <DialogContent>
        <Stack spacing={2} sx={{ pt: 1 }}>
          <Alert severity="warning">{issued.warning}</Alert>
          <TextField
            label="API key"
            value={issued.apiKey}
            fullWidth
            multiline
            slotProps={{
              htmlInput: { readOnly: true, spellCheck: false, style: { fontFamily: 'monospace' } },
            }}
            onFocus={(event) => {
              event.target.select();
            }}
          />
          <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
            <Button variant="outlined" startIcon={<ContentCopy />} onClick={() => void copy()}>
              Copy
            </Button>
            {copied === 'yes' && <span role="status">Copied to the clipboard.</span>}
            {copied === 'failed' && <span role="status">Couldn&apos;t copy: select the key and copy it by hand.</span>}
          </Stack>
          <DialogContentText>
            Send it to the client in the <code>X-Api-Key</code> header. It is shown as {issued.key.display} from now on.
          </DialogContentText>
          <FormControlLabel
            control={
              <Checkbox
                checked={stored}
                onChange={(event) => {
                  setStored(event.target.checked);
                }}
              />
            }
            label="I have stored this key somewhere safe"
          />
        </Stack>
      </DialogContent>
      <DialogActions>
        <Button variant="contained" disabled={!stored} onClick={onClose}>
          Close
        </Button>
      </DialogActions>
    </>
  );
}

/** A dialog that, once its key exists, can only be closed through ShownOnce's button. */
function KeyDialogFrame({ locked, onClose, children }: { locked: boolean; onClose: () => void; children: ReactNode }) {
  return (
    <Dialog
      open
      // Escape and a click outside both arrive here (with a reason); while the key is on screen, neither closes it.
      onClose={() => {
        if (!locked) onClose();
      }}
      aria-labelledby="key-title"
      fullWidth
      maxWidth="sm"
    >
      {children}
    </Dialog>
  );
}

/** Issue a key (default lifetime 365 days, at most 730), then show it once. */
export function IssueKeyDialog({ client, onClose }: { client: ApiClient; onClose: (outcome?: KeyOutcome) => void }) {
  const issue = useIssueKey();
  const [issued, setIssued] = useState<IssuedKey | null>(null);
  const { register, handleSubmit, setError, formState } = useForm<IssueKeyForm>({
    resolver: zodResolver(issueKeySchema),
    defaultValues: { expiresOn: '' },
  });

  const submit = handleSubmit(async ({ expiresOn }) => {
    try {
      const result = await issue.mutateAsync({
        clientId: client.id,
        expiresAtUtc: expiresOn ? `${expiresOn}T23:59:59Z` : null,
      });
      setIssued(result);
      issue.reset(); // the plaintext now lives here only (see useIssueKey)
    } catch (error) {
      if (fieldFor(error) === 'expiresOn') setError('expiresOn', { message: clientMessage(error) });
      else setError('root', { message: clientMessage(error) });
    }
  });

  if (issued)
    return (
      <KeyDialogFrame
        locked
        onClose={() => {
          onClose();
        }}
      >
        <ShownOnce
          issued={issued}
          onClose={() => {
            onClose({ severity: 'success', message: `Key ${issued.key.display} issued for ${client.name}.` });
          }}
        />
      </KeyDialogFrame>
    );

  return (
    <KeyDialogFrame
      locked={false}
      onClose={() => {
        onClose();
      }}
    >
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="key-title">Issue a key for {client.name}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <TextField
              {...register('expiresOn')}
              type="date"
              label="Expires on (optional)"
              slotProps={{ inputLabel: { shrink: true } }}
              error={formState.errors.expiresOn !== undefined}
              helperText={formState.errors.expiresOn?.message ?? 'Empty: in 365 days. At most 730 days ahead.'}
            />
            {formState.errors.root && <Alert severity="error">{formState.errors.root.message}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button
            onClick={() => {
              onClose();
            }}
          >
            Cancel
          </Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>
            Issue key
          </Button>
        </DialogActions>
      </form>
    </KeyDialogFrame>
  );
}

/** Rotate: a new key, while the old one keeps working for the grace period. Then show the new key once. */
export function RotateKeyDialog({
  client,
  apiKey,
  onClose,
}: {
  client: ApiClient;
  apiKey: ApiKey;
  onClose: (outcome?: KeyOutcome) => void;
}) {
  const rotate = useRotateKey();
  const [issued, setIssued] = useState<IssuedKey | null>(null);
  const { register, handleSubmit, setError, formState } = useForm<RotateKeyForm>({
    resolver: zodResolver(rotateKeySchema),
    defaultValues: { graceHours: '24' },
  });

  const submit = handleSubmit(async ({ graceHours }) => {
    try {
      const result = await rotate.mutateAsync({
        clientId: client.id,
        keyId: apiKey.keyId,
        graceHours: Number(graceHours),
      });
      setIssued(result);
      rotate.reset();
    } catch (error) {
      if (isStale(error)) onClose(staleOutcome);
      else if (fieldFor(error) === 'graceHours') setError('graceHours', { message: clientMessage(error) });
      else setError('root', { message: clientMessage(error) });
    }
  });

  if (issued)
    return (
      <KeyDialogFrame
        locked
        onClose={() => {
          onClose();
        }}
      >
        <ShownOnce
          issued={issued}
          onClose={() => {
            onClose({
              severity: 'success',
              message: `${apiKey.display} rotated: the new key is ${issued.key.display}.`,
            });
          }}
        />
      </KeyDialogFrame>
    );

  return (
    <KeyDialogFrame
      locked={false}
      onClose={() => {
        onClose();
      }}
    >
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="key-title">Rotate {apiKey.display}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <DialogContentText>
              A new key is issued now. The old one keeps working for the grace period, so the client can switch without
              an outage, then stops.
            </DialogContentText>
            <TextField
              {...register('graceHours')}
              label="Grace period (hours)"
              inputMode="numeric"
              error={formState.errors.graceHours !== undefined}
              helperText={formState.errors.graceHours?.message ?? '1 to 168 (7 days).'}
            />
            {formState.errors.root && <Alert severity="error">{formState.errors.root.message}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button
            onClick={() => {
              onClose();
            }}
          >
            Cancel
          </Button>
          <Button type="submit" variant="contained" disabled={formState.isSubmitting}>
            Rotate
          </Button>
        </DialogActions>
      </form>
    </KeyDialogFrame>
  );
}

/** Revoke: the key stops at once, for good (decision 5a). */
export function RevokeKeyDialog({
  client,
  apiKey,
  onClose,
}: {
  client: ApiClient;
  apiKey: ApiKey;
  onClose: (outcome?: KeyOutcome) => void;
}) {
  const revoke = useRevokeKey();
  const { register, handleSubmit, setError, formState } = useForm<RevokeKeyForm>({
    resolver: zodResolver(revokeKeySchema),
    defaultValues: { reason: '' },
  });

  const submit = handleSubmit(async ({ reason }) => {
    try {
      await revoke.mutateAsync({ clientId: client.id, keyId: apiKey.keyId, reason: orNull(reason) });
      onClose({ severity: 'success', message: `${apiKey.display} was revoked.` });
    } catch (error) {
      if (isStale(error)) onClose(staleOutcome);
      else if (fieldFor(error) === 'reason') setError('reason', { message: clientMessage(error) });
      else setError('root', { message: clientMessage(error) });
    }
  });

  return (
    <Dialog
      open
      onClose={() => {
        onClose();
      }}
      aria-labelledby="revoke-title"
      fullWidth
      maxWidth="sm"
    >
      <form noValidate onSubmit={(event) => void submit(event)}>
        <DialogTitle id="revoke-title">Revoke {apiKey.display}?</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            <Alert severity="warning">
              The key stops working at once, for {client.name} and anyone else who has it. This can&apos;t be undone.
            </Alert>
            <TextField
              {...register('reason')}
              label="Reason (optional)"
              placeholder="e.g. Leaked in a build log"
              error={formState.errors.reason !== undefined}
              helperText={formState.errors.reason?.message ?? 'Kept with the key and in the audit trail.'}
            />
            {formState.errors.root && <Alert severity="error">{formState.errors.root.message}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button
            onClick={() => {
              onClose();
            }}
          >
            Cancel
          </Button>
          <Button type="submit" color="error" variant="contained" disabled={formState.isSubmitting}>
            Revoke
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}
