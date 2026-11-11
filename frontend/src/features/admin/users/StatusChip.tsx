import { Chip } from '@mui/material';
import type { Schemas } from '../../../api/client';

const look: Record<Schemas['UserStatus'], { label: string; color: 'success' | 'warning' | 'error' | 'default' }> = {
  Active: { label: 'Active', color: 'success' },
  Pending: { label: 'Pending', color: 'warning' },
  Rejected: { label: 'Rejected', color: 'error' },
  Deactivated: { label: 'Deactivated', color: 'default' },
};

/** An account's status (ADR-012), the same on the list and on the user's page. */
export function StatusChip({ status, size = 'small' }: { status: Schemas['UserStatus']; size?: 'small' | 'medium' }) {
  return <Chip label={look[status].label} color={look[status].color} size={size} />;
}
