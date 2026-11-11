import { z } from 'zod';
import type { Schemas } from '../../api/client';
import { ApiError } from '../../api/problem';
import type { ProductRef } from '../inventory/stockCommandForm';
import { requestMessage } from './commands';

// Mirrors FlowForge's limits (BusinessRequest, RequestLine). The API checks everything again; these only spare a round
// trip for the obvious mistakes.
export const maxLines = 20;

export const lineSchema = z.object({
  product: z.custom<ProductRef | null>().refine((p): boolean => p !== null, 'Choose a product.'),
  warehouseId: z.string().min(1, 'Choose a warehouse.'),
  quantity: z
    .string()
    .trim()
    .regex(/^\d+(\.\d{1,3})?$/, 'A number, with at most 3 decimals.')
    .refine((q) => Number(q) > 0, 'More than zero.'),
});

export const requestSchema = z
  .object({
    title: z.string().trim().min(3, 'At least 3 characters.').max(200, 'Keep it to 200 characters.'),
    description: z.string().trim().min(3, 'At least 3 characters.').max(4000, 'Keep it to 4000 characters.'),
    requestTypeCode: z.string().min(1, 'Choose a type.'),
    priority: z.enum(['Low', 'Normal', 'High', 'Urgent']),
    amount: z
      .string()
      .trim()
      .regex(/^(\d+(\.\d{1,2})?)?$/, 'A number with at most 2 decimals, or leave it empty.'),
    /** '' = the primary position (the API's default). */
    assignmentId: z.string(),
    lines: z.array(lineSchema).max(maxLines, `At most ${String(maxLines)} lines.`),
  })
  .superRefine((form, context) => {
    // One line per product and warehouse (the API refuses duplicates): point at the second one.
    const seen = new Set<string>();
    form.lines.forEach((line, index) => {
      if (!line.product || !line.warehouseId) return;
      const key = `${line.product.id}|${line.warehouseId}`;
      if (seen.has(key))
        context.addIssue({
          code: 'custom',
          path: ['lines', index, 'product'],
          message: 'This product is already on another line for that warehouse. Add the quantities together.',
        });
      seen.add(key);
    });
  });

export type RequestForm = z.infer<typeof requestSchema>;
export type LineForm = RequestForm['lines'][number];

export const emptyLine = (): LineForm => ({ product: null, warehouseId: '', quantity: '' });

/** react-hook-form's path to a line's field. Its type wants `lines.${number}…`; the lint wants strings in templates. */
export const linePath = <F extends 'product' | 'warehouseId' | 'quantity'>(index: number, field: F) =>
  `lines.${String(index)}.${field}` as `lines.${number}.${F}`;

/**
 * What the API takes. Lines only for a type that needs stock: switching a draft to another type removes them (the API
 * would refuse them: 400 request.lines_not_allowed).
 */
export function toBody(form: RequestForm, requiresStock: boolean): Schemas['UpdateRequestDto'] {
  const amount = form.amount.trim();
  return {
    title: form.title.trim(),
    description: form.description.trim(),
    requestTypeCode: form.requestTypeCode,
    priority: form.priority,
    amount: amount === '' ? null : Number(amount),
    lines: requiresStock
      ? form.lines.map((line) => ({
          productId: line.product?.id ?? '',
          warehouseId: line.warehouseId,
          quantity: Number(line.quantity),
        }))
      : [],
  };
}

/** Where on the form a refusal belongs (P6-2 decision 6a): a field, a line's field, or the top of the form. */
export type ErrorPlace =
  | 'title'
  | 'description'
  | 'amount'
  | 'requestTypeCode'
  | `lines.${number}.product`
  | `lines.${number}.warehouseId`
  | `lines.${number}.quantity`
  | 'root';

const fieldNames: Record<string, ErrorPlace> = {
  title: 'title',
  description: 'description',
  amount: 'amount',
  requesttypecode: 'requestTypeCode',
};

/**
 * The places a refusal names, with their messages. Validation problems name fields ("Title", "Lines[1].Quantity");
 * FlowForge's line rules say "Line 2: …" (RequestLineCatalog), which points at that row: the quantity for quantity
 * problems, the product otherwise. Anything else goes to the top.
 */
export function placeErrors(error: unknown): { place: ErrorPlace; message: string }[] {
  if (!(error instanceof ApiError)) return [{ place: 'root', message: requestMessage(error) }];

  if (error.problem.errors) {
    const placed = Object.entries(error.problem.errors).map(([key, messages]) => {
      const line = /^Lines\[(\d+)]\.(\w+)$/i.exec(key);
      const message = messages[0] ?? 'Not valid.';
      if (line) {
        const field =
          line[2]?.toLowerCase() === 'quantity'
            ? 'quantity'
            : line[2]?.toLowerCase() === 'warehouseid'
              ? 'warehouseId'
              : 'product';
        return { place: `lines.${line[1] ?? '0'}.${field}` as ErrorPlace, message };
      }
      return { place: fieldNames[key.toLowerCase()] ?? 'root', message };
    });
    if (placed.length > 0) return placed;
  }

  const detail = error.problem.detail ?? '';
  const onLine = /^Line (\d+):/.exec(detail);
  if (onLine && error.code?.startsWith('request.line')) {
    const index = Number(onLine[1]) - 1;
    const field = error.code === 'request.line_quantity_invalid' ? 'quantity' : 'product';
    return [{ place: `lines.${String(index)}.${field}` as ErrorPlace, message: detail.replace(/^Line \d+:\s*/, '') }];
  }
  return [{ place: 'root', message: requestMessage(error) }];
}
