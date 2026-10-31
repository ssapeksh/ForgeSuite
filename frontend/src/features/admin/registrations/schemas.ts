import { z } from 'zod';

/** Mirrors AppUser.ReasonMaxLength (backend/src/Modules/Core/Domain/AppUser.cs). The API re-checks it. */
export const reasonMaxLength = 500;

export const rejectSchema = z.object({
  reason: z
    .string()
    .trim()
    .min(1, "Give a reason. It's kept on the account for other administrators.")
    .max(reasonMaxLength, `Keep it to ${String(reasonMaxLength)} characters.`),
});

export type RejectForm = z.infer<typeof rejectSchema>;

/** No position is allowed (ADR-012): the person can sign in but can't raise or approve requests until given one. */
export const approveSchema = z.object({
  positionId: z.number().int().positive().nullable(),
});

export type ApproveForm = z.infer<typeof approveSchema>;
