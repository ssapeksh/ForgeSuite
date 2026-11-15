import {
  Alert,
  Button,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  MenuItem,
  Stack,
  TextField,
} from '@mui/material';
import { useState, type ReactNode } from 'react';
import { messageFor } from '../../../api/problem';
import { lostARace, moveTargets, reportsToChoices, staleMessage, type FlatDepartment } from './logic';
import {
  useCreateDepartment,
  useCreatePosition,
  useSetDepartmentActive,
  useSetPositionActive,
  useUpdateDepartment,
  useUpdatePosition,
  type Department,
  type Position,
} from './queries';

/** What a dialog reports back to the page, shown as a snackbar. */
export interface Outcome {
  severity: 'success' | 'warning';
  message: string;
}

/** Success and lost races close the dialog with a message; anything else stays in the dialog, where it can be fixed. */
async function settle<T>(
  run: () => Promise<T>,
  success: (result: T) => string,
  onDone: (o: Outcome, result?: T) => void,
) {
  try {
    const result = await run();
    onDone({ severity: 'success', message: success(result) }, result);
  } catch (error) {
    if (lostARace(error)) onDone({ severity: 'warning', message: staleMessage });
  }
}

function Shell({
  id,
  title,
  onClose,
  onSubmit,
  submitLabel,
  pending,
  error,
  danger = false,
  children,
}: {
  id: string;
  title: string;
  onClose: () => void;
  onSubmit: () => void;
  submitLabel: string;
  pending: boolean;
  error: unknown;
  danger?: boolean;
  children: ReactNode;
}) {
  return (
    <Dialog open onClose={onClose} aria-labelledby={id} fullWidth maxWidth="sm">
      <form
        noValidate
        onSubmit={(event) => {
          event.preventDefault();
          onSubmit();
        }}
      >
        <DialogTitle id={id}>{title}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {children}
            {error !== null && !lostARace(error) && <Alert severity="error">{messageFor(error)}</Alert>}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" color={danger ? 'error' : 'primary'} loading={pending}>
            {submitLabel}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

const codePattern = /^[A-Za-z0-9-]{2,32}$/;
const nameProblem = (value: string, what: string) =>
  value.trim().length < 2
    ? `Give the ${what} at least 2 characters.`
    : value.length > 200
      ? 'Keep it to 200 characters.'
      : null;

/** New department (under `parentId`, or at the top), or rename / move an existing one (with its version: If-Match). */
export function DepartmentDialog({
  flat,
  department,
  parentId,
  onClose,
  onDone,
}: {
  flat: FlatDepartment[];
  department?: Department;
  parentId?: number | null;
  onClose: () => void;
  onDone: (o: Outcome, created?: Department) => void;
}) {
  const create = useCreateDepartment();
  const update = useUpdateDepartment();
  const editing = department !== undefined;
  const [code, setCode] = useState('');
  const [name, setName] = useState(department?.name ?? '');
  const [parent, setParent] = useState<number | ''>(
    department ? (department.parentDepartmentId ?? '') : (parentId ?? ''),
  );
  const [checked, setChecked] = useState(false);
  const targets = editing ? moveTargets(flat, department.id) : flat.filter((d) => d.isActive);

  const codeProblem = !editing && !codePattern.test(code) ? 'Use 2–32 letters, digits or hyphens.' : null;
  const problem = nameProblem(name, 'name');
  const command = editing ? update : create;

  const submit = () => {
    setChecked(true);
    if (codeProblem ?? problem) return;
    const parentDepartmentId = parent === '' ? null : parent;
    if (department)
      void settle(
        () => update.mutateAsync({ department, body: { name: name.trim(), parentDepartmentId } }),
        (d) => `${d.name} was saved.`,
        onDone,
      );
    else
      void settle(
        () => create.mutateAsync({ code: code.trim(), name: name.trim(), parentDepartmentId }),
        (d) => `${d.name} was created.`,
        onDone,
      );
  };

  return (
    <Shell
      id="department-dialog-title"
      title={editing ? `Edit ${department.name}` : 'New department'}
      onClose={onClose}
      onSubmit={submit}
      submitLabel={editing ? 'Save' : 'Create'}
      pending={command.isPending}
      error={command.error}
    >
      {!editing && (
        <TextField
          label="Code"
          required
          autoFocus
          value={code}
          onChange={(event) => {
            setCode(event.target.value);
          }}
          error={checked && codeProblem !== null}
          helperText={checked && codeProblem ? codeProblem : 'Kept in capitals; it can’t change later.'}
        />
      )}
      <TextField
        label="Name"
        required
        autoFocus={editing}
        value={name}
        onChange={(event) => {
          setName(event.target.value);
        }}
        error={checked && problem !== null}
        helperText={checked ? problem : undefined}
      />
      <TextField
        select
        label="Parent department"
        value={parent}
        onChange={(event) => {
          setParent(event.target.value === '' ? '' : Number(event.target.value));
        }}
        helperText={editing ? 'Its own sub-departments aren’t offered: that would make a loop.' : undefined}
      >
        <MenuItem value="">None (top level)</MenuItem>
        {targets.map((d) => (
          <MenuItem key={d.id} value={d.id}>
            {' '.repeat(d.depth * 3)}
            {d.name}
          </MenuItem>
        ))}
      </TextField>
    </Shell>
  );
}

/** New position in a department, or edit one (title, rank, department, reports to) with its version (If-Match). */
export function PositionDialog({
  flat,
  positions,
  position,
  departmentId,
  onClose,
  onDone,
}: {
  flat: FlatDepartment[];
  positions: Position[];
  position?: Position;
  departmentId: number;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const create = useCreatePosition();
  const update = useUpdatePosition();
  const editing = position !== undefined;
  const [title, setTitle] = useState(position?.title ?? '');
  const [rank, setRank] = useState(String(position?.rank ?? 1));
  const [department, setDepartment] = useState(position?.departmentId ?? departmentId);
  const [reportsTo, setReportsTo] = useState<number | ''>(position?.reportsToPositionId ?? '');
  const [checked, setChecked] = useState(false);
  const names = new Map(flat.map((d) => [d.id, d.name]));
  const choices = reportsToChoices(positions, position?.id ?? null);

  const problem = nameProblem(title, 'title');
  const rankNumber = Number(rank);
  const rankProblem =
    !Number.isInteger(rankNumber) || rankNumber < 0 || rankNumber > 1000 ? 'A whole number from 0 to 1000.' : null;
  const command = editing ? update : create;

  const submit = () => {
    setChecked(true);
    if (problem ?? rankProblem) return;
    const body = {
      departmentId: department,
      title: title.trim(),
      rank: rankNumber,
      reportsToPositionId: reportsTo === '' ? null : reportsTo,
    };
    if (position)
      void settle(
        () => update.mutateAsync({ position, body }),
        (p) => `${p.title} was saved.`,
        onDone,
      );
    else
      void settle(
        () => create.mutateAsync(body),
        (p) => `${p.title} was created.`,
        onDone,
      );
  };

  return (
    <Shell
      id="position-dialog-title"
      title={editing ? `Edit ${position.title}` : 'New position'}
      onClose={onClose}
      onSubmit={submit}
      submitLabel={editing ? 'Save' : 'Create'}
      pending={command.isPending}
      error={command.error}
    >
      <TextField
        label="Title"
        required
        autoFocus
        value={title}
        onChange={(event) => {
          setTitle(event.target.value);
        }}
        error={checked && problem !== null}
        helperText={checked ? problem : undefined}
      />
      <TextField
        label="Rank"
        required
        type="number"
        value={rank}
        onChange={(event) => {
          setRank(event.target.value);
        }}
        error={checked && rankProblem !== null}
        helperText={
          checked && rankProblem
            ? rankProblem
            : 'Seniority: higher is more senior. Approval rules can ask for a minimum.'
        }
      />
      <TextField
        select
        label="Department"
        value={department}
        onChange={(event) => {
          setDepartment(Number(event.target.value));
        }}
      >
        {flat
          .filter((d) => d.isActive || d.id === department)
          .map((d) => (
            <MenuItem key={d.id} value={d.id}>
              {' '.repeat(d.depth * 3)}
              {d.name}
            </MenuItem>
          ))}
      </TextField>
      <TextField
        select
        label="Reports to"
        value={reportsTo}
        onChange={(event) => {
          setReportsTo(event.target.value === '' ? '' : Number(event.target.value));
        }}
        helperText="Positions that report to this one aren’t offered: that would make a loop."
      >
        <MenuItem value="">Nobody (top of the chain)</MenuItem>
        {choices.map((p) => (
          <MenuItem key={p.id} value={p.id}>
            {p.title}, {names.get(p.departmentId) ?? 'unknown department'}
          </MenuItem>
        ))}
      </TextField>
    </Shell>
  );
}

/** Deactivate or reactivate a department or a position, saying what the API requires first. */
export function ActiveDialog({
  target,
  onClose,
  onDone,
}: {
  target: { kind: 'department'; item: Department } | { kind: 'position'; item: Position };
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const department = useSetDepartmentActive();
  const position = useSetPositionActive();
  const activate = !target.item.isActive;
  const name = target.kind === 'department' ? target.item.name : target.item.title;
  const command = target.kind === 'department' ? department : position;
  const verb = activate ? 'reactivated' : 'deactivated';

  const submit = () => {
    const run = (): Promise<unknown> =>
      target.kind === 'department'
        ? department.mutateAsync({ department: target.item, active: activate })
        : position.mutateAsync({ position: target.item, active: activate });
    void settle(run, () => `${name} was ${verb}.`, onDone);
  };

  const explain =
    target.kind === 'department'
      ? activate
        ? 'Its parent department has to be active.'
        : 'Only a department with no active sub-departments and no active positions can be deactivated.'
      : activate
        ? 'Its department, and the position it reports to, have to be active.'
        : 'Only a position nobody holds and nobody reports to can be deactivated.';

  return (
    <Shell
      id="active-dialog-title"
      title={`${activate ? 'Reactivate' : 'Deactivate'} ${name}?`}
      onClose={onClose}
      onSubmit={submit}
      submitLabel={activate ? 'Reactivate' : 'Deactivate'}
      pending={command.isPending}
      error={command.error}
      danger={!activate}
    >
      <DialogContentText>{explain}</DialogContentText>
    </Shell>
  );
}
