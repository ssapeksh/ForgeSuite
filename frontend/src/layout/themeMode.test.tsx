import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import initScript from '../../public/color-scheme-init.js?raw';
import { colorSchemeAttribute, modeStorageKey } from '../app/theme';
import { expectNoAxeViolations } from '../test/axe';
import { renderApp } from '../test/render';

// UI-2 (ADR-022): Light / Dark / Match system, kept in this browser, applied before first paint by a static script.

const html = document.documentElement;

afterEach(() => {
  localStorage.clear();
  html.removeAttribute(colorSchemeAttribute);
});

async function openThemeMenu() {
  const user = userEvent.setup();
  renderApp('/');
  await user.click(await screen.findByRole('button', { name: /^Theme: / }));
  return { user, menu: await screen.findByRole('menu') };
}

describe('the theme toggle', () => {
  it('starts on Match system, and the menu says which choice is on', async () => {
    const { menu } = await openThemeMenu();

    const options = within(menu).getAllByRole('menuitemradio');
    expect(options.map((o) => o.textContent)).toEqual(['Light', 'Dark', 'Match system']);
    expect(within(menu).getByRole('menuitemradio', { name: 'Match system' })).toHaveAttribute('aria-checked', 'true');
    expect(within(menu).getByRole('menuitemradio', { name: 'Dark' })).toHaveAttribute('aria-checked', 'false');
    await expectNoAxeViolations();
  });

  it('choosing Dark switches the page, remembers it in this browser and names the button after it', async () => {
    const { user, menu } = await openThemeMenu();

    await user.click(within(menu).getByRole('menuitemradio', { name: 'Dark' }));

    await waitFor(() => {
      expect(html).toHaveAttribute(colorSchemeAttribute, 'dark');
    });
    expect(localStorage.getItem(modeStorageKey)).toBe('dark');
    expect(screen.getByRole('button', { name: 'Theme: Dark' })).toBeInTheDocument();
    expect(screen.queryByRole('menu')).not.toBeInTheDocument();
  });

  it('works from the keyboard: Enter opens on the current choice, arrows move, Enter picks', async () => {
    const user = userEvent.setup();
    renderApp('/');
    const button = await screen.findByRole('button', { name: 'Theme: Match system' });
    button.focus();

    await user.keyboard('{Enter}');
    const menu = await screen.findByRole('menu');
    await waitFor(() => {
      expect(within(menu).getByRole('menuitemradio', { name: 'Match system' })).toHaveFocus();
    });
    await user.keyboard('{ArrowUp}{ArrowUp}{Enter}');

    await waitFor(() => {
      expect(html).toHaveAttribute(colorSchemeAttribute, 'light');
    });
    expect(localStorage.getItem(modeStorageKey)).toBe('light');
    expect(screen.getByRole('button', { name: 'Theme: Light' })).toHaveFocus();
  });

  it('a saved choice is used on the next visit', async () => {
    localStorage.setItem(modeStorageKey, 'dark');
    renderApp('/');

    expect(await screen.findByRole('button', { name: 'Theme: Dark' })).toBeInTheDocument();
    await waitFor(() => {
      expect(html).toHaveAttribute(colorSchemeAttribute, 'dark');
    });
  });
});

describe('the before-first-paint script (public/color-scheme-init.js)', () => {
  const source = initScript;
  const run = () => {
    // eslint-disable-next-line @typescript-eslint/no-implied-eval -- runs our own static file, as the browser would
    (new Function(source) as () => void)();
  };
  const prefersDark = (matches: boolean) =>
    vi
      .spyOn(window, 'matchMedia')
      .mockImplementation((query: string) => ({ matches, media: query }) as unknown as MediaQueryList);

  beforeAll(() => {
    // jsdom has no matchMedia; give it one the tests can steer (spied on per test, restored after each).
    Object.defineProperty(window, 'matchMedia', {
      configurable: true,
      writable: true,
      value: (query: string) => ({ matches: false, media: query }),
    });
  });

  it('uses the same attribute and storage key as the theme', () => {
    expect(source).toContain(`'${colorSchemeAttribute}'`);
    expect(source).toContain(`'${modeStorageKey}'`);
  });

  it('applies a saved choice, whatever the system prefers', () => {
    prefersDark(true);
    localStorage.setItem(modeStorageKey, 'light');
    run();
    expect(html).toHaveAttribute(colorSchemeAttribute, 'light');
  });

  it('follows the system when nothing is saved (or System is saved)', () => {
    prefersDark(true);
    run();
    expect(html).toHaveAttribute(colorSchemeAttribute, 'dark');

    prefersDark(false);
    localStorage.setItem(modeStorageKey, 'system');
    run();
    expect(html).toHaveAttribute(colorSchemeAttribute, 'light');
  });

  it("does nothing and doesn't throw when storage is blocked", () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new DOMException('blocked', 'SecurityError');
    });
    expect(run).not.toThrow();
    expect(html).not.toHaveAttribute(colorSchemeAttribute);
  });
});
