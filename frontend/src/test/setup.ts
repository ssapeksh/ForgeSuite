import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { server } from './server';

// findBy*/waitFor give up after 3 s instead of 1 s: under parallel load a lazy page or a debounced search can need
// more than a second to appear (ISSUE-039, ISSUE-048). A missing element still fails, just a little later.
configure({ asyncUtilTimeout: 3_000 });

/** Requests no handler answered during the current test. */
const unhandled: string[] = [];

function describeFrame(frame: { protocol: string; data: unknown }): string {
  const data = frame.data as { request?: Request } | undefined;
  return data?.request ? `${data.request.method} ${data.request.url}` : `${frame.protocol} frame`;
}

/** console.error / console.warn calls during the current test (React, MUI and MSW report problems there). */
const consoleProblems: string[] = [];

// MSW's 'error' strategy only makes the fetch reject and logs; the test would still pass (ISSUE-037). Record each
// unhandled request instead, and fail the test that made it in afterEach: no silent calls to a network.
// Vitest 5 also hides console output of passing tests, so a warning would go unseen: fail on those too.
beforeEach(() => {
  for (const level of ['error', 'warn'] as const) {
    vi.spyOn(console, level).mockImplementation((...args: unknown[]) => {
      consoleProblems.push(`console.${level}: ${args.map(String).join(' ')}`);
    });
  }
});
beforeAll(() => {
  server.listen({
    onUnhandledFrame: ({ frame, defaults }) => {
      unhandled.push(describeFrame(frame));
      defaults.error();
    },
  });
});
afterEach(() => {
  cleanup();
  server.resetHandlers();
  sessionStorage.clear();
  const missed = unhandled.splice(0);
  if (missed.length > 0) throw new Error(`Requests without an MSW handler:\n  ${missed.join('\n  ')}`);
  const logged = consoleProblems.splice(0);
  if (logged.length > 0) throw new Error(`Unexpected console output:\n  ${logged.join('\n  ')}`);
});
afterAll(() => {
  server.close();
});
