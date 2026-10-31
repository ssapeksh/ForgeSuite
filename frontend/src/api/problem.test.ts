import { ApiError, isNotActive, messageFor, toProblem } from './problem';

describe('toProblem', () => {
  it('keeps a ProblemDetails body, including the ForgeSuite code and extensions', () => {
    const problem = toProblem({ title: 'Not active', status: 403, code: 'user.not_active', accountStatus: 'Pending' });

    expect(problem.code).toBe('user.not_active');
    expect(problem.accountStatus).toBe('Pending');
  });

  it('turns a plain-text body into the detail, and nothing into an empty problem', () => {
    expect(toProblem('Gateway timeout')).toEqual({ detail: 'Gateway timeout' });
    expect(toProblem(undefined)).toEqual({});
    expect(toProblem('')).toEqual({});
  });
});

describe('messageFor', () => {
  it('prefers the stable code over the status', () => {
    const error = new ApiError(409, { code: 'request.no_assignment', title: 'Conflict' });

    expect(messageFor(error)).toMatch(/need a position/);
  });

  it('falls back to the status when the code is unknown', () => {
    expect(messageFor(new ApiError(412, { code: 'something.new' }))).toMatch(/Someone else changed this/);
    expect(messageFor(new ApiError(404, {}))).toMatch(/couldn't find/);
  });

  it('gives server errors a reference people can quote', () => {
    const message = messageFor(new ApiError(500, { traceId: '00-abc-01' }));

    expect(message).toMatch(/on our side/);
    expect(message).toContain('00-abc-01');
  });

  it('uses the API detail for an unmapped 4xx, and explains network failures', () => {
    expect(messageFor(new ApiError(418, { detail: 'I am a teapot' }))).toBe('I am a teapot');
    expect(messageFor(new TypeError('Failed to fetch'))).toMatch(/Can't reach the ForgeSuite API/);
  });
});

describe('isNotActive', () => {
  it('is true only for 403 user.not_active', () => {
    expect(isNotActive(new ApiError(403, { code: 'user.not_active' }))).toBe(true);
    expect(isNotActive(new ApiError(403, { code: 'request.not_your_step' }))).toBe(false);
    expect(isNotActive(new Error('x'))).toBe(false);
  });
});
