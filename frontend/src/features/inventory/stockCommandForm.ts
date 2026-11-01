import { z } from 'zod';
import type { StockCommand } from './commands';

export type CommandKind = StockCommand['kind'];

/** What the dialog needs to know about a product (from the picker, or prefilled from a balance row). */
export interface ProductRef {
  id: string;
  sku: string;
  name: string;
  unitOfMeasureCode: string;
  isActive: boolean;
}

/** Mirrors StockMovement.ReferenceMaxLength / NoteMaxLength and Product.QuantityScale. The API re-checks all of it. */
export const referenceMaxLength = 64;
export const noteMaxLength = 500;

export const commandTitles: Record<CommandKind, string> = {
  receipt: 'Receive stock',
  issue: 'Issue stock',
  adjustment: 'Adjust stock',
  transfer: 'Transfer stock',
  reserve: 'Reserve stock',
};

const optionalText = (max: number) =>
  z
    .string()
    .trim()
    .max(max, `Keep it to ${String(max)} characters.`);

/**
 * One form for all five commands; the fields a kind doesn't use are ignored. Whole-number units (EA, BOX…) are left
 * to the server (decision 1a): its message lands on the quantity field.
 */
export function commandSchema(kind: CommandKind, now: () => Date = () => new Date()) {
  return z
    .object({
      product: z.custom<ProductRef | null>().refine((p): boolean => p !== null, 'Choose a product.'),
      warehouseId: z.string().min(1, kind === 'transfer' ? 'Choose where it comes from.' : 'Choose a warehouse.'),
      toWarehouseId: z.string(),
      quantity: z
        .string()
        .trim()
        .regex(/^\d+(\.\d{1,3})?$/, 'Enter a number, with at most 3 decimals.')
        .refine((value) => Number(value) > 0, 'Enter more than zero.'),
      direction: z.enum(['In', 'Out']),
      reasonId: z.string(),
      expiresAt: z.string(),
      reference: optionalText(referenceMaxLength),
      note: optionalText(noteMaxLength),
    })
    .superRefine((form, context) => {
      if (kind === 'transfer') {
        if (!form.toWarehouseId)
          context.addIssue({ code: 'custom', path: ['toWarehouseId'], message: 'Choose where it goes.' });
        else if (form.toWarehouseId === form.warehouseId)
          context.addIssue({ code: 'custom', path: ['toWarehouseId'], message: 'Choose a different warehouse.' });
      }
      if (kind === 'adjustment' && !form.reasonId)
        context.addIssue({ code: 'custom', path: ['reasonId'], message: 'Choose a reason.' });
      if (kind === 'reserve' && form.expiresAt && new Date(form.expiresAt) <= now())
        context.addIssue({
          code: 'custom',
          path: ['expiresAt'],
          message: 'Choose a time in the future, or leave it empty.',
        });
    });
}

export type CommandForm = z.infer<ReturnType<typeof commandSchema>>;

const orNull = (text: string) => (text.trim() === '' ? null : text.trim());

/** The request body for a valid form. */
export function toCommand(kind: CommandKind, form: CommandForm): StockCommand {
  const productId = form.product?.id ?? '';
  const quantity = Number(form.quantity);
  const reference = orNull(form.reference);
  const note = orNull(form.note);
  switch (kind) {
    case 'receipt':
    case 'issue':
      return { kind, body: { productId, warehouseId: form.warehouseId, quantity, reference, note } };
    case 'adjustment':
      return {
        kind,
        body: {
          productId,
          warehouseId: form.warehouseId,
          direction: form.direction,
          quantity,
          reasonId: Number(form.reasonId),
          reference,
          note,
        },
      };
    case 'transfer':
      return {
        kind,
        body: {
          productId,
          fromWarehouseId: form.warehouseId,
          toWarehouseId: form.toWarehouseId,
          quantity,
          reference,
          note,
        },
      };
    case 'reserve':
      return {
        kind,
        body: {
          productId,
          warehouseId: form.warehouseId,
          quantity,
          reference,
          note,
          // datetime-local is the browser's local time; the API wants an instant.
          expiresAtUtc: form.expiresAt ? new Date(form.expiresAt).toISOString() : null,
        },
      };
  }
}

/** What happened, in words, for the snackbar. A replay means an earlier attempt had already done it. */
export function commandOutcome(kind: CommandKind, form: CommandForm, replayed: boolean): string {
  if (replayed) return 'This was already recorded: your earlier attempt went through, and nothing was applied twice.';
  const what = `${form.quantity} ${form.product?.unitOfMeasureCode ?? ''} of ${form.product?.sku ?? 'the product'}`;
  const verb: Record<CommandKind, string> = {
    receipt: 'Received',
    issue: 'Issued',
    adjustment: form.direction === 'In' ? 'Adjusted in' : 'Adjusted out',
    transfer: 'Transferred',
    reserve: 'Reserved',
  };
  return `${verb[kind]} ${what.replace('  ', ' ')}.`;
}
