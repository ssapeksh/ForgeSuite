// Automated accessibility checks (P6-6 decision 1a): axe-core, the engine behind vitest-axe and jest-axe, with a small
// helper instead of a matcher library. Dev-only: nothing here ships.
import { act } from '@testing-library/react';
import axe from 'axe-core';
import { expect } from 'vitest';

/** The WCAG success criteria axe can test, levels A and AA (2.0 to 2.2). Best-practice rules (e.g. `region`) stay out. */
const wcagAA = ['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'];

// axe measures icon fonts with a <canvas>; jsdom has none and prints "Not implemented" for every check. Saying "no 2D
// context" is the honest answer, and axe handles it.
HTMLCanvasElement.prototype.getContext = () => null;

/**
 * Fails with one readable line per problem (rule, impact, what to fix, where) when axe finds WCAG A/AA violations in the
 * page as it is now. Checks the whole document by default, because dialogs, menus and snackbars render in portals
 * outside the component under test.
 *
 * Runs inside act(): axe takes a moment, and React updates that land meanwhile (a query settling, a transition ending)
 * would otherwise warn "not wrapped in act" and fail the test for a reason that has nothing to do with accessibility.
 *
 * jsdom has no layout or paint, so `color-contrast` can't be computed here: it's off, and contrast is on the manual
 * checklist (frontend README).
 */
export async function expectNoAxeViolations(context: Element = document.body): Promise<void> {
  let results: axe.AxeResults | undefined;
  await act(async () => {
    results = await axe.run(context, {
      runOnly: { type: 'tag', values: wcagAA },
      resultTypes: ['violations'],
      rules: { 'color-contrast': { enabled: false } },
    });
  });
  const violations = results?.violations ?? [];
  const report = violations
    .map(
      (v) =>
        `${v.id} (${v.impact ?? 'unknown'}): ${v.help}\n` +
        v.nodes
          .map(
            (n) => `    at ${n.html.slice(0, 160)}\n       ${n.failureSummary?.split('\n').slice(1).join(' ') ?? ''}`,
          )
          .join('\n'),
    )
    .join('\n');
  expect(violations.length, `Accessibility problems:\n${report}`).toBe(0);
}
