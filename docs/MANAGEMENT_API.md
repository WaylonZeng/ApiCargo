# Management API

ApiCargo exposes a local REST API for automation and integrations. It runs on a **separate port** from the OpenAI-compatible proxy (default proxy `8080`, default management `8082`).

Base URL: `http://localhost:<management-port>/api/management`

Configure the port and enable/disable the API in the desktop app under **Settings**.

## Authentication

When **Management API authentication** is enabled in settings:

- Send header `X-Admin-Token: <token>` on every request except `GET/POST .../auth/status` and `POST .../auth/login`.
- The token is shown in Settings (or overridden by environment variable `APICARGO_ADMIN_TOKEN`).

When authentication is disabled, endpoints are reachable without a token (localhost only).

### Auth endpoints

| Method | Path | Description |
|--------|------|-------------|
| GET | `/auth/status` | Whether auth is enabled and a token is configured |
| POST | `/auth/login` | Legacy login helper (returns token when configured) |
| POST | `/auth/refresh` | Refresh session metadata |
| POST | `/auth/disable` | Disable auth (requires valid token when auth is on) |

## Core resources

Responses use JSON with a common envelope (`ApiResult`) where applicable.

### Providers

| Method | Path |
|--------|------|
| GET | `/providers` |
| GET | `/providers/{id}` |
| GET | `/providers/health` |
| POST | `/providers` |
| PUT | `/providers/{id}` |
| DELETE | `/providers/{id}` |
| POST | `/providers/{id}/test` |

### Sub-keys

| Method | Path |
|--------|------|
| GET | `/subkeys?skip=&take=` |
| GET | `/subkeys/{id}` |
| POST | `/subkeys` |
| PUT | `/subkeys/{id}` |
| DELETE | `/subkeys/{id}` |
| POST | `/subkeys/{id}/regenerate` |

### Settings and statistics

| Method | Path |
|--------|------|
| GET | `/settings` |
| PUT | `/settings` |
| GET | `/stats?from=&to=` |
| GET | `/stats/daily?from=&to=` |
| GET | `/stats/by-subkey?from=&to=` |
| GET | `/stats/by-provider?from=&to=` |
| GET | `/operations/overview` |
| GET | `/rate-limit/scopes?take=` |
| GET | `/traces/{traceId}?take=` |

## Removed APIs

Agent Hub / project orchestration routes under `/projects/...` return **410** with `FEATURE_REMOVED`. Do not rely on those endpoints.

## CORS

Only `localhost` / `127.0.0.1` origins are allowed, for local tooling and bundled web UIs.

## OpenClaw plugin

Optional OpenClaw integration expects a plugin bundle next to the executable (`OpenClawPlugin/ApiCargo`). See [OpenClawPlugin/README.md](../OpenClawPlugin/README.md).