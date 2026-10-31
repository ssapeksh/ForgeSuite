import { isConcurrencyConflict } from '../../../api/problem';

/** What a dialog reports back to the page, shown as a snackbar. */
export interface Outcome {
  severity: 'success' | 'warning';
  message: string;
}

export const conflictOutcome: Outcome = {
  severity: 'warning',
  message: 'Another administrator changed this registration. The list has been refreshed.',
};

/** A conflict closes the dialog with a warning; any other error stays in the dialog so the admin can fix it. */
export function conflictOrRethrow(error: unknown): Outcome {
  if (isConcurrencyConflict(error)) return conflictOutcome;
  throw error;
}
