import createClient, { type Client, type Middleware } from 'openapi-fetch';
import { ApiError, toProblem } from './problem';
import type { components, paths } from './schema';

export type ApiClient = Client<paths>;
export type Schemas = components['schemas'];

/**
 * A typed client for the ForgeSuite API: every path, parameter and body is checked against the OpenAPI document
 * (src/api/schema.d.ts, `npm run gen:api`). <paramref name="getAccessToken"/> is read on every request, so a renewed
 * token is used as soon as it arrives.
 */
export function createApiClient(baseUrl: string, getAccessToken: () => string | undefined): ApiClient {
  const client = createClient<paths>({ baseUrl });

  const bearer: Middleware = {
    onRequest({ request }) {
      const token = getAccessToken();
      if (token) request.headers.set('Authorization', `Bearer ${token}`);
      return request;
    },
  };

  client.use(bearer);
  return client;
}

interface FetchResult<T> {
  data?: T;
  error?: unknown;
  response: Response;
}

/** The body of a successful call; any error status becomes an {@link ApiError} (so TanStack Query sees a failure). */
export async function unwrap<T>(call: Promise<FetchResult<T>>): Promise<T> {
  const { data, error, response } = await call;
  if (!response.ok) throw new ApiError(response.status, toProblem(error));
  return data as T;
}

/** Like {@link unwrap}, plus the version tag the API sends with single resources (ADR-004). */
export async function unwrapWithETag<T>(call: Promise<FetchResult<T>>): Promise<{ data: T; etag: string | null }> {
  const result = await call;
  // Readable cross-origin only because the API's CORS policy exposes it (Program.cs, WithExposedHeaders).
  return { data: await unwrap(Promise.resolve(result)), etag: result.response.headers.get('ETag') };
}

/** Headers for a write that must not overwrite someone else's change: a stale tag gets 412 (ADR-004). */
export const ifMatch = (etag: string) => ({ 'If-Match': etag });
