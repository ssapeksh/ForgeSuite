import { request } from '@playwright/test';

/** The stack's Mailpit inbox (deploy/docker/compose.yml), where Keycloak's account emails land. */
const mailpitUrl = process.env.E2E_MAILPIT_URL ?? 'http://localhost:8125';

/**
 * Waits for the newest email to `to` and returns the first link in it that contains `marker` (e.g. Keycloak's
 * "action-token" verification link). Uses Mailpit's REST API: /api/v1/search, then /api/v1/message/{id}.
 */
export async function linkFromEmail(to: string, marker = 'action-token', timeoutMs = 30_000): Promise<string> {
  const api = await request.newContext({ baseURL: mailpitUrl });
  try {
    const deadline = Date.now() + timeoutMs;
    for (;;) {
      const search = await api.get(`/api/v1/search?query=${encodeURIComponent(`to:"${to}"`)}`);
      const found = (await search.json()) as { messages?: { ID: string }[] };
      const id = found.messages?.[0]?.ID;
      if (id) {
        const message = (await (await api.get(`/api/v1/message/${id}`)).json()) as { Text?: string; HTML?: string };
        const body = `${message.Text ?? ''}\n${message.HTML ?? ''}`.replaceAll('&amp;', '&');
        const link = body.match(new RegExp(`https?://[^\\s"'<>]*${marker}[^\\s"'<>]*`))?.[0];
        if (link) return link;
      }
      if (Date.now() > deadline) throw new Error(`No email with a "${marker}" link reached ${to} within ${timeoutMs} ms.`);
      await new Promise((resolve) => setTimeout(resolve, 1_000));
    }
  } finally {
    await api.dispose();
  }
}
