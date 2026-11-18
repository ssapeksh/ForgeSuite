import { expectNoAxeViolations } from '../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import type { Schemas } from '../../api/client';
import { fakeAuth, renderApp } from '../../test/render';
import { api, makeMe, problem, server } from '../../test/server';
import { balance, operator, paged, pune, recording, requester, reservation, signedInAs } from '../../test/inventory';

const signedIn = () => fakeAuth({ isAuthenticated: true });
const admin = makeMe({ displayName: 'Ada Admin', roles: ['Admin'] });

const laptop: Schemas['ProductDto'] = {
  id: 'p-lap',
  sku: 'LAP-001',
  name: 'Laptop',
  description: null,
  categoryId: 1,
  categoryName: 'Electronics',
  unitOfMeasureId: 1,
  unitOfMeasureCode: 'EA',
  reorderThreshold: 2,
  isActive: true,
  createdAtUtc: '2026-10-31T08:00:00Z',
  updatedAtUtc: '2026-10-31T08:00:00Z',
  createdBy: 'u-grace',
  updatedBy: 'u-grace',
  eTag: '"7"',
};

const reference = (id: number, code: string, name: string): Schemas['ReferenceItemDto'] => ({
  id,
  code,
  name,
  isActive: true,
});

interface Sent {
  key: string | null;
  ifMatch: string | null;
  body: unknown;
}

/** Answers a POST/PUT with <paramref name="reply"/> (called per request) and records key, If-Match and body. */
function capture(method: 'post' | 'put', path: string, reply: (call: number) => Response) {
  const sent: Sent[] = [];
  server.use(
    http[method](api(path), async ({ request }) => {
      const text = await request.text();
      sent.push({
        key: request.headers.get('Idempotency-Key'),
        ifMatch: request.headers.get('If-Match'),
        body: text ? (JSON.parse(text) as unknown) : null,
      });
      return reply(sent.length);
    }),
  );
  return sent;
}

const created = (headers: Record<string, string> = {}) => HttpResponse.json({}, { status: 201, headers });

function stockPage(me: Schemas['MeDto'] = operator) {
  signedInAs(me);
  const balanceCalls = recording('/api/inventory/balances', () => paged([balance()]));
  server.use(
    http.get(api('/api/products'), () => HttpResponse.json(paged([laptop]))),
    http.get(api('/api/adjustment-reasons'), () =>
      HttpResponse.json([reference(1, 'DAMAGED', 'Damaged'), reference(3, 'FOUND', 'Found')]),
    ),
  );
  renderApp('/inventory/stock', signedIn());
  return { balanceCalls, user: userEvent.setup({ delay: null }) };
}

async function openCommand(user: ReturnType<typeof userEvent.setup>, button: string, title: string) {
  await user.click(await screen.findByRole('button', { name: button }));
  return screen.findByRole('dialog', { name: title });
}

/** Fill the fields every stock command has: product (searched), warehouse, quantity. */
async function fill(
  user: ReturnType<typeof userEvent.setup>,
  dialog: HTMLElement,
  quantity: string,
  warehouse = 'WH-PUN',
) {
  await user.type(within(dialog).getByRole('combobox', { name: 'Product' }), 'lap');
  await user.click(await screen.findByRole('option', { name: 'LAP-001 · Laptop' }));
  await user.click(within(dialog).getByRole('combobox', { name: /^(Warehouse|From)/ }));
  await user.click(await screen.findByRole('option', { name: new RegExp(warehouse) }));
  await user.type(within(dialog).getByRole('textbox', { name: 'Quantity' }), quantity);
}

/** Opens the "more actions" menu of the grid row that shows <paramref name="text"/>. */
async function openRowMenu(user: ReturnType<typeof userEvent.setup>, grid: HTMLElement, text: string) {
  const row = (await within(grid).findByText(text)).closest<HTMLElement>('[role="row"]');
  if (!row) throw new Error(`No row shows ${text}`);
  const [button] = await within(row)
    .findAllByRole('menuitem', { name: /more/i })
    .catch(() => within(row).findAllByRole('button', { name: /more/i }));
  if (!button) throw new Error(`No row menu for ${text}`);
  await user.click(button);
}

/** An admin's top bar also counts pending registrations. */
const registrationsHandler = () => http.get(api('/api/users'), () => HttpResponse.json([]));

beforeAll(async () => {
  await import('.');
});

describe('recording stock (inventory operators and admins)', () => {
  it('operators and admins get the buttons; requesters do not', async () => {
    stockPage(requester);

    await screen.findByRole('grid', { name: 'Stock balances' });
    expect(screen.queryByRole('button', { name: 'Receive' })).toBeNull();
  });

  it('an admin with no operator role gets them too (Admin holds every permission, 2026-11-15)', async () => {
    server.use(registrationsHandler());
    stockPage(admin);

    await screen.findByRole('grid', { name: 'Stock balances' });
    for (const name of ['Receive', 'Issue', 'Adjust', 'Transfer', 'Reserve'])
      expect(screen.getByRole('button', { name })).toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('a receipt sends the product, warehouse and quantity with an Idempotency-Key, then refreshes the stock', async () => {
    const { balanceCalls, user } = stockPage();
    const sent = capture('post', '/api/inventory/receipts', () => created());

    const dialog = await openCommand(user, 'Receive', 'Receive stock');
    await fill(user, dialog, '5');
    await user.type(within(dialog).getByRole('textbox', { name: 'Reference (optional)' }), 'PO-1001');
    const before = balanceCalls.length;
    await user.click(within(dialog).getByRole('button', { name: 'Receive' }));

    expect(await screen.findByText('Received 5 EA of LAP-001.')).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    expect(sent[0]?.key).toMatch(/^[0-9a-f-]{36}$/);
    expect(sent[0]?.body).toEqual({
      productId: 'p-lap',
      warehouseId: pune.id,
      quantity: 5,
      reference: 'PO-1001',
      note: null,
    });
    await waitFor(() => {
      expect(balanceCalls.length).toBeGreaterThan(before);
    });
  });

  it('a retry after a network failure sends the same key; a new dialog sends a new one', async () => {
    const { user } = stockPage();
    const sent = capture('post', '/api/inventory/receipts', (call) => (call === 1 ? HttpResponse.error() : created()));

    let dialog = await openCommand(user, 'Receive', 'Receive stock');
    await fill(user, dialog, '1');
    await user.click(within(dialog).getByRole('button', { name: 'Receive' }));
    expect(await within(dialog).findByText(/Can't reach the ForgeSuite API/)).toBeInTheDocument();
    await user.click(within(dialog).getByRole('button', { name: 'Receive' })); // "try again"
    await screen.findByText('Received 1 EA of LAP-001.');

    dialog = await openCommand(user, 'Receive', 'Receive stock');
    await fill(user, dialog, '2');
    await user.click(within(dialog).getByRole('button', { name: 'Receive' }));
    await screen.findByText('Received 2 EA of LAP-001.');

    expect(sent).toHaveLength(3);
    expect(sent[1]?.key).toBe(sent[0]?.key); // the retry: if the first one did arrive, the server replays it
    expect(sent[2]?.key).not.toBe(sent[0]?.key); // a new action
  });

  it('says so when the server replayed an earlier attempt', async () => {
    const { user } = stockPage();
    capture('post', '/api/inventory/receipts', () => created({ 'Idempotent-Replayed': 'true' }));

    const dialog = await openCommand(user, 'Receive', 'Receive stock');
    await fill(user, dialog, '1');
    await user.click(within(dialog).getByRole('button', { name: 'Receive' }));

    expect(await screen.findByText(/This was already recorded/)).toBeInTheDocument();
  });

  it('a row starts the dialog with its product and warehouse; "not enough" shows on the quantity', async () => {
    const { user } = stockPage();
    capture('post', '/api/inventory/issues', () =>
      HttpResponse.json(
        {
          title: 'Conflict',
          status: 409,
          code: 'stock.insufficient',
          detail: 'Not enough stock: 6 available, 7 requested.',
        },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );

    const grid = await screen.findByRole('grid', { name: 'Stock balances' });
    await openRowMenu(user, grid, 'LAP-001');
    await user.click(await screen.findByRole('menuitem', { name: 'Issue stock: LAP-001 in WH-PUN' }));
    const dialog = await screen.findByRole('dialog', { name: 'Issue stock' });
    expect(within(dialog).getByRole('combobox', { name: 'Product' })).toHaveValue('LAP-001 · Laptop');
    await user.type(within(dialog).getByRole('textbox', { name: 'Quantity' }), '7');
    await user.click(within(dialog).getByRole('button', { name: 'Issue' }));

    const quantity = within(dialog).getByRole('textbox', { name: 'Quantity' });
    expect(await within(dialog).findByText('Not enough stock: 6 available, 7 requested.')).toBeInTheDocument();
    expect(quantity).toHaveAttribute('aria-invalid', 'true');
    await expectNoAxeViolations();
  });

  it('a transfer to the same warehouse is caught before anything is sent', async () => {
    const { user } = stockPage();
    const sent = capture('post', '/api/inventory/transfers', () => created());

    const dialog = await openCommand(user, 'Transfer', 'Transfer stock');
    await fill(user, dialog, '1');
    await user.click(within(dialog).getByRole('combobox', { name: 'To' }));
    await user.click(await screen.findByRole('option', { name: /WH-PUN/ }));
    await user.click(within(dialog).getByRole('button', { name: 'Transfer' }));

    expect(await within(dialog).findByText('Choose a different warehouse.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  it('an adjustment sends its direction and reason', async () => {
    const { user } = stockPage();
    const sent = capture('post', '/api/inventory/adjustments', () => created());

    const dialog = await openCommand(user, 'Adjust', 'Adjust stock');
    await fill(user, dialog, '2');
    await user.click(within(dialog).getByRole('button', { name: /^Out/ }));
    await user.click(within(dialog).getByRole('combobox', { name: 'Reason' }));
    await user.click(await screen.findByRole('option', { name: 'Damaged' }));
    await user.click(within(dialog).getByRole('button', { name: 'Adjust' }));

    await screen.findByText('Adjusted out 2 EA of LAP-001.');
    expect(sent[0]?.body).toMatchObject({ direction: 'Out', reasonId: 1, quantity: 2 });
  });
});

describe('reservations (inventory operators and admins)', () => {
  it('an operator releases an Active reservation; the dialog shows it', async () => {
    signedInAs(operator);
    let current = reservation();
    recording('/api/inventory/reservations', () => paged([current]));
    server.use(http.get(api('/api/inventory/reservations/r-1'), () => HttpResponse.json(current)));
    const sent = capture('post', '/api/inventory/reservations/r-1/release', () => {
      current = reservation({ status: 'Released', closedAtUtc: '2026-11-01T12:00:00Z', closedById: 'grace' });
      return HttpResponse.json(current);
    });
    renderApp('/inventory/reservations?open=r-1', signedIn());
    const user = userEvent.setup({ delay: null });

    const dialog = await screen.findByRole('dialog', { name: 'Reservation of 3 LAP-001 in WH-PUN' });
    await user.click(within(dialog).getByRole('button', { name: 'Release' }));

    expect(await within(dialog).findByText('Released: 3 LAP-001 is available again.')).toBeInTheDocument();
    expect(sent[0]?.key).toMatch(/^[0-9a-f-]{36}$/);
    await waitFor(() => {
      expect(within(dialog).queryByRole('button', { name: 'Release' })).toBeNull(); // no longer Active
    });
  });

  it('an admin can release and consume too, like an operator (2026-11-15)', async () => {
    signedInAs(admin);
    server.use(registrationsHandler());
    recording('/api/inventory/reservations', () => paged([reservation()]));
    server.use(http.get(api('/api/inventory/reservations/r-1'), () => HttpResponse.json(reservation())));
    renderApp('/inventory/reservations?open=r-1', signedIn());

    const dialog = await screen.findByRole('dialog', { name: 'Reservation of 3 LAP-001 in WH-PUN' });
    expect(within(dialog).getByRole('button', { name: 'Release' })).toBeInTheDocument();
    expect(within(dialog).getByRole('button', { name: 'Consume' })).toBeInTheDocument();
  });
});

describe('catalog editing (operators and admins)', () => {
  function catalog(me: Schemas['MeDto']) {
    signedInAs(me);
    server.use(
      registrationsHandler(),
      http.get(api('/api/products'), () => HttpResponse.json(paged([laptop]))),
      http.get(api('/api/product-categories'), () => HttpResponse.json([reference(1, 'ELECTRONICS', 'Electronics')])),
      http.get(api('/api/units-of-measure'), () =>
        HttpResponse.json([reference(1, 'EA', 'Each'), reference(3, 'KG', 'Kilogram')]),
      ),
    );
    return userEvent.setup({ delay: null });
  }

  it('a new product with a SKU that is taken shows the error on the SKU', async () => {
    const user = catalog(admin);
    const sent = capture('post', '/api/products', () =>
      HttpResponse.json(
        { title: 'Conflict', status: 409, code: 'product.sku_taken', detail: "SKU 'LAP-002' is already used." },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp('/inventory/products', signedIn());

    await user.click(await screen.findByRole('button', { name: 'New product' }));
    const dialog = await screen.findByRole('dialog', { name: 'New product' });
    await user.type(within(dialog).getByRole('textbox', { name: 'SKU' }), 'lap-002');
    await user.type(within(dialog).getByRole('textbox', { name: 'Name' }), 'Laptop 2');
    await user.click(within(dialog).getByRole('combobox', { name: 'Category' }));
    await user.click(await screen.findByRole('option', { name: 'Electronics' }));
    await user.click(within(dialog).getByRole('combobox', { name: 'Unit' }));
    await user.click(await screen.findByRole('option', { name: 'EA · Each' }));
    await user.click(within(dialog).getByRole('button', { name: 'Create' }));

    expect(await within(dialog).findByText("SKU 'LAP-002' is already used.")).toBeInTheDocument();
    expect(sent[0]?.body).toMatchObject({
      sku: 'LAP-002',
      name: 'Laptop 2',
      categoryId: 1,
      unitOfMeasureId: 1,
      reorderThreshold: 0,
    });
  });

  it('an edit sends the row version; a stale one closes the dialog with a warning', async () => {
    const user = catalog(operator);
    const sent = capture('put', '/api/products/p-lap', () => problem(412, 'concurrency.stale'));
    renderApp('/inventory/products', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Products' });
    await within(grid).findByText('LAP-001');
    await openRowMenu(user, grid, 'LAP-001');
    await user.click(await screen.findByRole('menuitem', { name: 'Edit LAP-001' }));
    const dialog = await screen.findByRole('dialog', { name: 'Edit LAP-001' });
    expect(within(dialog).getByRole('textbox', { name: 'SKU' })).toBeDisabled();
    await user.clear(within(dialog).getByRole('textbox', { name: 'Name' }));
    await user.type(within(dialog).getByRole('textbox', { name: 'Name' }), 'Laptop 14"');
    await user.click(within(dialog).getByRole('button', { name: 'Save' }));

    expect(await screen.findByText(/Someone else changed this product/)).toBeInTheDocument();
    expect(sent[0]?.ifMatch).toBe('"7"');
    expect(screen.queryByRole('dialog', { name: 'Edit LAP-001' })).toBeNull();
  });

  it('a warehouse that still holds stock is not deactivated, and says why', async () => {
    const user = catalog(operator);
    capture('post', '/api/warehouses/w-pun/deactivate', () => problem(409, 'warehouse.has_stock'));
    renderApp('/inventory/warehouses', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Warehouses' });
    await within(grid).findByText('WH-PUN');
    await openRowMenu(user, grid, 'WH-PUN');
    await user.click(await screen.findByRole('menuitem', { name: 'Deactivate WH-PUN' }));

    expect(await screen.findByText(/still holds stock/)).toBeInTheDocument();
    await expectNoAxeViolations();
  });
});
