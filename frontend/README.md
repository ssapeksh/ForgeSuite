# ForgeSuite — Frontend

Reserved for the React + TypeScript web app (`forgesuite-web`), built in **Phase 6** of the [implementation plan](../docs/ForgeSuite_Implementation_Plan.md).

## Planned stack

- Vite + React + TypeScript
- TanStack Query for data fetching, behind a dedicated API service layer
- TypeScript API types generated from the backend OpenAPI document (`/openapi/v1.json`)
- Vitest for unit tests, Playwright for end-to-end tests later

## Backend integration

- The dev server is expected at `http://localhost:5173`. That origin is already allowed by CORS in `backend/src/ForgeSuite.Api/appsettings.Development.json`.
- API base URL in development: `http://localhost:5181`.
