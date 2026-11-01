import type { GridColDef, GridPaginationModel, GridValidRowModel } from '@mui/x-data-grid';
import { useSearchParams } from 'react-router';
import type { Schemas } from '../../api/client';

export const pageSizes = [10, 25, 50, 100] as const;
const defaultPageSize = 25;

/**
 * Paging and filters live in the URL (?page=2&pageSize=50&warehouseId=…): a reload, the Back button or a shared link
 * shows the same page. The grid counts pages from 0, the API from 1.
 */
export function useUrlState() {
  const [params, setParams] = useSearchParams();

  const page = Math.max(1, Number.parseInt(params.get('page') ?? '1', 10) || 1);
  const requested = Number.parseInt(params.get('pageSize') ?? '', 10);
  const pageSize = (pageSizes as readonly number[]).includes(requested) ? requested : defaultPageSize;

  const get = (name: string) => params.get(name) ?? undefined;

  /** Sets (or, with undefined/empty, removes) filters, and goes back to page 1: the old page may not exist any more. */
  const setFilters = (changes: Record<string, string | undefined>) => {
    setParams((current) => {
      const next = new URLSearchParams(current);
      for (const [name, value] of Object.entries(changes)) {
        if (value) next.set(name, value);
        else next.delete(name);
      }
      next.delete('page');
      return next;
    });
  };

  /** Sets or removes one parameter and stays on the same page (e.g. which detail dialog is open). */
  const setParam = (name: string, value: string | undefined) => {
    setParams((current) => {
      const next = new URLSearchParams(current);
      if (value) next.set(name, value);
      else next.delete(name);
      return next;
    });
  };

  const setPaging = (model: GridPaginationModel) => {
    setParams((current) => {
      const next = new URLSearchParams(current);
      next.set('page', String(model.page + 1));
      next.set('pageSize', String(model.pageSize));
      return next;
    });
  };

  return { page, pageSize, get, setFilters, setParam, setPaging };
}

const quantity = new Intl.NumberFormat(undefined, { maximumFractionDigits: 3 });
const dateTime = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });

export const formatQuantity = (value: number) => quantity.format(value);
export const formatDateTime = (value: string | null | undefined) => (value ? dateTime.format(new Date(value)) : '—');

/** Quantity columns: right-aligned, up to 3 decimals (kilograms), whole numbers stay whole. */
export function quantityColumn<T extends GridValidRowModel>(
  field: string,
  headerName: string,
  width = 120,
): GridColDef<T> {
  return { field, headerName, type: 'number', width, valueFormatter: (value: number) => formatQuantity(value) };
}

export function dateTimeColumn<T extends GridValidRowModel>(
  field: string,
  headerName: string,
  width = 180,
): GridColDef<T> {
  return {
    field,
    headerName,
    type: 'dateTime',
    width,
    valueGetter: (value: string | null) => (value ? new Date(value) : null),
  };
}

/** Plain words for the ledger's movement types. */
export const movementLabels: Record<Schemas['MovementType'], string> = {
  Receipt: 'Receipt',
  Issue: 'Issue',
  AdjustmentIn: 'Adjustment in',
  AdjustmentOut: 'Adjustment out',
  TransferOut: 'Transfer out',
  TransferIn: 'Transfer in',
  Reserve: 'Reserved',
  Release: 'Released',
  Consume: 'Consumed',
  Expire: 'Expired',
};
