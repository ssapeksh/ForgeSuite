import { ApiError, messageFor } from '../../../api/problem';

/** Form fields a DevGate error can belong to. */
export type ClientField =
  'name' | 'description' | 'contactEmail' | 'ownerUserId' | 'planId' | 'expiresOn' | 'graceHours' | 'reason';

const fieldByCode: Record<string, ClientField> = {
  'client.name_invalid': 'name',
  'client.name_taken': 'name',
  'client.description_invalid': 'description',
  'client.email_invalid': 'contactEmail',
  'client.owner_required': 'ownerUserId',
  'client.owner_unknown': 'ownerUserId',
  'plan.unknown': 'planId',
  'plan.inactive': 'planId',
  'key.expiry_invalid': 'expiresOn',
  'key.grace_invalid': 'graceHours',
  'key.reason_invalid': 'reason',
};

export function fieldFor(error: unknown): ClientField | undefined {
  return error instanceof ApiError && error.code ? fieldByCode[error.code] : undefined;
}

const byCode: Record<string, string> = {
  'client.name_taken': 'Another client already has this name.',
  'client.inactive': 'This client is deactivated: it gets no new keys. Reactivate it first.',
  'key.already_revoked': 'This key had already been revoked. The list has been refreshed.',
  'key.already_rotated': 'This key has already been rotated. The list has been refreshed.',
  'key.not_usable': 'Only a key that still works can be rotated. Issue a new key instead.',
};

/** DevGate's domain errors carry a precise detail; everything else uses the app-wide messages. */
export function clientMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.code && byCode[error.code]) return byCode[error.code] ?? '';
    const domain = error.code !== undefined && /^(client|key|scope|plan|usage)\./.test(error.code);
    if (domain && error.problem.detail) return error.problem.detail;
  }
  return messageFor(error);
}

/** Answers that mean "the list you're looking at is out of date": refresh rather than retry. */
export const isStale = (error: unknown): boolean =>
  error instanceof ApiError &&
  (error.status === 412 || error.code === 'key.already_revoked' || error.code === 'key.already_rotated');
