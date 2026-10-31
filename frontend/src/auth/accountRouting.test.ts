import { paths, routeForStatus } from './accountRouting';

describe('routeForStatus', () => {
  it.each([
    ['Active', paths.dashboard],
    ['Pending', paths.awaitingApproval],
    ['Rejected', paths.accountClosed],
    ['Deactivated', paths.accountClosed],
  ] as const)('sends %s accounts to %s', (status, expected) => {
    expect(routeForStatus(status)).toBe(expected);
  });

  it('fails closed: an unknown or missing status is never let in', () => {
    expect(routeForStatus(undefined)).toBe(paths.accountClosed);
    expect(routeForStatus('Suspended' as never)).toBe(paths.accountClosed);
  });
});
