import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../../api/client';
import { fakeAuth, renderApp } from '../../test/render';
import { activeUserHandlers, api, makeMe, problem, server } from '../../test/server';

const requester = makeMe({ roles: ['Requester'] });
const operator = makeMe({ displayName: 'Grace Operator', roles: ['Requester', 'InventoryOperator'] });
const signedIn = () => fakeAuth({ isAuthenticated: true });

const pune: Schemas['WarehouseDto'] = {
  id: 'w-pun',
  code: 'WH-PUN',
  name: 'Pune',
  location: null,
  isActive: true,
  createdAtUtc: '2026-10-31T08:00:00Z',
  updatedAtUtc: '2026-10-31T08:00:00Z',
  eTag: '"1"',
};
const mumbai: Schemas['WarehouseDto'] = { ...pune, id: 'w-mum', code: 'WH-MUM', name: 'Mumbai' };

const balance = (overrides: Partial<Schemas['InventoryBalanceDto']> = {}): Schemas['InventoryBalanceDto'] => ({
  productId: 'p-lap',
  sku: 'LAP-001',
  productName: 'Laptop',
  unitOfMeasureCode: 'EA',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  quantityOnHand: 10,
  quantityReserved: 4,
  quantityAvailable: 6,
  updatedAtUtc: '2026-11-01T09:00:00Z',
  ...overrides,
});

const movement = (overrides: Partial<Schemas['StockMovementDto']> = {}): Schemas['StockMovementDto'] => ({
  id: 1,
  productId: 'p-lap',
  sku: 'LAP-001',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  type: 'Receipt',
  quantity: 10,
  onHandAfter: 10,
  reservedAfter: 0,
  availableAfter: 10,
  adjustmentReasonCode: null,
  reference: null,
  note: null,
  actorId: 'grace',
  occurredAtUtc: '2026-11-01T09:00:00Z',
  transferId: null,
  reservationId: null,
  ...overrides,
});

const transfer: Schemas['StockTransferDto'] = {
  id: 't-1',
  productId: 'p-lap',
  sku: 'LAP-001',
  fromWarehouseId: pune.id,
  fromWarehouseCode: pune.code,
  toWarehouseId: mumbai.id,
  toWarehouseCode: mumbai.code,
  quantity: 4,
  reference: 'TR-1001',
  note: null,
  actorId: 'grace',
  occurredAtUtc: '2026-11-01T10:00:00Z',
  out: movement({ id: 2, type: 'TransferOut', quantity: 4, onHandAfter: 6, transferId: 't-1' }),
  in: movement({
    id: 3,
    type: 'TransferIn',
    quantity: 4,
    onHandAfter: 4,
    warehouseId: mumbai.id,
    warehouseCode: mumbai.code,
    transferId: 't-1',
  }),
};

const reservation = (overrides: Partial<Schemas['StockReservationDto']> = {}): Schemas['StockReservationDto'] => ({
  id: 'r-1',
  productId: 'p-lap',
  sku: 'LAP-001',
  warehouseId: pune.id,
  warehouseCode: pune.code,
  quantity: 3,
  status: 'Active',
  reference: 'REQ-1001',
  note: null,
  expiresAtUtc: null,
  actorId: 'grace',
  createdAtUtc: '2026-11-01T11:00:00Z',
  closedAtUtc: null,
  closedById: null,
  movements: [movement({ id: 4, type: 'Reserve', quantity: 3, reservedAfter: 3, reservationId: 'r-1' })],
  ...overrides,
});

const paged = <T,>(items: T[], totalCount = items.length, page = 1, pageSize = 25) => ({
  items,
  page,
  pageSize,
  totalCount,
  totalPages: Math.ceil(totalCount / pageSize),
});

/** Records the query string of every call to <paramref name="path"/> and answers with <paramref name="reply"/>. */
function recording(path: string, reply: (query: URLSearchParams) => object) {
  const calls: URLSearchParams[] = [];
  server.use(
    http.get(api(path), ({ request }) => {
      const query = new URL(request.url).searchParams;
      calls.push(query);
      return HttpResponse.json(reply(query));
    }),
  );
  return calls;
}

function signedInAs(me: Schemas['MeDto']) {
  server.use(
    ...activeUserHandlers(me),
    http.get(api('/api/warehouses'), () => HttpResponse.json([pune, mumbai])),
    http.get(api('/api/inventory/low-stock'), () => HttpResponse.json(paged([]))),
  );
}

// The pages are one lazy chunk with the data grid; load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});

describe('the Inventory menu', () => {
  it('offers Stock, Products and Warehouses to everyone; history only to operators and admins', async () => {
    signedInAs(requester);
    renderApp('/dashboard', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Inventory' }));

    expect(screen.getAllByRole('menuitem').map((item) => item.textContent)).toEqual([
      'Stock',
      'Products',
      'Warehouses',
    ]);
  });

  it('adds Movements, Transfers and Reservations for an inventory operator', async () => {
    signedInAs(operator);
    renderApp('/dashboard', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('button', { name: 'Inventory' }));

    expect(screen.getAllByRole('menuitem').map((item) => item.textContent)).toEqual([
      'Stock',
      'Products',
      'Warehouses',
      'Movements',
      'Transfers',
      'Reservations',
    ]);
  });

  it('keeps a requester out of the history pages even by address', async () => {
    signedInAs(requester);

    renderApp('/inventory/movements', signedIn());

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
  });
});

describe('Stock', () => {
  it('shows balances page by page, asking the API for each page', async () => {
    signedInAs(requester);
    const calls = recording('/api/inventory/balances', (query) =>
      paged([balance({ sku: query.get('page') === '2' ? 'PPR-A4' : 'LAP-001' })], 30, Number(query.get('page'))),
    );
    const { router } = renderApp('/inventory/stock', signedIn());
    const user = userEvent.setup();

    const grid = await screen.findByRole('grid', { name: 'Stock balances' });
    expect(await within(grid).findByText('LAP-001')).toBeInTheDocument();
    expect([calls[0]?.get('page'), calls[0]?.get('pageSize')]).toEqual(['1', '25']);

    await user.click(screen.getByRole('button', { name: /next page/i }));

    expect(await within(grid).findByText('PPR-A4')).toBeInTheDocument();
    expect(calls.at(-1)?.get('page')).toBe('2');
    expect(router.state.location.search).toContain('page=2'); // a reload or a shared link shows the same page
  });

  it('filters by warehouse, starting again from page 1', async () => {
    signedInAs(requester);
    const calls = recording('/api/inventory/balances', () => paged([balance()]));
    renderApp('/inventory/stock?page=3', signedIn());
    const user = userEvent.setup();

    await user.click(await screen.findByRole('combobox', { name: 'Warehouse' }));
    await user.click(await screen.findByRole('option', { name: /WH-MUM/ }));

    await waitFor(() => {
      expect(calls.at(-1)?.get('warehouseId')).toBe(mumbai.id);
    });
    expect(calls.at(-1)?.get('page')).toBe('1');
  });

  it('lists low stock, linking to that product’s balances', async () => {
    signedInAs(requester);
    recording('/api/inventory/balances', () => paged([]));
    server.use(
      http.get(api('/api/inventory/low-stock'), () =>
        HttpResponse.json(
          paged([
            {
              productId: 'p-ppr',
              sku: 'PPR-A4',
              name: 'A4 paper',
              unitOfMeasureCode: 'BOX',
              reorderThreshold: 20,
              quantityOnHand: 5,
              quantityAvailable: 5,
            },
          ]),
        ),
      ),
    );
    renderApp('/inventory/stock', signedIn());

    const panel = await screen.findByRole('region', { name: 'Low stock (1)' });
    expect(within(panel).getByText('5 BOX available, reorder at 20')).toBeInTheDocument();
    expect(within(panel).getByRole('link', { name: 'PPR-A4 · A4 paper' })).toHaveAttribute(
      'href',
      '/inventory/stock?productId=p-ppr',
    );
  });

  it('shows an error with a way to try again', async () => {
    signedInAs(requester);
    server.use(http.get(api('/api/inventory/balances'), () => problem(500, 'server.error')));

    renderApp('/inventory/stock', signedIn());

    // Server errors are retried twice with back-off before the panel shows (queryClient.ts), as for the Dashboard.
    expect(await screen.findByRole('button', { name: 'Try again' }, { timeout: 5000 })).toBeInTheDocument();
  });
});

describe('Products', () => {
  it('searches on the server and says when nothing matches', async () => {
    signedInAs(requester);
    const calls = recording('/api/products', () => paged([]));
    renderApp('/inventory/products', signedIn());
    const user = userEvent.setup();

    await user.type(await screen.findByRole('textbox', { name: 'Search SKU or name' }), 'lap');
    await user.click(screen.getByRole('button', { name: 'Search' }));

    await waitFor(() => {
      expect(calls.at(-1)?.get('search')).toBe('lap');
    });
    expect(calls.at(-1)?.get('includeInactive')).toBe('true');
    expect(await screen.findByText('No products match “lap”.')).toBeInTheDocument();
  });
});

describe('history (operators)', () => {
  it('Movements: newest first, with a link from a transfer line to its transfer', async () => {
    signedInAs(operator);
    recording('/api/inventory/movements', () => paged([transfer.out, movement()]));
    renderApp('/inventory/movements', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Stock movements' });
    expect(await within(grid).findByText('Transfer out')).toBeInTheDocument();
    expect(within(grid).getByRole('link', { name: 'Transfer' })).toHaveAttribute(
      'href',
      '/inventory/transfers?open=t-1',
    );
  });

  it('Movements: a date range includes the whole "to" day', async () => {
    signedInAs(operator);
    const calls = recording('/api/inventory/movements', () => paged([]));
    renderApp('/inventory/movements?from=2026-11-01&to=2026-11-01', signedIn());

    await waitFor(() => {
      expect(calls.length).toBeGreaterThan(0);
    });
    const from = new Date(calls[0]?.get('from') ?? '');
    const to = new Date(calls[0]?.get('to') ?? '');
    expect(to.getTime() - from.getTime()).toBe(24 * 60 * 60 * 1000); // [midnight, next midnight)
  });

  it('Transfers: opening one shows both ledger lines', async () => {
    signedInAs(operator);
    recording('/api/inventory/transfers', () => paged([transfer]));
    server.use(http.get(api('/api/inventory/transfers/t-1'), () => HttpResponse.json(transfer)));
    renderApp('/inventory/transfers', signedIn());
    const user = userEvent.setup();

    const grid = await screen.findByRole('grid', { name: 'Transfers' });
    await user.click(await within(grid).findByText('TR-1001'));

    const dialog = await screen.findByRole('dialog', { name: 'Transfer of 4 LAP-001: WH-PUN → WH-MUM' });
    const lines = within(dialog).getByRole('table', { name: 'Ledger lines of this transfer' });
    expect(within(lines).getByText('Transfer out')).toBeInTheDocument();
    expect(within(lines).getByText('Transfer in')).toBeInTheDocument();
  });

  it('Reservations: Active by default, other statuses by tab, each with its lines', async () => {
    signedInAs(operator);
    const released = reservation({
      status: 'Released',
      closedAtUtc: '2026-11-01T12:00:00Z',
      closedById: 'grace',
      movements: [
        ...reservation().movements,
        movement({ id: 5, type: 'Release', quantity: 3, reservedAfter: 0, reservationId: 'r-1' }),
      ],
    });
    const calls = recording('/api/inventory/reservations', (query) =>
      paged(query.get('status') === 'Released' ? [released] : [reservation()]),
    );
    server.use(http.get(api('/api/inventory/reservations/r-1'), () => HttpResponse.json(released)));
    renderApp('/inventory/reservations', signedIn());
    const user = userEvent.setup();

    await screen.findByRole('grid', { name: 'Active reservations' });
    expect(calls[0]?.get('status')).toBe('Active');

    await user.click(screen.getByRole('tab', { name: 'Released' }));
    const grid = await screen.findByRole('grid', { name: 'Released reservations' });
    await user.click(await within(grid).findByText('REQ-1001'));

    const dialog = await screen.findByRole('dialog', { name: 'Reservation of 3 LAP-001 in WH-PUN' });
    const lines = within(dialog).getByRole('table', { name: 'Ledger lines of this reservation' });
    expect(
      within(lines)
        .getAllByRole('row')
        .slice(1)
        .map((row) => within(row).getAllByRole('cell')[1]?.textContent),
    ).toEqual(['Reserved', 'Released']);
  });
});
