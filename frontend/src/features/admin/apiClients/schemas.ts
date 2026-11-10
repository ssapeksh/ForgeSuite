import { z } from 'zod';

// The API checks the same rules (ApiClient, ApiCredential); these give the admin the message before the round trip.

export const clientSchema = z.object({
  name: z.string().trim().min(3, 'At least 3 characters.').max(100, 'At most 100 characters.'),
  description: z.string().trim().max(500, 'At most 500 characters.'),
  contactEmail: z.string().trim().pipe(z.email('Give an email address.').max(256, 'At most 256 characters.')),
  ownerUserId: z
    .string({ error: 'Choose the user who owns this client.' })
    .min(1, 'Choose the user who owns this client.'),
  planId: z.string(),
});
export type ClientForm = z.infer<typeof clientSchema>;

/** Optional expiry date (yyyy-MM-dd); empty means the default, 365 days. At most 730 days ahead (ADR-006). */
export const issueKeySchema = z.object({
  expiresOn: z
    .string()
    .refine((value) => value === '' || !Number.isNaN(Date.parse(value)), 'Give a date.')
    .refine((value) => value === '' || new Date(value).getTime() > Date.now(), 'The expiry must be in the future.'),
});
export type IssueKeyForm = z.infer<typeof issueKeySchema>;

/** How long the old key keeps working after a rotation: 1 to 168 hours (ADR-006). */
export const rotateKeySchema = z.object({
  graceHours: z
    .string()
    .trim()
    .regex(/^\d+$/, 'Whole hours, e.g. 24.')
    .refine((value) => Number(value) >= 1 && Number(value) <= 168, 'From 1 to 168 hours (7 days).'),
});
export type RotateKeyForm = z.infer<typeof rotateKeySchema>;

export const revokeKeySchema = z.object({
  reason: z.string().trim().max(200, 'At most 200 characters.'),
});
export type RevokeKeyForm = z.infer<typeof revokeKeySchema>;

export const orNull = (value: string) => (value.trim() === '' ? null : value.trim());
