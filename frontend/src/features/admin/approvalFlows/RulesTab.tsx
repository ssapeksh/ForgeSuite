import Add from '@mui/icons-material/Add';
import WarningAmber from '@mui/icons-material/WarningAmber';
import { zodResolver } from '@hookform/resolvers/zod';
import {
  Alert,
  Button,
  Chip,
  Dialog,
  DialogActions,
  DialogContent,
  DialogContentText,
  DialogTitle,
  InputAdornment,
  MenuItem,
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
import { useMemo, useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { isConcurrencyConflict, messageFor } from '../../../api/problem';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import type { Outcome } from './FlowPages';
import {
  useCreateRule,
  useFlows,
  useOrgNames,
  useRequestTypes,
  useRules,
  useSetRuleActive,
  useUpdateRule,
} from './queries';
import {
  describeConditions,
  fromRule,
  parentsOf,
  placeRuleErrors,
  priorities,
  ruleSchema,
  shadowedBy,
  toRuleBody,
  type DepartmentNode,
  type Rule,
  type RuleForm,
} from './rules';

const staleMessage = 'Another administrator changed the rules at the same time. The list shows them as they are now.';
const who = (name: string | null) => name ?? 'System';

interface FlatDepartment {
  id: number;
  name: string;
  isActive: boolean;
  depth: number;
}

const flatten = (nodes: readonly DepartmentNode[], depth = 0): FlatDepartment[] =>
  nodes.flatMap((n) => [{ id: n.id, name: n.name, isActive: n.isActive, depth }, ...flatten(n.children, depth + 1)]);

type Open = { kind: 'new' } | { kind: 'edit'; rule: Rule } | { kind: 'active'; rule: Rule } | null;

/**
 * The rules (P6-5b): which flow a request uses. Tried in evaluation order, first match wins, the default flow when none
 * matches (ADR-010). A rule an earlier one always beats is marked "Never used" (decision 6a: advisory).
 */
export function RulesTab({ onOutcome }: { onOutcome: (o: Outcome) => void }) {
  const rules = useRules();
  const flows = useFlows();
  const { departments } = useOrgNames();
  const [open, setOpen] = useState<Open>(null);

  const tree = departments.data ?? [];
  const parents = useMemo(() => parentsOf(departments.data ?? []), [departments.data]);
  const flat = useMemo(() => flatten(departments.data ?? []), [departments.data]);
  const departmentName = (id: number) => flat.find((d) => d.id === id)?.name ?? `Department ${String(id)}`;
  const flowName = (key: string) => flows.data?.find((f) => f.key === key)?.name ?? key;
  const shadowed = useMemo(() => shadowedBy(rules.data ?? [], parents), [rules.data, parents]);

  const close = () => {
    setOpen(null);
  };
  const done = (o: Outcome) => {
    setOpen(null);
    onOutcome(o);
  };

  return (
    <Stack spacing={2}>
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography color="text.secondary">
          Rules are tried from the lowest order up; the first one whose conditions all match picks the flow. Requests no
          rule matches use the default flow.
        </Typography>
        <Button
          variant="contained"
          startIcon={<Add />}
          onClick={() => {
            setOpen({ kind: 'new' });
          }}
        >
          New rule
        </Button>
      </Stack>

      {rules.isError && <ErrorPanel error={rules.error} onRetry={() => void rules.refetch()} />}
      {rules.data?.length === 0 && (
        <Typography color="text.secondary">No rules yet: every request uses the default flow.</Typography>
      )}
      {rules.data && rules.data.length > 0 && (
        <TableContainer>
          <Table aria-label="Approval rules">
            <TableHead>
              <TableRow>
                <TableCell>Order</TableCell>
                <TableCell>Name</TableCell>
                <TableCell>When</TableCell>
                <TableCell>Flow</TableCell>
                <TableCell>Status</TableCell>
                <TableCell>Last changed by</TableCell>
                <TableCell align="right">Actions</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {rules.data.map((rule) => {
                const winner = shadowed.get(rule.id);
                return (
                  <TableRow key={rule.id}>
                    <TableCell>{rule.evaluationOrder}</TableCell>
                    <TableCell>
                      {rule.name}
                      {winner && (
                        <Typography
                          variant="body2"
                          color="warning.main"
                          sx={{ display: 'flex', alignItems: 'center', gap: 0.5 }}
                        >
                          <WarningAmber fontSize="small" aria-hidden />
                          Never used: “{winner.name}” (order {winner.evaluationOrder}) matches every request this one
                          would, and comes first.
                        </Typography>
                      )}
                    </TableCell>
                    <TableCell>{describeConditions(rule, departmentName)}</TableCell>
                    <TableCell>{flowName(rule.flowKey)}</TableCell>
                    <TableCell>
                      {rule.isActive ? (
                        <Chip size="small" label="Active" color="success" />
                      ) : (
                        <Chip size="small" label="Inactive" />
                      )}
                    </TableCell>
                    <TableCell>{who(rule.updatedByName)}</TableCell>
                    <TableCell align="right">
                      {rule.isActive && (
                        <Button
                          size="small"
                          aria-label={`Edit ${rule.name}`}
                          onClick={() => {
                            setOpen({ kind: 'edit', rule });
                          }}
                        >
                          Edit
                        </Button>
                      )}
                      <Button
                        size="small"
                        color={rule.isActive ? 'error' : 'primary'}
                        aria-label={`${rule.isActive ? 'Deactivate' : 'Reactivate'} ${rule.name}`}
                        onClick={() => {
                          setOpen({ kind: 'active', rule });
                        }}
                      >
                        {rule.isActive ? 'Deactivate' : 'Reactivate'}
                      </Button>
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </TableContainer>
      )}

      {(open?.kind === 'new' || open?.kind === 'edit') && (
        <RuleDialog
          rule={open.kind === 'edit' ? open.rule : undefined}
          rules={rules.data ?? []}
          flows={(flows.data ?? []).map((f) => ({ key: f.key, name: f.name, isActive: f.isActive }))}
          departments={flat}
          hasTree={tree.length > 0}
          onClose={close}
          onDone={done}
        />
      )}
      {open?.kind === 'active' && <RuleActiveDialog rule={open.rule} onClose={close} onDone={done} />}
    </Stack>
  );
}

function RuleDialog({
  rule,
  rules,
  flows,
  departments,
  hasTree,
  onClose,
  onDone,
}: {
  rule: Rule | undefined;
  rules: Rule[];
  flows: { key: string; name: string; isActive: boolean }[];
  departments: FlatDepartment[];
  hasTree: boolean;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const create = useCreateRule();
  const update = useUpdateRule();
  const types = useRequestTypes();
  const { control, register, handleSubmit, setError, formState } = useForm<RuleForm>({
    resolver: zodResolver(ruleSchema),
    defaultValues: fromRule(rule, rules),
  });
  const currency = rules[0]?.currency ?? '';

  const save = handleSubmit(async (form) => {
    try {
      const body = toRuleBody(form);
      const saved = rule ? await update.mutateAsync({ rule, body }) : await create.mutateAsync(body);
      onDone({ severity: 'success', message: `${saved.name} was ${rule ? 'saved' : 'created'}.` });
    } catch (error) {
      if (isConcurrencyConflict(error)) {
        onDone({ severity: 'warning', message: staleMessage });
        return;
      }
      for (const { place, message } of placeRuleErrors(error)) setError(place, { message });
    }
  });

  const select = (
    name: keyof RuleForm,
    label: string,
    options: { value: string; label: string }[],
    helper?: string,
  ) => (
    <Controller
      control={control}
      name={name}
      render={({ field, fieldState }) => (
        <TextField
          select
          label={label}
          value={field.value}
          onChange={field.onChange}
          error={fieldState.error !== undefined}
          helperText={fieldState.error?.message ?? helper}
        >
          {options.map((o) => (
            <MenuItem key={o.value} value={o.value}>
              {o.label}
            </MenuItem>
          ))}
        </TextField>
      )}
    />
  );

  return (
    <Dialog open onClose={onClose} aria-labelledby="rule-dialog-title" fullWidth maxWidth="sm">
      <form noValidate onSubmit={(event) => void save(event)}>
        <DialogTitle id="rule-dialog-title">{rule ? `Edit ${rule.name}` : 'New rule'}</DialogTitle>
        <DialogContent>
          <Stack spacing={2} sx={{ pt: 1 }}>
            {formState.errors.root && <Alert severity="error">{formState.errors.root.message}</Alert>}
            <TextField
              {...register('name')}
              label="Name"
              required
              autoFocus
              error={formState.errors.name !== undefined}
              helperText={formState.errors.name?.message}
            />
            <TextField
              {...register('evaluationOrder')}
              label="Order"
              required
              type="number"
              error={formState.errors.evaluationOrder !== undefined}
              helperText={formState.errors.evaluationOrder?.message ?? 'Lower runs first; unique among active rules.'}
            />
            {select(
              'flowKey',
              'Flow',
              flows.filter((f) => f.isActive || f.key === rule?.flowKey).map((f) => ({ value: f.key, label: f.name })),
            )}
            <Typography variant="subtitle2" component="h3">
              When (leave a condition empty for "any")
            </Typography>
            {hasTree &&
              select(
                'departmentId',
                'Department',
                [
                  { value: '', label: 'Any department' },
                  ...departments
                    .filter((d) => d.isActive || d.id === rule?.departmentId)
                    .map((d) => ({ value: String(d.id), label: `${' '.repeat(d.depth * 3)}${d.name}` })),
                ],
                'Also covers every department below it.',
              )}
            {select('requestTypeCode', 'Request type', [
              { value: '', label: 'Any type' },
              ...(types.data ?? []).map((t) => ({ value: t.code, label: t.name })),
            ])}
            <Stack direction="row" spacing={2}>
              <TextField
                {...register('minAmount')}
                label="Amount from"
                fullWidth
                slotProps={{ input: { endAdornment: <InputAdornment position="end">{currency}</InputAdornment> } }}
                error={formState.errors.minAmount !== undefined}
                helperText={formState.errors.minAmount?.message ?? 'Included.'}
              />
              <TextField
                {...register('maxAmount')}
                label="Amount under"
                fullWidth
                slotProps={{ input: { endAdornment: <InputAdornment position="end">{currency}</InputAdornment> } }}
                error={formState.errors.maxAmount !== undefined}
                helperText={formState.errors.maxAmount?.message ?? 'Not included, so bands can meet.'}
              />
            </Stack>
            {select('priority', 'Priority', [
              { value: '', label: 'Any priority' },
              ...priorities.map((p) => ({ value: p, label: p })),
            ])}
          </Stack>
        </DialogContent>
        <DialogActions>
          <Button onClick={onClose}>Cancel</Button>
          <Button type="submit" variant="contained" loading={formState.isSubmitting}>
            {rule ? 'Save' : 'Create'}
          </Button>
        </DialogActions>
      </form>
    </Dialog>
  );
}

function RuleActiveDialog({
  rule,
  onClose,
  onDone,
}: {
  rule: Rule;
  onClose: () => void;
  onDone: (o: Outcome) => void;
}) {
  const command = useSetRuleActive();
  const activate = !rule.isActive;

  const submit = async () => {
    try {
      await command.mutateAsync({ rule, active: activate });
      onDone({ severity: 'success', message: `${rule.name} was ${activate ? 'reactivated' : 'deactivated'}.` });
    } catch (error) {
      if (isConcurrencyConflict(error)) onDone({ severity: 'warning', message: staleMessage });
    }
  };

  return (
    <Dialog open onClose={onClose} aria-labelledby="rule-active-title" fullWidth maxWidth="xs">
      <DialogTitle id="rule-active-title">
        {activate ? 'Reactivate' : 'Deactivate'} {rule.name}?
      </DialogTitle>
      <DialogContent>
        <DialogContentText>
          {activate
            ? 'Its flow and department have to be active, and no other active rule may have its order.'
            : 'Requests it would have matched go to the next matching rule, or the default flow. Requests already submitted keep their route.'}
        </DialogContentText>
        {command.isError && !isConcurrencyConflict(command.error) && (
          <Alert severity="error" sx={{ mt: 2 }}>
            {messageFor(command.error)}
          </Alert>
        )}
      </DialogContent>
      <DialogActions>
        <Button onClick={onClose}>Cancel</Button>
        <Button
          variant="contained"
          color={activate ? 'primary' : 'error'}
          loading={command.isPending}
          onClick={() => void submit()}
        >
          {activate ? 'Reactivate' : 'Deactivate'}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
