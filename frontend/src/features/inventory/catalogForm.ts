import { z } from 'zod';

// Mirrors the domain's limits (Product, Warehouse, CatalogCode in backend/src/Modules/StockPilot/Domain). The API
// re-checks everything; these only save a round trip for the obvious mistakes.

const code = (min: number, max: number, what: string) =>
  z
    .string()
    .trim()
    .toUpperCase()
    .regex(/^[A-Z0-9]+(-[A-Z0-9]+)*$/, `Letters, digits and single hyphens only, e.g. ${what}.`)
    .min(min, `At least ${String(min)} characters.`)
    .max(max, `At most ${String(max)} characters.`);

export const productSchema = z.object({
  sku: code(2, 32, 'LAP-001'),
  name: z.string().trim().min(1, 'Give the product a name.').max(200, 'Keep it to 200 characters.'),
  description: z.string().trim().max(2000, 'Keep it to 2000 characters.'),
  categoryId: z.string().min(1, 'Choose a category.'),
  unitOfMeasureId: z.string().min(1, 'Choose a unit.'),
  reorderThreshold: z
    .string()
    .trim()
    .regex(/^\d+(\.\d{1,3})?$/, 'Zero or more, with at most 3 decimals.'),
});

export type ProductForm = z.infer<typeof productSchema>;

export const warehouseSchema = z.object({
  code: code(2, 16, 'WH-PUN'),
  name: z.string().trim().min(1, 'Give the warehouse a name.').max(200, 'Keep it to 200 characters.'),
  location: z.string().trim().max(200, 'Keep it to 200 characters.'),
});

export type WarehouseForm = z.infer<typeof warehouseSchema>;

export const orNull = (text: string) => (text.trim() === '' ? null : text.trim());
