# The web app image (ADR-020): Vite builds the static files, nginx serves them behind the gateway.
# Build context: the frontend folder; deploy/docker/compose.yml builds it.

FROM node:24.22.1-alpine3.24 AS build
WORKDIR /app

# Dependencies first: this layer stays cached until package.json or the lockfile changes. The cache mount keeps npm's
# download cache between builds (never in the image).
COPY package.json package-lock.json .npmrc ./
RUN --mount=type=cache,target=/root/.npm npm ci --no-audit --no-fund

COPY . .
# Public values only, fixed at build time. "/" = the API on the page's own origin (the gateway), so no CORS.
ARG VITE_API_BASE_URL=/
ARG VITE_OIDC_AUTHORITY=https://localhost:8443/auth/realms/forgesuite
ARG VITE_OIDC_CLIENT_ID=forgesuite-web
ENV VITE_API_BASE_URL=$VITE_API_BASE_URL VITE_OIDC_AUTHORITY=$VITE_OIDC_AUTHORITY VITE_OIDC_CLIENT_ID=$VITE_OIDC_CLIENT_ID
RUN npm run build

# Unprivileged nginx: runs as a non-root user and listens on 8080.
FROM nginxinc/nginx-unprivileged:1.31.7-alpine3.24 AS runtime
COPY nginx.conf /etc/nginx/conf.d/default.conf
COPY --from=build /app/dist /usr/share/nginx/html
EXPOSE 8080
