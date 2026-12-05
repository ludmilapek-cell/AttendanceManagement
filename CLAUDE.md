# CLAUDE.md

This is a multi-tenant SaaS time clock: employees of customer companies clock in and out of shifts, and payroll will later be computed from the stored data (payroll itself isn't built here). The first customer is in Zurich. Treat this as a production product.

- **Stack:** ASP.NET Core (.NET 10) · EF Core · SQL Server · React (Vite + TypeScript). The backend is the focus; the UI stays simple.
- **Source of truth for design:** [docs/plans/2026-12-03-attendance-system-analysis.md](docs/plans/2026-12-03-attendance-system-analysis.md) (requirements) and [docs/plans/2026-12-04-system-design.md](docs/plans/2026-12-04-system-design.md) (design, decisions D1 to D14). Read the relevant section before changing behaviour. If code and design disagree, stop and ask; don't silently pick one.

## Commands

```sh
dotnet build                      # warnings are errors (Directory.Build.props)
dotnet test                       # unit + integration tests
docker compose up -d              # local SQL Server (Docker Desktop, Rosetta on Apple Silicon)
docker compose ps                 # wait for "healthy" before running the API or integration tests
dotnet run --project src/AttendanceManagement.Api   # Development: migrates + seeds the local DB on startup
dotnet tool restore               # local tools (dotnet-ef)
cd web && npm install && npm run dev  # SPA on :5173, proxies /api to the API on :5032
cd web && npm test && npm run lint   # Vitest; ESLint + tsc
cd web && npm run build              # builds into src/AttendanceManagement.Api/wwwroot (git-ignored)
dotnet ef migrations add <Name> -p src/AttendanceManagement.Infrastructure -s src/AttendanceManagement.Infrastructure -o Persistence/Migrations
```

- **Docker on this Mac:** the `docker` CLI may not be on PATH. Use `/Applications/Docker.app/Contents/Resources/bin/docker`.
- **SQL Server needs Rosetta:** it requires Docker Desktop's Apple Virtualization framework with Rosetta enabled. Under the default Docker VMM it segfaults (exit code 139).
- **Integration tests:** they create and drop their own database. Never point them at the development database.
- **Schema changes:** each one needs a migration. `SchemaTests` fails if the model has changes that aren't in a migration.

The SDK is pinned in `global.json` (10.0.x). The target framework is set once in `Directory.Build.props`; don't set it per project.

## Layout

Layered modular monolith (design section 1, D1):

```
src/AttendanceManagement.Domain          entities, value objects. No dependencies.
src/AttendanceManagement.Application     use cases + ports. Depends on Domain only.
src/AttendanceManagement.Infrastructure  EF Core, Identity, time client. Implements ports.
src/AttendanceManagement.Api             composition root, API controllers, auth.
tests/AttendanceManagement.UnitTests          domain, use cases (fake ports), time client, architecture rules
tests/AttendanceManagement.IntegrationTests   WebApplicationFactory + real SQL Server
web/                                      React SPA (Vite + TS, React Router, no state library)
```

- **Modules:** `Attendance`, `Employees`, `Accounts` and `Tenancy` are folders inside each layer, not separate projects.
- **Dependency direction:** never add a project reference that points "up" (for example Domain → anything, or Application → Infrastructure). `tests/AttendanceManagement.UnitTests/Architecture` enforces this.
- **Package versions** live only in `Directory.Packages.props` (Central Package Management). A `PackageReference` has no `Version`.
- **System clock ban:**
  - Domain, Application and Infrastructure set `<BanSystemClock>true</BanSystemClock>`.
  - `Directory.Build.targets` then applies `BannedSymbols.txt`, so any read of the system clock is build error RS0030.
  - Don't remove the flag or weaken the list; a unit test guards both.

## Non-negotiable rules (approved constraints)

Each rule below was decided with the developer. Changing one needs their explicit approval and an update to `docs/plans` and DECISIONS.md.

### Punch time: external time API only
- Every Clock In and Clock Out time comes **only** from an approved external time API for `Europe/Zurich` (`IZurichTimeSource`):
  - **Primary:** timeapi.io, always asked first.
  - **Secondary:** time.now, asked **only** when the primary gave no valid time (unavailable or invalid response). Approved 2026-12-05, see [docs/plans/2026-12-05-secondary-time-provider.md](docs/plans/2026-12-05-secondary-time-provider.md).
  - **No "time shopping":** never ask both to pick one, never replace a valid primary time, and never fail over on `time_source_inconsistent` or on caller cancellation.
  - The provider that answered is stored with the punch (`ClockInSource` / `ClockOutSource`).
- **Never** use `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow`, `DateTime.Today`, `TimeProvider.System`, or the browser's clock for a punch.
  - In Domain, Application and Infrastructure these are banned by the analyzer.
  - The only allowed "now" is `TimeProvider`, injected in the Api layer, for **display-only** values such as `isOverdue` (D11). Those values are never persisted.
- **No fallback** to anything but the secondary provider:
  - no server clock
  - no browser time
  - no cached or last-known timestamp
  - no "anchor + stopwatch"
  - no queue or "stamp later"
- **Time-client resilience:**
  - Each provider is a named `HttpClient` with its own `Microsoft.Extensions.Http.Resilience` pipeline, so each has its own circuit breaker.
  - Every value is configurable under `TimeProvider` (`TotalTimeout`, `Primary:*`, `Secondary:*`) and validated with `ValidateOnStart`.
  - `Secondary:Enabled = false` restores the single-provider policy; then give the primary its budget back (2 retries, 8 s).

  | Setting | Primary (timeapi.io) | Secondary (time.now) |
  |---|---|---|
  | Attempt timeout | 2 s | 1.5 s |
  | Extra retries (transient only: `HttpRequestException`, 5xx, 408, 429, attempt timeout) | 1 | 1 |
  | Backoff | exponential + jitter | exponential + jitter |
  | Provider budget | 4.5 s | 3.5 s |
  | Circuit breaker | on | on |
  | **Overall total, both providers** | **8 s**, enforced, and the budgets must add up to at most this | |

- **Failure handling:**
  - If no valid timestamp is obtained, return **HTTP 503** ProblemDetails (`time_source_unavailable`, `time_source_invalid` or `time_source_inconsistent`) with a clear "NOT recorded, try again" message.
  - **Create or modify nothing** in the database.
- **Response validation:** the zone must be `Europe/Zurich`, the instant unambiguous, and the offset +01:00 or +02:00. Never clamp or adjust a timestamp.
- **Logging:**
  - Log failed attempts with the provider, attempt number, status or exception type, elapsed time and circuit state (events 1001–1006).
  - Log each failover (1007) and the final "NOT recorded" failure (1008).
  - **Never** log employee names, emails, cookies or tokens. Opaque ids and the trace id are fine.

### Transactions and concurrency
- **Never** hold a DB transaction, lock or open connection while calling the external time API. The order is: read, then time call, then a single short write.
- Each punch write is **one single-row statement**. Concurrency is settled by DB constraints (filtered unique index "one open shift per employee", CHECK `ClockOutAt >= ClockInAt`) and the `RowVersion` token, not by locks or `SERIALIZABLE` transactions.
- **No idempotency keys** in the MVP (D6). Don't add an `Idempotency-Key` header or request-id columns without approval.
  - Repeated punches get `409` with the current state (`openShift` / `lastShift`).
  - The SPA never auto-retries punches.
- Pass `RequestAborted` to the time call. Use `CancellationToken.None` for the write once a valid timestamp is held.

### Tenant isolation
- **Tenant id source:** the tenant id comes **only** from the authenticated `tenant_id` claim (`ITenantContext`). It never comes from the route, query, body or headers.
- **Query filters:** every tenant-owned entity (`ITenantOwned`: `Employee`, `Shift`) has an EF global query filter on `TenantId`. Without a tenant, the filter matches nothing. `IgnoreQueryFilters()` is allowed only in seeding and tests, with a comment.
- **`ApplicationUser` (Identity) is not query-filtered.** Sign-in must find a user by email before any tenant is known. Users are reached through `Employee` (filtered), and the composite FK `(TenantId, UserId)` keeps users and employees in the same tenant.
- **Write guard:** `TenantWriteGuardInterceptor` refuses to write tenant-owned rows of another tenant or without a tenant, to change a `TenantId`, or to delete tenant-owned rows. `Tenant` rows can only be written in the system scope (seeding).
- **DTOs:** request and response DTOs never contain `TenantId`. `TenantId` is set server-side.
- **Composite FKs:** they include `TenantId`, so cross-tenant references are impossible in the DB.
- **Other tenants' resources:** a lookup of another tenant's resource returns **404**, not 403.
- **Employee endpoints:** they take no employee id; the employee comes from claims.

### Data
- Punch times are stored as `datetimeoffset` with the provider's Zurich offset, plus the provider name (`ClockInSource` / `ClockOutSource`).
- Durations are computed from instants, never from wall-clock times. This matters across DST: fall-back night 22:00–06:00 = 9 h.
- Shifts are never deleted, and no `ON DELETE CASCADE` is used. A forgotten clock-out is never auto-closed.
- Shifts never overlap: a clock-in earlier than the previous clock-out is refused (`503 time_source_inconsistent`, nothing written), never clamped.
- Never accept a cached time: requests send `Cache-Control: no-cache, no-store`, and a response with `Age` > 0 is `time_source_invalid`.

## Conventions

- **Errors:**
  - Expected business outcomes are result types, mapped to HTTP in endpoints.
  - Infrastructure failures (time source) are exceptions, mapped by one `IExceptionHandler` to ProblemDetails with a stable `code`.
- **Persistence:** Application uses narrow repositories (no `IAppDbContext`, no generic `IRepository<T>`). SQL error translation (2601/2627/547) lives in Infrastructure and is keyed by constraint name.
- **Ids and contracts:**
  - Ids are `Guid`s.
  - JSON is camelCase.
  - Times are ISO-8601 with an offset.
  - Durations are `durationSeconds`.
  - Range filters are Zurich-local dates, inclusive, with a maximum of 62 days.
- **API surface:**
  - Endpoints are `[ApiController]` controllers in `src/AttendanceManagement.Api/<Module>/`, routed under `/api` (D16). Actions return `IResult`, so errors go through `ApiProblems`.
  - Every action has exactly one of `[Authorize(...)]` (on the action or the controller) or `[AllowAnonymous]`; `ControllerConventionsTests` enforces it.
  - CI (`.github/workflows/ci.yml`) runs the backend build and tests against a SQL Server service, and the web test, lint and build. Keep it green.
  - Auth is a cookie. Non-GET requests need `X-Requested-With: XMLHttpRequest`.
  - The fallback policy requires authentication; mark public endpoints `AllowAnonymous` explicitly.
  - The injected `TimeProvider` also drives cookie expiry. Tests that move a `FakeTimeProvider` forward must sign in again.
- **Secrets:** never committed. Use user-secrets or env vars. The docker-compose SA password is a dev-only default.
- **Code style:** keep code simple. No MediatR, CQRS, generic repositories or extra projects without a reason recorded in the design.

## Testing

- Every behaviour change comes with tests. Unit tests use fake ports. The time client is tested against a fake `HttpMessageHandler` covering retry, timeout and circuit-breaker behaviour.
- Integration tests run against real SQL Server, because the filtered unique index, CHECK and FK constraints are part of the logic. They use a fake `IZurichTimeSource`.
- Must-keep tests:
  - time failure → 503 and **zero rows written**
  - parallel clock-ins → exactly one shift
  - cross-tenant isolation on every endpoint
  - DST durations

## Workflow

- **Plans:** non-trivial work starts with a plan saved in `docs/plans/YYYY-MM-DD-<topic>.md` and approved by the developer before coding.
- **Commits:** small, focused commits with descriptive messages. Full history is a deliverable. Don't push or force-push without being asked.
- **Docs:** record decisions, alternatives, edge cases and limitations in DECISIONS.md. Keep the README's local-setup steps working.
- **Before saying a task is done:** run `dotnet build` and `dotnet test` (and `npm test`, `npm run lint` and `npm run build` in `web/` for frontend changes), and report the real result.
