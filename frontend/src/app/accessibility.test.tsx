import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { sampleOrg, serveOrg } from '../test/organisation';
import { fakeAuth, renderApp } from '../test/render';
import { api, makeMe, server } from '../test/server';
import { adaUser, dan, eve, makeAssignment, pat, serveCore } from '../test/users';

// P6-6 (decisions 3a and 4a): page titles, focus after navigation, and the keyboard contract of the shared patterns
// (skip link, top-bar menus, dialogs). axe checks per page live in each feature's tests.

const signedIn = () => fakeAuth({ isAuthenticated: true, name: 'Ada Admin' });

beforeAll(async () => {
  await import('../features/admin/users');
  await import('../features/admin/organisation');
});

function openUsers(path = '/admin/users') {
  serveCore({
    users: [adaUser, dan, eve, pat],
    assignments: [makeAssignment({ id: 112, userId: 'u-dan', positionId: 12, isPrimary: true })],
  });
  const view = renderApp(path, signedIn());
  return { ...view, user: userEvent.setup() };
}

const main = () => screen.getByRole('main');

describe('page titles (WCAG 2.4.2)', () => {
  it('each page names itself; a detail page uses its own name, and leaving it gives the list its title back', async () => {
    const { user } = openUsers();
    await screen.findByRole('grid', { name: 'Users' });
    expect(document.title).toBe('Users · ForgeSuite');

    await user.click(await screen.findByText('Dan Finance'));
    await screen.findByRole('heading', { level: 1, name: 'Dan Finance' });
    await waitFor(() => {
      expect(document.title).toBe('Dan Finance · ForgeSuite');
    });

    await user.click(screen.getByRole('link', { name: /All users/ }));
    await waitFor(() => {
      expect(document.title).toBe('Users · ForgeSuite');
    });
  });

  it('"no access" and "not found" say so in the title too', async () => {
    server.use(http.get(api('/api/users/me'), () => HttpResponse.json(makeMe({ roles: ['Requester'] }))));
    renderApp('/admin/users', signedIn());
    await screen.findByRole('heading', { name: "You don't have access to this page" });
    await waitFor(() => {
      expect(document.title).toBe('No access · ForgeSuite');
    });
  });

  it('an unknown address', async () => {
    renderApp('/no/such/page');
    await screen.findByRole('heading', { name: 'Page not found' });
    await waitFor(() => {
      expect(document.title).toBe('Page not found · ForgeSuite');
    });
  });
});

describe('focus', () => {
  it('stays where the browser put it on the first load, and moves to the page after a change of page', async () => {
    const { user } = openUsers();
    await screen.findByRole('grid', { name: 'Users' });
    expect(main()).not.toHaveFocus();

    await user.click(await screen.findByText('Dan Finance'));
    await screen.findByRole('heading', { level: 1, name: 'Dan Finance' });

    expect(main()).toHaveFocus(); // a screen reader now reads the new page
  });

  it('tabs and filters (the search part of the address) leave focus on the control that changed them', async () => {
    const { user, router } = openUsers();
    await screen.findByRole('grid', { name: 'Users' });

    await user.click(screen.getByRole('tab', { name: 'Deactivated' }));

    expect(router.state.location.search).toBe('?tab=deactivated');
    expect(screen.getByRole('tab', { name: 'Deactivated' })).toHaveFocus();
  });

  it('the skip link is the first thing Tab reaches, and it moves focus to the page', async () => {
    const { user } = openUsers();
    await screen.findByRole('grid', { name: 'Users' });

    await user.tab();
    expect(screen.getByRole('link', { name: 'Skip to content' })).toHaveFocus();
    await user.keyboard('{Enter}');

    expect(main()).toHaveFocus();
  });
});

describe('the keyboard contract', () => {
  it('a top-bar menu opens with Enter on its first item, moves with the arrows, and Escape gives focus back to its button', async () => {
    const { user } = openUsers();
    const button = await screen.findByRole('button', { name: /^Admin, / });

    button.focus();
    await user.keyboard('{Enter}');
    const menu = await screen.findByRole('menu');
    expect(within(menu).getAllByRole('menuitem')[0]).toHaveFocus();
    await user.keyboard('{ArrowDown}');
    expect(within(menu).getByRole('menuitem', { name: 'Users' })).toHaveFocus();
    await user.keyboard('{Escape}');

    await waitFor(() => {
      expect(screen.queryByRole('menu')).toBeNull();
    });
    expect(button).toHaveFocus();
  });

  it('a dialog takes focus when it opens, and Escape closes it and gives focus back to what opened it', async () => {
    serveOrg(sampleOrg());
    renderApp('/admin/organisation', signedIn());
    const user = userEvent.setup();
    const opener = await screen.findByRole('button', { name: 'New department' });

    opener.focus();
    await user.keyboard('{Enter}');
    const dialog = await screen.findByRole('dialog', { name: 'New department' });
    expect(within(dialog).getByRole('textbox', { name: /Code/ })).toHaveFocus();
    await user.keyboard('{Escape}');

    await waitFor(() => {
      expect(screen.queryByRole('dialog')).toBeNull();
    });
    expect(opener).toHaveFocus();
  });
});
