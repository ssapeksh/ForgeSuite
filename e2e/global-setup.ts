import { request, type FullConfig } from '@playwright/test';

/** Waits until the stack answers through the gateway: the API's databases and Keycloak's realm (max 3 minutes). */
export default async function globalSetup(config: FullConfig): Promise<void> {
  const baseURL = config.projects[0]?.use.baseURL ?? 'https://localhost:8443';
  // Node-side calls don't use the Windows certificate store; the browser does, and checks the certificate for real.
  const api = await request.newContext({ baseURL, ignoreHTTPSErrors: true });
  const deadline = Date.now() + 180_000;
  const waitFor = async (path: string) => {
    for (;;) {
      const status = await api
        .get(path)
        .then((r) => r.status())
        .catch(() => 0);
      if (status === 200) return;
      if (Date.now() > deadline) throw new Error(`${baseURL}${path} isn't ready (last status ${status}). Is the stack up?`);
      await new Promise((resolve) => setTimeout(resolve, 2_000));
    }
  };
  await waitFor('/health/ready');
  await waitFor('/auth/realms/forgesuite/.well-known/openid-configuration');
  await api.dispose();
}
