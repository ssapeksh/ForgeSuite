import { expectNoAxeViolations } from '../../test/axe';
import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { beforeAll, describe, expect, it } from 'vitest';
import type { Schemas } from '../../api/client';
import { heidi, makeIncident, reporter } from '../../test/incidents';
import { paged, recording, signedInAs } from '../../test/inventory';
import { fakeAuth, renderApp } from '../../test/render';
import { api, problem, server } from '../../test/server';

const signedIn = () => fakeAuth({ isAuthenticated: true });

// The pages are a lazy chunk with the data grid; load it once so tests measure the pages, not the import (ISSUE-039).
beforeAll(async () => {
  await import('.');
});
const user = () => userEvent.setup({ delay: null });

const categories: Schemas['IncidentCategoryDto'][] = [
  { id: 1, code: 'APP', name: 'Application', isActive: true },
  { id: 4, code: 'SEC', name: 'Security', isActive: true },
];

/** The detail page's five reads: the incident and its four histories (empty unless given). */
function detail(incident: Schemas['IncidentDto'], comments: Schemas['IncidentCommentDto'][] = []) {
  const base = `/api/incidents/${incident.id}`;
  server.use(
    http.get(api(base), () => HttpResponse.json(incident, { headers: { ETag: incident.eTag } })),
    http.get(api(`${base}/history`), () =>
      HttpResponse.json([
        {
          fromStatus: null,
          toStatus: 'New',
          actorId: reporter.id,
          actorName: 'Alice',
          note: 'Reported',
          occurredAtUtc: incident.createdAtUtc,
        },
      ]),
    ),
    http.get(api(`${base}/assignments`), () => HttpResponse.json([])),
    http.get(api(`${base}/escalations`), () => HttpResponse.json([])),
    http.get(api(`${base}/comments`), () => HttpResponse.json(comments)),
    http.get(api('/api/incident-categories'), () => HttpResponse.json(categories)),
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

describe('the incident list', () => {
  it('shows incidents with their SLA, and keeps the chosen view in the URL and the API call', async () => {
    signedInAs(heidi);
    const calls = recording('/api/incidents', () => paged([makeIncident({ assigneeName: null })]));
    renderApp('/incidents', signedIn());

    const grid = await screen.findByRole('grid', { name: 'Incidents' });
    expect(await within(grid).findByText('INC-1001')).toBeInTheDocument();
    expect(within(grid).getByText(/On track \(response\)/)).toBeInTheDocument();
    expect(within(grid).getByText('Unassigned')).toBeInTheDocument();

    await user().click(screen.getByRole('tab', { name: 'Assigned to me' }));

    await waitFor(() => {
      expect(calls.at(-1)?.get('assignedToMe')).toBe('true');
    });
    expect(screen.getByRole('tab', { name: 'Assigned to me' })).toHaveAttribute('aria-selected', 'true');
    // Sent is not answered: check the page once the grid's loading bar is gone, not mid-fetch (ISSUE-114).
    await waitFor(() => {
      expect(within(grid).queryByRole('progressbar')).not.toBeInTheDocument();
    });
    await expectNoAxeViolations();
  });

  it('opens on the view a link (or a reload) asks for', async () => {
    signedInAs(heidi);
    const calls = recording('/api/incidents', () => paged([]));
    renderApp('/incidents?view=overdue&priority=P1Critical', signedIn());

    expect(await screen.findByRole('tab', { name: 'Overdue', selected: true })).toBeInTheDocument();
    await waitFor(() => {
      expect([calls.at(-1)?.get('overdue'), calls.at(-1)?.get('priority')]).toEqual(['true', 'P1Critical']);
    });
  });

  it('reports an incident: checks the fields, sends P3 by default, then opens it', async () => {
    signedInAs(reporter);
    recording('/api/incidents', () => paged([]));
    const reported = makeIncident({ id: 'inc-new', number: 'INC-1002', priority: 'P3Medium' });
    detail(reported);
    const sent = capturePost('/api/incidents', () => HttpResponse.json(reported, { status: 201 }));
    renderApp('/incidents', signedIn());
    const u = user();

    await u.click(await screen.findByRole('button', { name: 'Report an incident' }));
    const dialog = await screen.findByRole('dialog', { name: 'Report an incident' });
    await u.click(within(dialog).getByRole('button', { name: 'Report' }));
    expect(await within(dialog).findByText('At least 3 characters.')).toBeInTheDocument();
    expect(sent).toHaveLength(0);

    await u.type(within(dialog).getByLabelText(/What's wrong/), 'VPN drops every hour');
    await u.type(within(dialog).getByLabelText(/Details/), 'Since this morning.');
    await u.click(within(dialog).getByLabelText(/Category/));
    await u.click(await screen.findByRole('option', { name: 'Application' }));
    await u.click(within(dialog).getByRole('button', { name: 'Report' }));

    expect(await screen.findByRole('heading', { name: 'INC-1002 · Checkout is down' })).toBeInTheDocument();
    expect(sent[0]?.body).toEqual({
      title: 'VPN drops every hour',
      description: 'Since this morning.',
      categoryId: 1,
      priority: 'P3Medium',
    });
  });
});

describe('one incident', () => {
  it('lets support assign it, sending the ETag as If-Match', async () => {
    signedInAs(heidi);
    const incident = makeIncident();
    detail(incident);
    server.use(
      http.get(api('/api/incidents/assignees'), () =>
        HttpResponse.json([{ userId: heidi.id, displayName: 'Heidi', positionTitles: ['Support Engineer'] }]),
      ),
    );
    const sent = capturePost(`/api/incidents/${incident.id}/assign`, () =>
      HttpResponse.json(
        makeIncident({ status: 'Assigned', assigneeId: heidi.id, assigneeName: 'Heidi', eTag: '"v2"' }),
      ),
    );
    renderApp(`/incidents/${incident.id}`, signedIn());
    const u = user();

    await u.click(await screen.findByRole('button', { name: 'Assign' }));
    const dialog = await screen.findByRole('dialog', { name: 'Assign the incident' });
    await u.click(await within(dialog).findByRole('button', { name: 'Choose me' }));
    await u.click(within(dialog).getByRole('button', { name: 'Assign' }));

    expect(await screen.findByText('The incident is assigned.')).toBeInTheDocument();
    expect(sent).toEqual([{ ifMatch: '"v1"', body: { assigneeId: heidi.id } }]);
  });

  it('explains a stale incident (412) instead of failing', async () => {
    signedInAs(heidi);
    const incident = makeIncident();
    detail(incident);
    server.use(
      http.get(api('/api/incidents/assignees'), () =>
        HttpResponse.json([{ userId: heidi.id, displayName: 'Heidi', positionTitles: ['Support Engineer'] }]),
      ),
    );
    capturePost(`/api/incidents/${incident.id}/assign`, () => problem(412, 'concurrency.stale'));
    renderApp(`/incidents/${incident.id}`, signedIn());
    const u = user();

    await u.click(await screen.findByRole('button', { name: 'Assign' }));
    const dialog = await screen.findByRole('dialog', { name: 'Assign the incident' });
    await u.click(await within(dialog).findByRole('button', { name: 'Choose me' }));
    await u.click(within(dialog).getByRole('button', { name: 'Assign' }));

    expect(await screen.findByText(/Someone else changed this incident/)).toBeInTheDocument();
    expect(screen.queryByRole('dialog', { name: 'Assign the incident' })).not.toBeInTheDocument();
  });

  it('gives the reporter only what the reporter may do: comment, then reopen or close once resolved', async () => {
    signedInAs(reporter);
    const resolved = makeIncident({
      status: 'Resolved',
      assigneeId: heidi.id,
      assigneeName: 'Heidi',
      resolvedAtUtc: new Date().toISOString(),
    });
    detail(resolved, [
      {
        id: 1,
        authorId: heidi.id,
        authorName: 'Heidi',
        body: 'Restarted the gateway.',
        createdAtUtc: new Date().toISOString(),
      },
    ]);
    const sent = capturePost(`/api/incidents/${resolved.id}/close`, () =>
      HttpResponse.json({ ...resolved, status: 'Closed' }),
    );
    renderApp(`/incidents/${resolved.id}`, signedIn());

    expect(await screen.findByRole('button', { name: 'Reopen' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Assign/ })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Escalate' })).not.toBeInTheDocument();
    const timeline = await screen.findByRole('list', { name: 'Timeline' });
    expect(within(timeline).getByText('Restarted the gateway.')).toBeInTheDocument();
    expect(within(timeline).getByText('Reported')).toBeInTheDocument();

    await user().click(screen.getByRole('button', { name: 'Close' }));

    expect(await screen.findByText('The incident is closed.')).toBeInTheDocument();
    expect(sent[0]?.ifMatch).toBe('"v1"');
    await expectNoAxeViolations();
  });

  it('shows "not found" for an incident you may not see (404)', async () => {
    signedInAs(reporter);
    server.use(http.get(api('/api/incidents/someone-elses'), () => problem(404, 'incident.not_found', 'Not Found')));
    renderApp('/incidents/someone-elses', signedIn());

    expect(await screen.findByRole('heading', { name: 'Incident not found' })).toBeInTheDocument();
    await expectNoAxeViolations();
  });
});

describe('the incidents menu', () => {
  it('shows the SLA queues to support only', async () => {
    signedInAs(reporter);
    recording('/api/incidents', () => paged([]));
    renderApp('/incidents', signedIn());

    await user().click(await screen.findByRole('button', { name: 'Incidents' }));
    const menu = await screen.findByRole('menu');
    expect(within(menu).getByRole('menuitem', { name: 'Escalated to me' })).toBeInTheDocument();
    expect(within(menu).queryByRole('menuitem', { name: 'Overdue' })).not.toBeInTheDocument();
  });

  it("keeps the queues away from people who aren't support", async () => {
    signedInAs(reporter);
    renderApp('/incidents/overdue', signedIn());

    expect(await screen.findByRole('heading', { name: "You don't have access to this page" })).toBeInTheDocument();
  });
});
