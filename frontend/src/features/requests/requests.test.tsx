import { expectNoAxeViolations } from '../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeAll, describe, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import { paged, recording, signedInAs } from '../../test/inventory';
import { fakeAuth, renderApp } from '../../test/render';
import { api, makeMe, makeRequest, problem, server } from '../../test/server';
import { availableRequestActions } from './actions';

const signedIn = () => fakeAuth({ isAuthenticated: true });

// The pages are a lazy chunk with the data grid; load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});
const user = () => userEvent.setup({ delay: null });

// Alice raises requests; Bob holds the Team Lead position (20) that approves them.
const alice = makeMe();
const bob = makeMe({
  id: '7d1c1b8e-0000-4000-8000-0000000000b0',
  displayName: 'Bob Lead',
  assignments: [
    {
      assignmentId: 2,
      positionId: 20,
      positionTitle: 'Team Lead',
      departmentId: 2,
      departmentName: 'Finance',
      isPrimary: true,
    },
  ],
});

const pendingStep: Schemas['ApprovalStepDto'] = {
  stepNumber: 1,
  name: 'Manager approval',
  approverPositionId: 20,
  approverPositionTitle: 'Team Lead',
  status: 'Pending',
  decidedBy: null,
  decidedByName: null,
  decidedAtUtc: null,
  note: null,
  comment: null,
};

const pending = (overrides: Partial<Schemas['RequestResponseDto']> = {}) =>
  makeRequest({
    title: 'Parts for line 3',
    status: 'PendingApproval',
    requestTypeCode: 'STOCK',
    createdBy: alice.id,
    createdByName: 'Alice Requester',
    submittedAtUtc: '2026-11-10T09:30:00Z',
    approvalSteps: [pendingStep],
    eTag: '"v1"',
    ...overrides,
  });

const lines: Schemas['RequestLineDto'][] = [
  {
    lineNumber: 1,
    productId: 'p-1',
    sku: 'BLT-M8',
    productName: 'M8 bolt',
    unitCode: 'EA',
    productIsActive: true,
    warehouseId: 'w-1',
    warehouseCode: 'WH-PUN',
    warehouseName: 'Pune',
    warehouseIsActive: true,
    quantity: 6,
    reservationId: null,
  },
];

/** The detail page's three reads. */
function detail(request: Schemas['RequestResponseDto'], requestLines: Schemas['RequestLineDto'][] = []) {
  const base = `/api/requests/${request.id}`;
  server.use(
    http.get(api(base), () => HttpResponse.json(request, { headers: { ETag: request.eTag } })),
    http.get(api(`${base}/lines`), () => HttpResponse.json(requestLines)),
    http.get(api(`${base}/history`), () =>
      HttpResponse.json([
        {
          action: 'Created',
          fromStatus: null,
          toStatus: 'Draft',
          stepNumber: null,
          actorId: alice.id,
          actorName: 'Alice Requester',
          comment: null,
          details: null,
          occurredAtUtc: request.createdAtUtc,
        },
      ]),
    ),
  );
}

/** Records one POST: the If-Match it carried and its body. */
function capturePost(path: string, reply: () => Response) {
  const sent: { ifMatch: string | null; body: unknown }[] = [];
  server.use(
    http.post(api(path), async ({ request }) => {
      const text = await request.text();
      sent.push({ ifMatch: request.headers.get('If-Match'), body: text ? (JSON.parse(text) as unknown) : null });
      return reply();
    }),
  );
  return sent;
}

describe('which buttons a request shows', () => {
  it('submit for the creator of a draft; approve and reject for the holder of the current step, never the creator', () => {
    const draft = makeRequest({ createdBy: alice.id });
    expect(availableRequestActions(draft, alice)).toEqual(['edit', 'submit']);
    expect(availableRequestActions(draft, bob)).toEqual([]);

    expect(availableRequestActions(pending(), bob)).toEqual(['approve', 'reject']);
    expect(availableRequestActions(pending(), alice)).toEqual([]); // she raised it
    expect(availableRequestActions(pending({ createdBy: bob.id }), bob)).toEqual([]); // even holding the position
    expect(availableRequestActions(pending({ status: 'Approved' }), bob)).toEqual([]);
    expect(availableRequestActions(pending(), undefined)).toEqual([]);
  });
});

describe('the request list', () => {
  it('shows requests with names, and keeps the view and status in the URL and the API call', async () => {
    signedInAs(alice);
    const calls = recording('/api/requests', () => paged([pending()]));
    renderApp('/requests', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Requests' });
    expect(await within(grid).findByText('Parts for line 3')).toBeInTheDocument();
    expect(within(grid).getByText('Alice Requester')).toBeInTheDocument();
    expect(within(grid).getByText('Team Lead')).toBeInTheDocument(); // who it waits for

    await user().click(screen.getByRole('tab', { name: 'Mine' }));
    await waitFor(() => {
      expect(calls.at(-1)?.get('createdByMe')).toBe('true');
    });

    await user().click(screen.getByRole('combobox', { name: 'Status' }));
    await user().click(await screen.findByRole('option', { name: 'Approved' }));
    await waitFor(() => {
      expect(calls.at(-1)?.get('status')).toBe('Approved');
    });
    expect(calls.at(-1)?.get('createdByMe')).toBe('true');
    // Sent is not answered: check the page once the grid's loading bar is gone, not mid-fetch (ISSUE-114).
    await waitFor(() => {
      expect(within(grid).queryByRole('progressbar')).not.toBeInTheDocument();
    });
    await expectNoAxeViolations();
  });

  it('"Waiting for me" asks the approvals endpoint, without a status filter, also when a link opens it', async () => {
    signedInAs(bob);
    const listCalls = recording('/api/requests', () => paged([]));
    const awaitingCalls = recording('/api/requests/awaiting-my-approval', () => paged([pending()]));
    renderApp('/requests?view=awaiting&status=Draft', signedIn());

    expect(await screen.findByRole('tab', { name: 'Waiting for me', selected: true })).toBeInTheDocument();
    expect(await screen.findByText('Parts for line 3')).toBeInTheDocument();
    expect(awaitingCalls).toHaveLength(1);
    expect(listCalls).toHaveLength(0);
    expect(screen.queryByRole('combobox', { name: 'Status' })).not.toBeInTheDocument();
  });
});

describe('a request', () => {
  it('shows its approval route, its lines and its history, by name; a stranger to it gets no buttons', async () => {
    signedInAs(makeMe({ id: '7d1c1b8e-0000-4000-8000-0000000000c0', assignments: [] }));
    const request = pending();
    detail(request, lines);
    renderApp(`/requests/${request.id}`, signedIn());

    expect(await screen.findByRole('heading', { name: 'Parts for line 3' })).toBeInTheDocument();
    expect(screen.getByText(/Raised by Alice Requester/)).toBeInTheDocument();
    const steps = screen.getByRole('list', { name: 'Approval steps' });
    expect(within(steps).getByText('1. Manager approval · Team Lead · Waiting for a decision')).toBeInTheDocument();
    const table = await screen.findByRole('table', { name: 'Lines' });
    expect(within(table).getByText(/BLT-M8/)).toBeInTheDocument();
    expect(within(table).getByText('Not yet')).toBeInTheDocument();
    const history = await screen.findByRole('list', { name: 'History' });
    expect(within(history).getByText(/Alice Requester/)).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
    await expectNoAxeViolations();
  });

  it('a creator submits their draft, with its version', async () => {
    signedInAs(alice);
    const draft = makeRequest({ createdBy: alice.id, eTag: '"d1"' });
    detail(draft);
    const sent = capturePost(`/api/requests/${draft.id}/submit`, () =>
      HttpResponse.json({ ...draft, status: 'PendingApproval' }),
    );
    renderApp(`/requests/${draft.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Submit for approval' }));

    expect(await screen.findByText('Submitted for approval.')).toBeInTheDocument();
    expect(sent).toEqual([{ ifMatch: '"d1"', body: null }]);
  });

  it('the approver approves with an optional comment and the version they saw', async () => {
    signedInAs(bob);
    const request = pending();
    detail(request);
    const sent = capturePost(`/api/requests/${request.id}/approve`, () =>
      HttpResponse.json({ ...request, status: 'Approved' }),
    );
    renderApp(`/requests/${request.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Approve' }));
    const dialog = await screen.findByRole('dialog', { name: 'Approve the request' });
    await user().type(within(dialog).getByRole('textbox', { name: 'Comment (optional)' }), 'Go ahead');
    await user().click(within(dialog).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText('Approved.')).toBeInTheDocument();
    expect(sent).toEqual([{ ifMatch: '"v1"', body: { comment: 'Go ahead' } }]);
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
  });

  it('a rejection needs a reason', async () => {
    signedInAs(bob);
    const request = pending();
    detail(request);
    const sent = capturePost(`/api/requests/${request.id}/reject`, () =>
      HttpResponse.json({ ...request, status: 'Rejected' }),
    );
    renderApp(`/requests/${request.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Reject' }));
    const dialog = await screen.findByRole('dialog', { name: 'Reject the request' });
    const reject = within(dialog).getByRole('button', { name: 'Reject' });
    expect(reject).toBeDisabled();
    await user().type(within(dialog).getByRole('textbox', { name: /Why are you rejecting it/ }), '   ');
    expect(reject).toBeDisabled(); // spaces aren't a reason
    await user().type(within(dialog).getByRole('textbox', { name: /Why are you rejecting it/ }), 'Not this quarter');
    await user().click(reject);

    expect(await screen.findByText('Rejected.')).toBeInTheDocument();
    expect(sent).toEqual([{ ifMatch: '"v1"', body: { comment: 'Not this quarter' } }]);
  });

  it('a decision on an old version closes the dialog, says so, and shows the request as it is now', async () => {
    signedInAs(bob);
    const request = pending();
    detail(request);
    capturePost(`/api/requests/${request.id}/approve`, () => {
      detail({ ...request, status: 'Rejected', approvalSteps: [{ ...pendingStep, status: 'Rejected' }], eTag: '"v2"' });
      return problem(412, 'concurrency.stale');
    });
    renderApp(`/requests/${request.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Approve' }));
    await user().click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText(/Someone else changed this request/)).toBeInTheDocument();
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
    expect(await screen.findByText('Rejected')).toBeInTheDocument(); // reloaded
    expect(screen.queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument();
  });

  it('a shortage keeps the dialog open with the short lines and the incident it became', async () => {
    signedInAs(bob);
    const request = pending();
    detail(request, lines);
    capturePost(`/api/requests/${request.id}/approve`, () =>
      HttpResponse.json(
        {
          status: 409,
          code: 'request.stock_unavailable',
          detail: 'Not enough stock…',
          shortages: [
            {
              lineNumber: 1,
              productId: 'p-1',
              sku: 'BLT-M8',
              warehouseId: 'w-1',
              warehouseCode: 'WH-PUN',
              requested: 6,
              available: 2,
              reason: 'short',
            },
          ],
          incident: { id: 'inc-42', number: 'INC-1042', created: true },
        },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp(`/requests/${request.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Approve' }));
    const dialog = await screen.findByRole('dialog', { name: 'Approve the request' });
    await user().click(within(dialog).getByRole('button', { name: 'Approve' }));

    const shortLines = await within(dialog).findByRole('table', { name: 'Short lines' });
    const [, row] = within(shortLines).getAllByRole('row'); // [header, line 1]
    if (!row) throw new Error('No line in the shortage table');
    expect(within(row).getByText('BLT-M8')).toBeInTheDocument();
    expect(within(row).getByText('WH-PUN')).toBeInTheDocument();
    expect(within(row).getByText('6')).toBeInTheDocument();
    expect(within(row).getByText('2')).toBeInTheDocument();
    expect(within(dialog).getByText(/Reported to support as/)).toBeInTheDocument();
    expect(within(dialog).getByRole('link', { name: 'INC-1042' })).toHaveAttribute('href', '/incidents/inc-42');
    expect(within(dialog).queryByRole('button', { name: 'Approve' })).not.toBeInTheDocument(); // nothing to retry here

    await user().click(within(dialog).getByRole('button', { name: 'Close' }));
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    });
    await expectNoAxeViolations();
  });

  it('says so when the shortage could not be reported', async () => {
    signedInAs(bob);
    const request = pending();
    detail(request, lines);
    capturePost(`/api/requests/${request.id}/approve`, () =>
      HttpResponse.json(
        { status: 409, code: 'request.stock_unavailable', shortages: [], incident: null },
        { status: 409, headers: { 'Content-Type': 'application/problem+json' } },
      ),
    );
    renderApp(`/requests/${request.id}`, signedIn());

    await user().click(await screen.findByRole('button', { name: 'Approve' }));
    await user().click(within(await screen.findByRole('dialog')).getByRole('button', { name: 'Approve' }));

    expect(await screen.findByText(/couldn't be reported to support just now/)).toBeInTheDocument();
  });

  it('one you may not see looks like one that does not exist', async () => {
    signedInAs(alice);
    server.use(http.get(api('/api/requests/missing'), () => problem(404, 'request.not_found')));
    renderApp('/requests/missing', signedIn());

    expect(await screen.findByRole('heading', { name: 'Request not found' })).toBeInTheDocument();
    await expectNoAxeViolations();
  });
});
