import { Alert, Box, Button, Card, CardContent, Chip, Snackbar, Stack, Typography } from '@mui/material';
import { SimpleTreeView } from '@mui/x-tree-view/SimpleTreeView';
import { TreeItem } from '@mui/x-tree-view/TreeItem';
import { useMemo, useState } from 'react';
import { useSearchParams } from 'react-router';
import { ErrorPanel } from '../../../layout/ErrorPanel';
import { PageLoading } from '../../../layout/PageLoading';
import { DepartmentPanel } from './DepartmentPanel';
import { DepartmentDialog, type Outcome } from './Dialogs';
import { flatten } from './logic';
import { useDepartmentTree, type DepartmentNode } from './queries';
import { AddIcon } from '../../../layout/icons';

function Branch({ node }: { node: DepartmentNode }) {
  return (
    <TreeItem
      itemId={String(node.id)}
      label={
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', py: 0.25 }}>
          <Typography component="span" color={node.isActive ? 'text.primary' : 'text.disabled'}>
            {node.name}
          </Typography>
          {!node.isActive && <Chip label="Inactive" size="small" variant="outlined" />}
        </Stack>
      }
    >
      {node.children.map((child) => (
        <Branch key={child.id} node={child} />
      ))}
    </TreeItem>
  );
}

/**
 * Admin › Organisation (P6-4b): the department tree on the left (an ARIA tree: arrow keys move, Enter selects), the
 * selected department on the right with its positions. The selection lives in the URL (?department=12), so a reload
 * or a shared link opens the same department. Inactive departments stay in the tree, greyed, so they can be reactivated.
 */
export function OrganisationPage() {
  const tree = useDepartmentTree();
  const [searchParams, setSearchParams] = useSearchParams();
  const selected = Number(searchParams.get('department')) || null;
  const [creating, setCreating] = useState(false);
  const [outcome, setOutcome] = useState<Outcome | null>(null);
  // Controlled expansion: everything open except what the admin collapsed, so a department created later opens too.
  const [collapsed, setCollapsed] = useState<ReadonlySet<string>>(new Set());
  const flat = useMemo(() => flatten(tree.data ?? []), [tree.data]);
  const allIds = useMemo(() => flat.map((d) => String(d.id)), [flat]);
  const select = (id: number | null) => {
    setSearchParams(id === null ? {} : { department: String(id) });
  };

  if (tree.isPending) return <PageLoading label="Loading the organisation" />;
  if (tree.isError) return <ErrorPanel error={tree.error} onRetry={() => void tree.refetch()} />;
  const exists = selected !== null && flat.some((d) => d.id === selected);

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Organisation
      </Typography>

      <Box sx={{ display: 'grid', gap: 2, gridTemplateColumns: { xs: '1fr', md: 'minmax(260px, 1fr) 2fr' } }}>
        <Card component="section" aria-labelledby="departments-heading" variant="outlined">
          <CardContent>
            <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', mb: 1 }}>
              <Typography id="departments-heading" variant="h6" component="h2">
                Departments
              </Typography>
              <Button
                size="small"
                startIcon={<AddIcon />}
                onClick={() => {
                  setCreating(true);
                }}
              >
                New department
              </Button>
            </Stack>
            {flat.length === 0 ? (
              <Typography color="text.secondary">No departments yet. Create the first one.</Typography>
            ) : (
              <SimpleTreeView
                aria-label="Departments"
                selectedItems={exists ? String(selected) : null}
                onSelectedItemsChange={(_, itemId) => {
                  select(itemId === null ? null : Number(itemId));
                }}
                expandedItems={allIds.filter((itemId) => !collapsed.has(itemId))}
                onExpandedItemsChange={(_, open) => {
                  setCollapsed(new Set(allIds.filter((itemId) => !open.includes(itemId))));
                }}
                expansionTrigger="iconContainer"
              >
                {tree.data.map((node) => (
                  <Branch key={node.id} node={node} />
                ))}
              </SimpleTreeView>
            )}
          </CardContent>
        </Card>

        {exists ? (
          <DepartmentPanel id={selected} flat={flat} onSelect={select} onOutcome={setOutcome} />
        ) : (
          <Card variant="outlined">
            <CardContent>
              <Typography color="text.secondary">
                {selected === null
                  ? 'Choose a department to see its details and positions.'
                  : "That department doesn't exist."}
              </Typography>
            </CardContent>
          </Card>
        )}
      </Box>

      {creating && (
        <DepartmentDialog
          flat={flat}
          parentId={null}
          onClose={() => {
            setCreating(false);
          }}
          onDone={(result, created) => {
            setCreating(false);
            setOutcome(result);
            if (created) select(created.id);
          }}
        />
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
