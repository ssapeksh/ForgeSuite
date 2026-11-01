import { ApiError, messageFor } from '../../api/problem';

/** Form fields a StockPilot error can belong to. */
export type CommandField =
  | 'product'
  | 'warehouseId'
  | 'toWarehouseId'
  | 'quantity'
  | 'reasonId'
  | 'expiresAt'
  | 'reference'
  | 'note'
  | 'sku'
  | 'name'
  | 'description'
  | 'categoryId'
  | 'unitOfMeasureId'
  | 'reorderThreshold'
  | 'code'
  | 'location';

/** Which field an error code is about, so the message appears where the person can fix it. */
const fieldByCode: Record<string, CommandField> = {
  'stock.insufficient': 'quantity',
  'stock.quantity_invalid': 'quantity',
  'stock.reason_required': 'reasonId',
  'stock.reason_unknown': 'reasonId',
  'stock.reason_inactive': 'reasonId',
  'stock.text_too_long': 'note',
  'product.not_found': 'product',
  'product.inactive': 'product',
  'warehouse.not_found': 'warehouseId',
  'warehouse.inactive': 'warehouseId',
  'transfer.same_warehouse': 'toWarehouseId',
  'reservation.expiry_invalid': 'expiresAt',
  'product.sku_invalid': 'sku',
  'product.sku_taken': 'sku',
  'product.name_invalid': 'name',
  'product.description_invalid': 'description',
  'product.category_unknown': 'categoryId',
  'product.category_inactive': 'categoryId',
  'product.unit_unknown': 'unitOfMeasureId',
  'product.unit_inactive': 'unitOfMeasureId',
  'product.threshold_invalid': 'reorderThreshold',
  'warehouse.code_invalid': 'code',
  'warehouse.code_taken': 'code',
  'warehouse.name_invalid': 'name',
  'warehouse.location_invalid': 'location',
};

export function fieldFor(error: unknown): CommandField | undefined {
  return error instanceof ApiError && error.code ? fieldByCode[error.code] : undefined;
}

/** Messages that need more than the API's own detail. */
const byCode: Record<string, string> = {
  'idempotency.key_reused':
    'Your earlier attempt was already recorded, with the values you sent then. Check Movements before trying again.',
  'warehouse.has_stock': 'This warehouse still holds stock. Move or issue it first, then deactivate the warehouse.',
  'reservation.not_active':
    'This reservation has already ended (released, consumed or expired). It has been refreshed.',
};

/**
 * StockPilot's domain errors carry a precise, user-facing detail ("Not enough stock: 5 available, 6 requested."), so
 * those are shown as they are. Everything else (401, 403, 412, 5xx, network) uses the app-wide messages.
 */
export function inventoryMessage(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.code && byCode[error.code]) return byCode[error.code] ?? '';
    const domain = error.code !== undefined && /^(stock|product|warehouse|transfer|reservation)\./.test(error.code);
    if (domain && error.problem.detail) return error.problem.detail;
  }
  return messageFor(error);
}
