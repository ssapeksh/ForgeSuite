import type { Schemas } from '../../../api/client';
import { useOrgNames } from './queries';

type DepartmentNode = Schemas['DepartmentNodeDto'];

function departmentNames(nodes: readonly DepartmentNode[], names = new Map<number, string>()): Map<number, string> {
  for (const n of nodes) {
    names.set(n.id, n.name);
    departmentNames(n.children, names);
  }
  return names;
}

export interface PositionChoice {
  id: number;
  label: string;
  isActive: boolean;
}

/** "Head of Finance (Finance)" for every position, active or not (history shows positions that have since gone). */
export function usePositionChoices(): PositionChoice[] {
  const { positions, departments } = useOrgNames();
  const names = departmentNames(departments.data ?? []);
  return (positions.data ?? []).map((p) => ({
    id: p.id,
    label: `${p.title} (${names.get(p.departmentId) ?? 'unknown department'})`,
    isActive: p.isActive,
  }));
}

/** A step's fixed position in words; "Position 12" until the names have loaded (or if it no longer exists). */
export function usePositionName(): (id: number) => string {
  const choices = usePositionChoices();
  const byId = new Map(choices.map((c) => [c.id, c.label]));
  return (id) => byId.get(id) ?? `Position ${String(id)}`;
}
