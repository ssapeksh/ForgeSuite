import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// https://vite.dev/config/ — port 5173 is the origin CORS (API) and Keycloak (forgesuite-web) allow.
export default defineConfig({
  plugins: [react()],
  server: { port: 5173, strictPort: true },
  preview: { port: 5173, strictPort: true },
  build: {
    rolldownOptions: {
      output: {
        // Libraries change far less often than our code: separate chunks stay cached across our releases.
        codeSplitting: {
          groups: [
            { name: 'react', test: /node_modules\/(react|react-dom|react-router|scheduler)\// },
            // MUI X (the data grid) is left out of every group on purpose: only the lazily loaded admin page imports
            // it (routes.tsx), so it lands in that page's chunk and nobody else downloads it. A group of its own
            // would also capture its dependencies (MUI core), dragging them into a chunk the entry then needs.
            { name: 'mui', test: /node_modules\/(@mui\/(?!x-)|@emotion\/)/ },
            { name: 'vendor', test: /node_modules\/(?!@mui\/x-)/ },
          ],
        },
      },
    },
  },
  test: {
    environment: 'jsdom',
    globals: true,
    setupFiles: ['./src/test/setup.ts'],
    // Page tests drive whole forms (typing, menus, the data grid) in jsdom, with test files running in parallel. Under
    // that load one test can take several seconds; 5 s made the suite flaky (ISSUE-048). A real hang still fails.
    testTimeout: 15_000,
    // Suites preload their lazy page chunk in beforeAll (ISSUE-039). Right after `npm ci` Vite's transform cache is
    // cold, and the API-clients chunk (with the data grid) took over the 10 s default under a full parallel run
    // (ISSUE-111). A real hang still fails.
    hookTimeout: 30_000,
    restoreMocks: true,
    // Tests never reach a real API or Keycloak: MSW answers http://api.test (src/test/server.ts).
    env: {
      VITE_API_BASE_URL: 'http://api.test',
      VITE_OIDC_AUTHORITY: 'http://keycloak.test/realms/forgesuite',
      VITE_OIDC_CLIENT_ID: 'forgesuite-web',
    },
  },
});
