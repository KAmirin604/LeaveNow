# API health

`GET /api/health` returns `{"status":"ok","database":"ok"}` when the API is running and can connect to its PostgreSQL database. The web app's header and every readiness check use it. Source: `src/LeaveNow.Api/Program.cs`.

## Sub-features

- `status`: always `ok` if the API answers.
- `database`: `ok` if `CanConnectAsync()` succeeds on the LeaveNow database, else `unreachable`.
- Migrations run at startup before the API listens, so a healthy response also means the schema is current.

## How to get to it (user POV)

The user sees it only as `API: ok` in the web header. Agents call it directly.

## Driving it with Invoke-RestMethod

Through the web app's proxy (the path the browser uses):

```powershell
Invoke-RestMethod http://localhost:5373/api/health
```

Directly against the run's API:

```powershell
Invoke-RestMethod http://localhost:5372/api/health
```

End state that proves it: both return `status=ok database=ok`, and `doctor.ps1` passes `isolated database` (the run's `leavenow_verify_<runId>` database exists, proving the run uses its own database, not the user's `leavenow`).

If the compose Postgres is stopped, `database` is `unreachable` and the API fails at startup while applying migrations. Start it with `docker compose up -d`.

## Gotchas

- GET requests need no `X-LeaveNow` header. Non-GET `/api` requests will need `X-LeaveNow: 1` once milestone 1 adds that filter.
- PowerShell 5.1's `Invoke-WebRequest` needs `-UseBasicParsing`; prefer `Invoke-RestMethod`.
