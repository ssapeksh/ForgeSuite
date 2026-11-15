import { isConcurrencyConflict } from '../../../api/problem';
import type { Assignment, DepartmentNode, Position } from './queries';

export interface FlatDepartment {
  id: number;
  code: string;
  name: string;
  isActive: boolean;
  parentId: number | null;
  depth: number;
}

/** The tree as a list in display order (parents before children), with each department's parent and depth. */
export function flatten(nodes: readonly DepartmentNode[], parentId: number | null = null, depth = 0): FlatDepartment[] {
  return nodes.flatMap((n) => [
    { id: n.id, code: n.code, name: n.name, isActive: n.isActive, parentId, depth },
    ...flatten(n.children, n.id, depth + 1),
  ]);
}

/** A department and everything below it. */
export function subtreeIds(flat: readonly FlatDepartment[], id: number): Set<number> {
  const ids = new Set([id]);
  // Display order puts children after their parent, so one pass finds every descendant.
  for (const d of flat) if (d.parentId !== null && ids.has(d.parentId)) ids.add(d.id);
  return ids;
}

/**
 * Where a department may move (decision 10a): any active department except itself and its own sub-departments, which
 * would make a loop (the API refuses those too: department.cycle). Null in the picker means "top level".
 */
export function moveTargets(flat: readonly FlatDepartment[], id: number): FlatDepartment[] {
  const blocked = subtreeIds(flat, id);
  return flat.filter((d) => d.isActive && !blocked.has(d.id));
}

/** "Finance › Accounts payable": the path from the top to this department. */
export function pathTo(flat: readonly FlatDepartment[], id: number): string {
  const byId = new Map(flat.map((d) => [d.id, d]));
  const names: string[] = [];
  for (let d = byId.get(id); d; d = d.parentId === null ? undefined : byId.get(d.parentId)) names.unshift(d.name);
  return names.join(' › ');
}

/**
 * Who a position may report to: an active position other than itself and the ones that (directly or not) report to
 * it, which would close a loop (the API refuses those too: position.cycle).
 */
export function reportsToChoices(positions: readonly Position[], id: number | null): Position[] {
  if (id === null) return positions.filter((p) => p.isActive);
  const below = new Set([id]);
  for (let grew = true; grew;) {
    grew = false;
    for (const p of positions)
      if (p.reportsToPositionId !== null && below.has(p.reportsToPositionId) && !below.has(p.id)) {
        below.add(p.id);
        grew = true;
      }
  }
  return positions.filter((p) => p.isActive && !below.has(p.id));
}

/** Who holds each position, by name (active assignments only). */
export function holdersByPosition(assignments: readonly Assignment[]): Map<number, Assignment[]> {
  const byPosition = new Map<number, Assignment[]>();
  for (const a of assignments)
    if (a.endsOnUtc === null) byPosition.set(a.positionId, [...(byPosition.get(a.positionId) ?? []), a]);
  return byPosition;
}

/** Someone else changed it first (412): the dialog closes and the page shows it as it is now. */
export const lostARace = (error: unknown): boolean => isConcurrencyConflict(error);

export const staleMessage = 'Another administrator changed this at the same time. The page shows it as it is now.';
