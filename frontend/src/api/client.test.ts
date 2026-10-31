import { http, HttpResponse } from 'msw';
import { config } from '../config';
import { api, makeMe, server } from '../test/server';
import { createApiClient, ifMatch, unwrap, unwrapWithETag } from './client';
import { ApiError } from './problem';

describe('createApiClient', () => {
  it('sends the current access token as a bearer token', async () => {
    let authorization: string | null = null;
    server.use(
      http.get(api('/api/users/me'), ({ request }) => {
        authorization = request.headers.get('Authorization');
        return HttpResponse.json(makeMe());
      }),
    );

    await unwrap(createApiClient(config.apiBaseUrl, () => 'abc.def.ghi').GET('/api/users/me'));

    expect(authorization).toBe('Bearer abc.def.ghi');
  });

  it('reads the token on every request, so a renewed token is used straight away', async () => {
    const seen: (string | null)[] = [];
    server.use(
      http.get(api('/api/users/me'), ({ request }) => {
        seen.push(request.headers.get('Authorization'));
        return HttpResponse.json(makeMe());
      }),
    );
    let token: string | undefined = undefined;
    const client = createApiClient(config.apiBaseUrl, () => token);

    await unwrap(client.GET('/api/users/me'));
    token = 'renewed';
    await unwrap(client.GET('/api/users/me'));

    expect(seen).toEqual([null, 'Bearer renewed']);
  });
});

describe('unwrap', () => {
  it('turns an error status into an ApiError carrying the ProblemDetails', async () => {
    server.use(
      http.get(api('/api/users/me'), () =>
        HttpResponse.json({ title: 'Forbidden', status: 403, code: 'user.not_active' }, { status: 403 }),
      ),
    );

    const failure = unwrap(createApiClient(config.apiBaseUrl, () => 't').GET('/api/users/me'));

    await expect(failure).rejects.toBeInstanceOf(ApiError);
    await expect(failure).rejects.toMatchObject({ status: 403, code: 'user.not_active' });
  });
});

describe('ETag and If-Match (ADR-004)', () => {
  it('returns the ETag of a single resource, and sends it back as If-Match', async () => {
    let ifMatchSent: string | null = null;
    server.use(
      http.get(api('/api/users/:id'), () => HttpResponse.json({ id: 'u1' }, { headers: { ETag: '"v1"' } })),
      http.post(api('/api/users/:id/approve'), ({ request }) => {
        ifMatchSent = request.headers.get('If-Match');
        return HttpResponse.json({ id: 'u1' }, { headers: { ETag: '"v2"' } });
      }),
    );
    const client = createApiClient(config.apiBaseUrl, () => 't');

    const { etag } = await unwrapWithETag(client.GET('/api/users/{id}', { params: { path: { id: 'u1' } } }));
    const approved = await unwrapWithETag(
      client.POST('/api/users/{id}/approve', { params: { path: { id: 'u1' } }, headers: ifMatch(etag ?? '') }),
    );

    expect(etag).toBe('"v1"');
    expect(ifMatchSent).toBe('"v1"');
    expect(approved.etag).toBe('"v2"');
  });
});
