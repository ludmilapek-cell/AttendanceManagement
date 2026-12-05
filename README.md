# AttendanceManagement

Multi-tenant SaaS time clock: employees of customer companies clock in and out, and admins manage their company's
employees and shifts. Built with ASP.NET Core (.NET 10), EF Core, SQL Server and React.

**Every punch time comes only from an external Europe/Zurich time API:** timeapi.io, or time.now when timeapi.io
gives no valid time. If neither does, the punch is refused with `503` and nothing is recorded. The browser and server
clocks are never used.

- [DECISIONS.md](DECISIONS.md): decisions and alternatives, the time-API failure policy, edge cases, limitations and production readiness
- [docs/plans](docs/plans): the requirements analysis and the system design
- [CLAUDE.md](CLAUDE.md) and [.claude/](.claude): the Claude Code project rules and permissions

## Quick start

With the prerequisites below installed, from the repository root:

```sh
docker compose up -d                              # SQL Server; wait for "healthy" in `docker compose ps`
(cd web && npm install && npm run build)          # build the SPA into the API's wwwroot
dotnet run --project src/AttendanceManagement.Api # migrates + seeds the dev database
```

Open <http://localhost:5032> and sign in as `anna.muster@alpenblick.test` (employee) or `admin@alpenblick.test`
(admin), password `Demo-Password-2026`. Punching needs internet access to reach timeapi.io or time.now.

## Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download) (pinned in `global.json`)
- [Node.js 22](https://nodejs.org/) (20.19+ works) for the web app
- [Docker Desktop](https://www.docker.com/products/docker-desktop/). On Apple Silicon, SQL Server only ships an
  amd64 image and crashes under the default emulation. In *Settings → General → Virtual Machine Options*:
  - set **Virtual Machine Manager** to **Apple Virtualization framework**
  - enable **Use Rosetta for x86_64/amd64 emulation on Apple Silicon**
  - click **Apply & restart**

## Local database

```sh
docker compose up -d     # starts SQL Server 2022 on localhost:1433
docker compose ps        # wait until the status is "healthy"
```

- Login: `sa`, password `Attendance_Dev_2026!`. This is a development-only default. To override it, put
  `MSSQL_SA_PASSWORD=...` in an untracked `.env` file next to `docker-compose.yml`, and update the connection string
  in `src/AttendanceManagement.Api/appsettings.Development.json`.
- `docker compose down` stops the server and keeps the data. `docker compose down -v` also deletes it.

### Schema and demo data

In the `Development` environment the API creates and migrates the `AttendanceManagement` database on startup,
and seeds demo data if there are no tenants yet (`Database:MigrateOnStartup` / `Database:SeedDemoData` in
`appsettings.Development.json`; both are off by default in other environments):

```sh
dotnet run --project src/AttendanceManagement.Api
```

Demo users (password **`Demo-Password-2026`** for all; development only):

| Tenant | Email | Roles |
|---|---|---|
| Alpenblick AG | `admin@alpenblick.test` | TenantAdmin, Employee |
| Alpenblick AG | `anna.muster@alpenblick.test`, `beat.keller@alpenblick.test` | Employee |
| Seeblick GmbH | `admin@seeblick.test` | TenantAdmin, Employee |
| Seeblick GmbH | `claudia.meier@seeblick.test`, `daniel.weber@seeblick.test` | Employee |

No shifts are seeded: every punch time must come from the external time API.

Migrations without starting the API (the EF tool is a local tool, see `dotnet-tools.json`):

```sh
dotnet tool restore
dotnet ef database update -p src/AttendanceManagement.Infrastructure -s src/AttendanceManagement.Infrastructure
dotnet ef migrations add <Name> -p src/AttendanceManagement.Infrastructure -s src/AttendanceManagement.Infrastructure -o Persistence/Migrations
```

## Running the API

```sh
dotnet run --project src/AttendanceManagement.Api     # http://localhost:5032 (Development)
```

Authentication is an HttpOnly cookie. Every non-GET request must send `X-Requested-With: XMLHttpRequest` (CSRF
defence); without it the API returns `400 csrf_header_missing`. A quick check with curl:

```sh
H='X-Requested-With: XMLHttpRequest'
curl -c jar.txt -H "$H" -H 'Content-Type: application/json' \
     -d '{"email":"anna.muster@alpenblick.test","password":"Demo-Password-2026"}' http://localhost:5032/api/auth/login
curl -b jar.txt -H "$H" -X POST http://localhost:5032/api/attendance/clock-in
curl -b jar.txt -H "$H" -X POST http://localhost:5032/api/attendance/clock-out
curl -b jar.txt 'http://localhost:5032/api/attendance/shifts?from=2026-12-01&to=2026-12-31'
```

| Endpoint | Who | Purpose |
|---|---|---|
| `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/me` | anyone / signed in | Session and profile |
| `GET /api/attendance/status` | employee | Clocked in or out, with the open shift |
| `POST /api/attendance/clock-in`, `POST /api/attendance/clock-out` | employee | Punch; the time comes from the external API |
| `GET /api/attendance/shifts?from&to`, `GET /api/attendance/shifts/{id}` | employee | Own shifts (Zurich dates, inclusive, at most 62 days) |
| `GET/POST /api/admin/employees`, `GET/PUT /api/admin/employees/{id}` | tenant admin | Manage employees of the admin's own tenant |
| `POST /api/admin/employees/{id}/deactivate`, `.../activate` | tenant admin | Deactivation is refused while the employee is clocked in |
| `GET /api/admin/shifts?from&to&employeeId` | tenant admin | Shifts of the tenant, optionally for one employee. Also lists open shifts that started before `from` (forgotten clock-outs). |
| `GET /health/live`, `GET /health/ready` | anonymous | Liveness; readiness checks the database only |

Errors are RFC 9457 ProblemDetails with a stable `code`. If the time API can't deliver a valid Europe/Zurich time,
a punch returns `503` (`time_source_unavailable`, `time_source_invalid` or `time_source_inconsistent`) with
`Retry-After`, and nothing is recorded. Full contracts: [design section 6](docs/plans/2026-12-04-system-design.md).

Shifts carry two display-only flags for payroll checks, never stored: `isOverdue` (still open after
`Attendance:OverdueAfterHours`, default 16 h) and `needsReview` (closed, but longer than that limit; probably a
forgotten clock-out). The web app highlights both.

## Web app

The React SPA lives in `web/` (Vite, TypeScript, React Router). Two ways to run it, both with the API running:

```sh
cd web && npm install

# 1. Development with hot reload: http://localhost:5173 (proxies /api to http://localhost:5032)
npm run dev

# 2. Single origin: build into the API's wwwroot, then open http://localhost:5032
npm run build
```

Sign in with a demo user from the table above. Employees see their status, a Clock in / Clock out button and their
shifts; admins also get *Employees* and *Shifts*.

- The browser never sends a time. The button shows the time the server got from the external Zurich time API.
- Punches are never retried automatically. After a failure the page reloads the real status and the employee decides.
- `npm test` (Vitest), `npm run lint` (ESLint + TypeScript).

## Layout

| Project | Role |
|---|---|
| `src/AttendanceManagement.Domain` | Entities, value objects, invariants. No dependencies. |
| `src/AttendanceManagement.Application` | Use cases and ports. Depends on Domain only. |
| `src/AttendanceManagement.Infrastructure` | EF Core, Identity, external time client. |
| `src/AttendanceManagement.Api` | ASP.NET Core host: API controllers, authentication, composition root. |
| `tests/AttendanceManagement.UnitTests` | Unit tests and architecture rules. |
| `tests/AttendanceManagement.IntegrationTests` | API tests with `WebApplicationFactory`. |
| `web/` | React SPA (Vite + TypeScript). Builds into the API's `wwwroot`. |

The system clock is banned at build time in Domain, Application and Infrastructure. Punch times come only from
the external Europe/Zurich time API (see [CLAUDE.md](CLAUDE.md)).

## Build and test

CI ([.github/workflows/ci.yml](.github/workflows/ci.yml)) runs the same checks on every push and pull request, with
SQL Server as a service container.

```sh
dotnet build    # warnings are errors; reading the system clock outside the Api project is a build error
dotnet test     # unit, architecture and integration tests; integration tests need the SQL Server container

cd web
npm test        # Vitest
npm run lint    # ESLint + TypeScript
npm run build
```

Integration tests run the real API against real SQL Server, with a fake time source. They cover:
- a time-API failure returns 503 and writes zero rows
- parallel clock-ins create exactly one shift
- cross-tenant isolation on every endpoint
- authentication, CSRF and rate limits

Integration tests create a throw-away database (`AttendanceManagement_IT_<guid>`) with the real migrations and drop it
afterwards; they never touch the development database. Set `ATTENDANCE_TEST_SQL` to use another SQL Server.
