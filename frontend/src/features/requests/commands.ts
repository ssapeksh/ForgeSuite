import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ifMatch, unwrap, type Schemas } from '../../api/client';
import { useApi } from '../../api/apiContext';
import { ApiError, isConcurrencyConflict, messageFor } from '../../api/problem';
import { requestKeys, type Request } from './queries';

/** The decisions (FlowForge): each sends the request's ETag as If-Match, so a decision on a stale view gets 412. */
export type RequestCommand =
  { kind: 'submit' } | { kind: 'approve'; comment?: string } | { kind: 'reject'; comment: string };

/**
 * One command. Any outcome refreshes every request list and this request (the Dashboard's panels included): after a
 * success it has moved on; after a refusal the person was evidently looking at an old version.
 */
export function useRequestCommand(request: Request) {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (command: RequestCommand) => {
      const options = { params: { path: { id: request.id } }, headers: ifMatch(request.eTag) };
      switch (command.kind) {
        case 'submit':
          return unwrap(api.POST('/api/requests/{id}/submit', options));
        case 'approve':
          return unwrap(
            api.POST('/api/requests/{id}/approve', {
              ...options,
              body: command.comment ? { comment: command.comment } : {},
            }),
          );
        case 'reject':
          return unwrap(api.POST('/api/requests/{id}/reject', { ...options, body: { comment: command.comment } }));
      }
    },
    onSettled: () => void queryClient.invalidateQueries({ queryKey: requestKeys.all }),
  });
}

export interface SaveRequest {
  body: Schemas['UpdateRequestDto'];
  /** Create only: the position it's raised from; null = the API's default, the creator's primary position. */
  assignmentId: number | null;
  /** Submit for approval straight after saving (P6-2 decision 3a). */
  submit: boolean;
}

/** What a save did: the saved draft, and if submitting it afterwards was refused, why (the draft is saved anyway). */
export interface SaveResult {
  saved: Request;
  submitError: unknown;
}

/**
 * Create a draft, or replace one (PUT with the version being edited: a stale one gets 412, nothing is overwritten),
 * then optionally submit it with the version the save returned. A refused submit doesn't undo the save.
 */
export function useSaveRequest(existing: Request | undefined) {
  const api = useApi();
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: async ({ body, assignmentId, submit }: SaveRequest): Promise<SaveResult> => {
      const saved = existing
        ? await unwrap(
            api.PUT('/api/requests/{id}', {
              params: { path: { id: existing.id } },
              headers: ifMatch(existing.eTag),
              body,
            }),
          )
        : await unwrap(api.POST('/api/requests', { body: assignmentId === null ? body : { ...body, assignmentId } }));
      if (!submit) return { saved, submitError: null };
      try {
        await unwrap(
          api.POST('/api/requests/{id}/submit', { params: { path: { id: saved.id } }, headers: ifMatch(saved.eTag) }),
        );
        return { saved, submitError: null };
      } catch (submitError) {
        return { saved, submitError };
      }
    },
    onSettled: () => void queryClient.invalidateQueries({ queryKey: requestKeys.all }),
  });
}

/** One line of a 409 request.stock_unavailable (ADR-008). */
export interface Shortage {
  lineNumber: number;
  sku: string | null;
  warehouseCode: string | null;
  requested: number;
  available: number;
  reason: 'short' | 'unavailable';
}

export interface StockRefusal {
  shortages: Shortage[];
  /** The incident it was reported as; null when IncidentHub couldn't take it (the API logged that). */
  incident: { id: string; number: string; created: boolean } | null;
}

/** The final approval couldn't hold the stock: which lines, and the incident it became. Null for any other error. */
export function stockRefusalOf(error: unknown): StockRefusal | null {
  if (!(error instanceof ApiError) || error.code !== 'request.stock_unavailable') return null;
  const problem = error.problem as { shortages?: Shortage[]; incident?: StockRefusal['incident'] };
  return { shortages: problem.shortages ?? [], incident: problem.incident ?? null };
}

/**
 * The request moved on while the person was looking at it: a stale If-Match (412), a race lost at the save (409
 * concurrency.conflict), or it isn't in that state any more (409 request.not_pending / not_draft). Reload, don't retry.
 */
export const movedOn = (error: unknown) =>
  isConcurrencyConflict(error) ||
  (error instanceof ApiError &&
    ['concurrency.conflict', 'request.not_pending', 'request.not_draft'].includes(error.code ?? ''));

const byCode: Record<string, string> = {
  'request.comment_required': 'Say why you are rejecting it. The requester will see your comment.',
  'request.self_approval': "You can't decide on a request you raised.",
  'request.not_approver': 'This step is for the holder of another position.',
  'request.not_pending': 'This request has already been decided. It has been refreshed.',
  'request.not_draft': 'This request has already been submitted. It has been refreshed.',
  'request.lines_required': 'A stock request needs at least one line before it can be submitted. Edit it first.',
  'request.no_assignment': 'You need a position before you can submit requests. Ask an administrator to assign one.',
  'request.no_approver': 'Nobody can approve this request yet: the approving position is vacant.',
};

/** FlowForge's messages first (the API's own detail for line and stock problems), then the app-wide ones. */
export function requestMessage(error: unknown): string {
  if (error instanceof ApiError && error.code) {
    const known = byCode[error.code];
    if (known) return known;
    if (error.code.startsWith('request.') && error.problem.detail) return error.problem.detail;
  }
  if (isConcurrencyConflict(error))
    return 'Someone else changed this request while you were looking at it. It has been reloaded: check it and try again.';
  return messageFor(error);
}
