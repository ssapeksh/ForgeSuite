import { expectNoAxeViolations } from '../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeAll, describe, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import { balance, paged, signedInAs } from '../../test/inventory';
import { fakeAuth, renderApp } from '../../test/render';
import { api, makeMe, makeRequest, problem, server } from '../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true });

// The pages are a lazy chunk with the data grid; load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});
const user = () => userEvent.setup({ delay: null });
const alice = makeMe();

const types: Schemas['RequestTypeDto'][] = [
  { code: 'GENERAL', name: 'General', requiresStock: false },
  { code: 'PURCHASE', name: 'Purchase', requiresStock: false },
  { code: 'STOCK', name: 'Stock request', requiresStock: true },
];

const bolts: Schemas['ProductDto'] = {
  id: 'p-blt',
  sku: 'BLT-M8',
  name: 'M8 bolt',
  description: null,
  categoryId: 1,
  categoryName: 'Hardware',
  unitOfMeasureId: 1,
  unitOfMeasureCode: 'EA',
  reorderThreshold: 0,
  isActive: true,
  createdAtUtc: '2026-11-01T09:00:00Z',
  updatedAtUtc: '2026-11-01T09:00:00Z',
  createdBy: '00000000-0000-0000-0000-000000000000',
  updatedBy: '00000000-0000-0000-0000-000000000000',
  eTag: '"p1"',
};

/** Reference data, product search and the availability hint (12 bolts at Pune). */
function formData() {
  signedInAs(alice);
  server.use(
    http.get(api('/api/request-types'), () => HttpResponse.json(types)),
    http.get(api('/api/products'), () => HttpResponse.json(paged([bolts]))),
    http.get(api('/api/inventory/balances'), () =>
      HttpResponse.json(
        paged([balance({ productId: 'p-blt', sku: 'BLT-M8', warehouseId: 'w-pun', quantityAvailable: 12 })]),
      ),
    ),
  );
}

/** The page a save lands on. */
function detail(request: Schemas['RequestResponseDto'], lines: Schemas['RequestLineDto'][] = []) {
  const base = `/api/requests/${request.id}`;
  server.use(
    http.get(api(base), () => HttpResponse.json(request, { headers: { ETag: request.eTag } })),
    http.get(api(`${base}/lines`), () => HttpResponse.json(lines)),
    http.get(api(`${base}/history`), () => HttpResponse.json([])),
  );
}

/** Records the bodies (and If-Match) sent to one method and path. */
function capture(method: 'post' | 'put', path: string, reply: () => Response) {
  const sent: { ifMatch: string | null; body: unknown }[] = [];
  server.use(
    http[method](api(path), async ({ request }) => {
      const text = await request.text();
      sent.push({ ifMatch: request.headers.get('If-Match'), body: text ? (JSON.parse(text) as unknown) : null });
      return reply();
    }),
  );
  return sent;
}

async function fillBasics(u: ReturnType<typeof user>, title = 'Parts for line 3') {
  await u.type(await screen.findByRole('textbox', { name: 'Title' }), title);
  await u.type(screen.getByRole('textbox', { name: 'Description' }), 'Bolts for the conveyor repair.');
}

async function chooseType(u: ReturnType<typeof user>, name: string) {
  await u.click(screen.getByRole('combobox', { name: 'Type' }));
  await u.click(await screen.findByRole('option', { name }));
}

async function fillLine(u: ReturnType<typeof user>, index: number, quantity: string) {
  const line = screen.getByRole('group', { name: `Line ${String(index)}` });
  await u.type(within(line).getByRole('combobox', { name: 'Product' }), 'blt');
  await u.click(await screen.findByRole('option', { name: 'BLT-M8 · M8 bolt' }));
  await u.click(within(line).getByRole('combobox', { name: /Warehouse/ }));
  await u.click(await screen.findByRole('option', { name: /WH-PUN/ }));
  await u.type(within(line).getByRole('textbox', { name: 'Quantity' }), quantity);
  return line;
}

const draftLine: Schemas['RequestLineDto'] = {
  lineNumber: 1,
  productId: 'p-blt',
  sku: 'BLT-M8',
  productName: 'M8 bolt',
  unitCode: 'EA',
  productIsActive: true,
  warehouseId: 'w-pun',
  warehouseCode: 'WH-PUN',
  warehouseName: 'Pune',
  warehouseIsActive: true,
  quantity: 6,
  reservationId: null,
};

describe('a new request', () => {
  it('saves a plain draft and opens it', async () => {
    formData();
    const created = makeRequest({ id: 'r-new', title: 'Parts for line 3', createdBy: alice.id, eTag: '"c1"' });
    detail(created);
    const sent = capture('post', '/api/requests', () => HttpResponse.json(created, { status: 201 }));
    renderApp('/requests/new', signedIn());
    const u = user();

    await fillBasics(u);
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    expect(await screen.findByText('Draft created.')).toBeInTheDocument();
    expect(sent).toEqual([
      {
        ifMatch: null,
        body: {
          title: 'Parts for line 3',
          description: 'Bolts for the conveyor repair.',
          requestTypeCode: 'GENERAL',
          priority: 'Normal',
          amount: null,
          lines: [],
        },
      },
    ]);
  });

  it('a stock request lists its lines with a hint of what is available, and can go straight to approval', async () => {
    formData();
    const created = makeRequest({ id: 'r-stock', createdBy: alice.id, requestTypeCode: 'STOCK', eTag: '"c1"' });
    detail({ ...created, status: 'PendingApproval' }, [draftLine]);
    const saved = capture('post', '/api/requests', () => HttpResponse.json(created, { status: 201 }));
    const submitted = capture('post', '/api/requests/r-stock/submit', () =>
      HttpResponse.json({ ...created, status: 'PendingApproval' }),
    );
    renderApp('/requests/new', signedIn());
    const u = user();

    await fillBasics(u);
    expect(screen.queryByRole('heading', { name: 'Stock needed' })).not.toBeInTheDocument();
    await chooseType(u, 'Stock request');
    await u.click(await screen.findByRole('button', { name: 'Add a line' }));
    const line = await fillLine(u, 1, '6');
    expect(await within(line).findByText('12 EA available now')).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'Save and submit' }));

    expect(await screen.findByText('Submitted for approval.')).toBeInTheDocument();
    expect(saved[0]?.body).toMatchObject({
      requestTypeCode: 'STOCK',
      lines: [{ productId: 'p-blt', warehouseId: 'w-pun', quantity: 6 }],
    });
    expect(submitted).toEqual([{ ifMatch: '"c1"', body: null }]); // the version the save returned
    await expectNoAxeViolations();
  });

  it('checks the obvious mistakes before sending anything', async () => {
    formData();
    const sent = capture('post', '/api/requests', () => HttpResponse.json({}, { status: 500 }));
    renderApp('/requests/new', signedIn());
    const u = user();

    await screen.findByRole('textbox', { name: 'Title' }); // the form is there (types loaded); title left empty
    await chooseType(u, 'Stock request');
    await u.click(await screen.findByRole('button', { name: 'Add a line' }));
    await fillLine(u, 1, '6');
    await u.click(screen.getByRole('button', { name: 'Add a line' }));
    const second = await fillLine(u, 2, '0');
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    expect(await screen.findAllByText('At least 3 characters.')).toHaveLength(2); // title and description
    expect(within(second).getByText('More than zero.')).toBeInTheDocument();
    expect(within(second).getByText(/already on another line for that warehouse/)).toBeInTheDocument();
    expect(sent).toHaveLength(0);
    await expectNoAxeViolations();
  });

  it("shows the server's line problem on that line", async () => {
    formData();
    capture('post', '/api/requests', () =>
      HttpResponse.json(
        { status: 400, code: 'request.line_unavailable', detail: 'Line 1: product BLT-M8 is discontinued.' },
        { status: 400, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp('/requests/new', signedIn());
    const u = user();

    await fillBasics(u);
    await chooseType(u, 'Stock request');
    await u.click(await screen.findByRole('button', { name: 'Add a line' }));
    const line = await fillLine(u, 1, '6');
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    expect(await within(line).findByText('product BLT-M8 is discontinued.')).toBeInTheDocument();
  });

  it('a draft saved but refused at submit opens with the reason', async () => {
    formData();
    const created = makeRequest({ id: 'r-lonely', createdBy: alice.id, eTag: '"c1"' });
    detail(created);
    capture('post', '/api/requests', () => HttpResponse.json(created, { status: 201 }));
    capture('post', '/api/requests/r-lonely/submit', () => problem(409, 'request.no_approver'));
    renderApp('/requests/new', signedIn());
    const u = user();

    await fillBasics(u);
    await u.click(screen.getByRole('button', { name: 'Save and submit' }));

    expect(
      await screen.findByText(/Saved as a draft, but it couldn't be submitted: Nobody can approve/),
    ).toBeInTheDocument();
  });
});

describe('editing a draft', () => {
  const draft = () =>
    makeRequest({ id: 'r-draft', title: 'Parts', createdBy: alice.id, requestTypeCode: 'STOCK', eTag: '"d1"' });

  it('sends the whole draft, lines included, with the version being edited', async () => {
    formData();
    detail(draft(), [draftLine]);
    const sent = capture('put', '/api/requests/r-draft', () =>
      HttpResponse.json({ ...draft(), title: 'Parts for line 3' }),
    );
    renderApp('/requests/r-draft/edit', signedIn());
    const u = user();

    const title = await screen.findByRole('textbox', { name: 'Title' });
    expect(title).toHaveValue('Parts');
    expect(
      within(screen.getByRole('group', { name: 'Line 1' })).getByRole('combobox', { name: 'Product' }),
    ).toHaveValue('BLT-M8 · M8 bolt');
    await u.type(title, ' for line 3');
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    expect(await screen.findByText('Draft saved.')).toBeInTheDocument();
    expect(sent[0]?.ifMatch).toBe('"d1"');
    expect(sent[0]?.body).toMatchObject({
      title: 'Parts for line 3',
      lines: [{ productId: 'p-blt', warehouseId: 'w-pun', quantity: 6 }],
    });
  });

  it('switching to a type without stock warns, and saves no lines', async () => {
    formData();
    detail(draft(), [draftLine]);
    const sent = capture('put', '/api/requests/r-draft', () => HttpResponse.json(draft()));
    renderApp('/requests/r-draft/edit', signedIn());
    const u = user();

    await screen.findByRole('group', { name: 'Line 1' });
    await chooseType(u, 'General');
    expect(screen.getByText(/will be removed when you save/)).toBeInTheDocument();
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    await waitFor(() => {
      expect(sent[0]?.body).toMatchObject({ requestTypeCode: 'GENERAL', lines: [] });
    });
  });

  it('someone else changed it meanwhile: nothing is overwritten, and a reload shows it as it is now', async () => {
    formData();
    detail(draft(), [draftLine]);
    capture('put', '/api/requests/r-draft', () => {
      detail({ ...draft(), title: 'Renamed by another tab', eTag: '"d2"' }, [draftLine]);
      return problem(412, 'concurrency.stale');
    });
    renderApp('/requests/r-draft/edit', signedIn());
    const u = user();

    await u.type(await screen.findByRole('textbox', { name: 'Title' }), ' (mine)');
    await u.click(screen.getByRole('button', { name: 'Save draft' }));

    const warning = (await screen.findByText(/Someone else changed this draft/)).closest('[role="alert"]');
    if (!(warning instanceof HTMLElement)) throw new Error('The warning is not in an alert');
    await u.click(within(warning).getByRole('button', { name: 'Reload' }));
    await waitFor(() => {
      expect(screen.getByRole('textbox', { name: 'Title' })).toHaveValue('Renamed by another tab');
    });
    await expectNoAxeViolations();
  });

  it("a request that isn't a draft (or isn't yours) can't be edited", async () => {
    formData();
    detail({ ...draft(), status: 'PendingApproval' });
    renderApp('/requests/r-draft/edit', signedIn());

    expect(await screen.findByRole('heading', { name: "This request can't be edited" })).toBeInTheDocument();
  });

  it('the creator of a draft finds Edit on its page', async () => {
    formData();
    detail(draft(), [draftLine]);
    renderApp('/requests/r-draft', signedIn());

    expect(await screen.findByRole('link', { name: 'Edit' })).toHaveAttribute('href', '/requests/r-draft/edit');
  });
});
