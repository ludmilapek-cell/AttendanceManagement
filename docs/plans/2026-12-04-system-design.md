# Attendance (Time Clock) System: Detailed System Design

- **Date:** 2026-12-04
- **Status:** Approved and implemented. Sections 12–14 record where the implementation refined this design; [DECISIONS.md](../../DECISIONS.md) summarises the decisions for reviewers.
- **Builds on:** [2026-12-03-attendance-system-analysis.md](2026-12-03-attendance-system-analysis.md). That analysis stays the record of requirements and earlier decisions; this document refines it and doesn't replace it.

## Context

This is the detailed design of the layered modular monolith: ASP.NET Core, EF Core, SQL Server and React. It covers:
- project structure
- domain entities
- database constraints and indexes
- tenant isolation
- authentication and authorization
- API contracts
- the Clock In and Clock Out flows, including concurrency, retries (idempotency), time-provider failures and transaction boundaries

Significant decisions are numbered **D1 to D14**, and each one states its trade-offs.

**Deliberate refinements of the analysis:**
- The 2-project layout becomes **4 layered projects** (D1).
- **Idempotency keys stay deferred**, as in the analysis. This was decided on 2026-12-04, after weighing both options (D6). The MVP relies on database constraints plus informative 409 responses, and the ready key design is kept in D6 for later.

**Unchanged constraints from analysis section 7 (time-API failure policy):**
- Typed HttpClient with resilience: 2 s attempt timeout, up to 2 retries with exponential backoff and jitter, 8 s total, and a circuit breaker.
- All of these values are configurable.
- HTTP 503 with no DB write on failure.
- No fallback to the server clock, browser time, cached timestamps or a queue.
- No DB transaction around the HTTP call.
- PII-free logging.

---

## 1. Architecture overview

**One deployable ASP.NET Core process** serves the JSON API, and in production also the built React SPA as static files. It talks to **one SQL Server database** and **one external time provider**. There are no queues, background workers or caches on the write path.

Inside the process the code is split into **layers**: Domain, Application, Infrastructure and Api. Each layer is a separate project, so the compiler enforces the dependency direction. Inside each layer the code is organised into **modules**, as feature folders:
- `Attendance`
- `Employees`
- `Accounts` (identity)
- `Tenancy`

```
            ┌────────────── Api (composition root, HTTP) ──────────────┐
            │ endpoints · auth config · ProblemDetails · rate limiting │
            └──────────────┬──────────────────────────┬────────────────┘
                           ▼                          ▼
                  Application (use cases, ports)   Infrastructure (EF Core, Identity,
                           │                        time client, resilience)
                           ▼                          │ implements Application ports
                        Domain  ◄─────────────────────┘
```

| Project | References | Contains |
|---|---|---|
| `AttendanceManagement.Domain` (existing lib, renamed) | none | Entities (`Tenant`, `Employee`, `Shift`), value objects (`ZurichTimestamp`), domain errors. No EF, no ASP.NET. |
| `AttendanceManagement.Application` | Domain | Use cases per module (`ClockIn`, `ClockOut`, `GetAttendanceStatus`, `ListShifts`, `CreateEmployee`, `DeactivateEmployee`, …), result types, and **ports**: `IZurichTimeSource`, `ITenantContext`, `ICurrentUser`, `IShiftRepository`, `IEmployeeRepository`, `IUserAccountService` |
| `AttendanceManagement.Infrastructure` | Application, Domain | `AttendanceDbContext` (EF Core, SQL Server), entity configurations, migrations, repositories (translate SQL errors to results), Identity stores, `ExternalZurichTimeClient` with resilience pipeline and options, dev seeding |
| `AttendanceManagement.Api` | Application, Infrastructure | `Program.cs` (DI wiring), API controllers (minimal-API groups until D16), cookie auth and policies, tenant-context middleware, exception handler that maps to ProblemDetails, rate limiter, health checks, CSRF header check |
| `tests/AttendanceManagement.UnitTests` (existing, renamed) | Domain, Application, Infrastructure | Domain invariants, DST durations, use cases with fake ports, time-client parsing and resilience against a fake `HttpMessageHandler` |
| `tests/AttendanceManagement.IntegrationTests` (new) | Api | `WebApplicationFactory`, the real SQL Server from docker-compose with a per-run DB, fake `IZurichTimeSource` |
| `web/` | n/a | Vite, React and TypeScript SPA |

Cross-cutting settings:
- **Target framework:** `net10.0` (LTS), in [Directory.Build.props](Directory.Build.props).
- **Banned APIs:** `Microsoft.CodeAnalysis.BannedApiAnalyzers` with a `BannedSymbols.txt` that bans `DateTime.Now`, `DateTime.UtcNow`, `DateTimeOffset.Now`, `DateTimeOffset.UtcNow` and `DateTime.Today` in **Domain, Application and Infrastructure**. With `TreatWarningsAsErrors`, any use is a **build error**, so the server clock can't leak into a punch.
- **Display-only clock:** Api may use the injected `TimeProvider` for display-only calculations (D11).

**D1: four layered projects instead of one project or a project per module.**
- *Chosen:* four projects.
  - The dependency rules are compile-time checked. Domain and Application can't touch EF, HTTP or the clock.
  - It is also the structure reviewers expect from a "layered" design.
- *Alternative:* a single Api project with folders. It is the fastest to write, but layering is by convention only, and a stray `DbContext` or `DateTime.Now` in a handler isn't caught.
- *Alternative:* one project per module, such as `Attendance.Domain` and `Employees.Domain`. That gives strong module boundaries but means 8 to 12 projects for 3 small modules. Modules are kept as folders, with `internal` types where practical, and can be extracted later.
- *Cost:* some interface and DTO mapping boilerplate. It is accepted.

**D2: Application talks to persistence through narrow repositories, not an `IAppDbContext`.**
- *Chosen:* a few intent-revealing methods, such as `IShiftRepository.AddOpenShiftAsync(…)` returning `AddShiftResult.{Added, OpenShiftExists}`.
  - The SQL-specific translation stays in Infrastructure: unique-violation errors 2601 and 2627 are mapped by index name, and CHECK violation 547 is mapped too.
  - Application stays free of SqlClient and EF.
- *Alternative:* expose `DbSet`s through `IAppDbContext`. That means less code, but EF leaks into Application, and `DbUpdateException` handling gets scattered across use cases.
- *Note:* we don't add generic `IRepository<T>`. Generic repositories add nothing over EF.

## 2. Domain model

Every id is a `Guid`. EF Core generates sequential GUIDs client-side for SQL Server, which keeps clustered-index inserts cheap.
- *Trade-off vs. `int` identity:* GUIDs are non-enumerable in URLs, so they leak no information across tenants, and they can be created before the insert. The cost is 16-byte keys, which is irrelevant at this scale.

**`Tenant`**: a company that is a customer.
- `Id`, `Name` (1 to 200 chars), `TimeZoneId` (default `"Europe/Zurich"`; only that value is accepted, per analysis A4), `IsActive`.

**`ApplicationUser : IdentityUser<Guid>`**: a login identity (Infrastructure only).
- `TenantId`. One user belongs to exactly one tenant (analysis A3).
- `Email` is globally unique, because Identity normalises it and enforces uniqueness.
- Roles: `TenantAdmin` and `Employee`. They are additive, so an admin who also works shifts has both roles and an `Employee` record.

**`Employee`**: a person in a tenant who can punch.
- `Id`, `TenantId`, `UserId` (1:1 with `ApplicationUser`), `DisplayName` (1 to 200 chars), `EmployeeNumber` (optional; the payroll reference, unique per tenant), `IsActive`.
- Behaviour:
  - `Deactivate()` and `Activate()`.
  - The use case refuses deactivation while a shift is open (analysis A10).

**`Shift`**: one work period. It is the **aggregate that holds the attendance invariants**.
- `Id`, `TenantId`, `EmployeeId`.
- `ClockInAt` (`DateTimeOffset`, Zurich offset as reported), `ClockInSource` (provider name).
- `ClockOutAt?`, `ClockOutSource?`.
- `RowVersion` (`byte[]`, optimistic concurrency token).
- Factory: `Shift.Open(tenantId, employeeId, ZurichTimestamp at)`.
- `Close(ZurichTimestamp at)`:
  - It returns `CloseResult.{Closed, AlreadyClosed, ClockOutBeforeClockIn}`.
  - It never clamps or adjusts a timestamp.
- Derived values: `IsOpen`, and `Duration` as `ClockOutAt − ClockInAt`, a difference between instants that is DST-safe.

**`ZurichTimestamp`** is a value object, `(DateTimeOffset Value, string Source)`.
- The constructor rejects any offset other than +01:00 or +02:00.
- It is the **only** type that `Shift` accepts for punch times. A `DateTimeOffset` can't be passed by accident.

**D3: shift rows, not a punch event log** (from the analysis):
- The "single open shift" invariant becomes a DB index.
- Payroll reads are trivial.
- An append-only audit and correction table can sit beside it later.

**D4: `datetimeoffset` with the provider's Zurich offset, instead of a UTC `datetime2` plus a separately computed local time.**
- One column keeps both the exact instant and the wall-clock time the employee saw. SQL Server compares and indexes it by UTC.
- *Alternative:* a UTC `datetime2` plus the time zone applied on read. That works too, but the offset at punch time would be re-derived from tz rules, so it wouldn't be the provider's evidence.

**D5: what metadata timestamps mean.** Non-attendance metadata (for example `Tenant.CreatedAt` and Identity lockout timestamps) is *not* a punch.
- It uses the DB default `SYSUTCDATETIME()` or Identity's own handling.
- It is never read by payroll logic.
- DECISIONS.md documents this so nobody reads it as a violation of the time constraint.

## 3. Database schema: constraints and indexes

Settings for every table:
- No `ON DELETE CASCADE`: everything is `NO ACTION`/`Restrict`, because analysis invariant 5 says nothing is deleted.
- Strings are `nvarchar` with explicit lengths.

**`Tenants`**
- `PK_Tenants (Id)`
- `Name nvarchar(200) NOT NULL`
- `TimeZoneId varchar(64) NOT NULL DEFAULT 'Europe/Zurich'`
- `IsActive bit NOT NULL`
- `CreatedAt datetimeoffset NOT NULL DEFAULT SYSDATETIMEOFFSET()`

**`AspNetUsers`** (the standard Identity schema, extended)
- `+ TenantId uniqueidentifier NOT NULL`, with `FK → Tenants(Id)`.
- `AK_AspNetUsers_TenantId_Id UNIQUE (TenantId, Id)`. It is the target of the composite FK below.
- `IX (TenantId)`

**`Employees`**
- `PK_Employees (Id)`
- `AK_Employees_TenantId_Id UNIQUE (TenantId, Id)`. It is the target for Shifts.
- `FK_Employees_Users (TenantId, UserId) → AspNetUsers(TenantId, Id)`. **The user and the employee must be in the same tenant.**
- `UX_Employees_UserId UNIQUE (UserId)`, so one employee exists per user.
- `UX_Employees_TenantId_EmployeeNumber UNIQUE (TenantId, EmployeeNumber) WHERE EmployeeNumber IS NOT NULL`
- `IX_Employees_TenantId_DisplayName (TenantId, DisplayName)`, for the admin list.

**`Shifts`**
- `PK_Shifts (Id)`
- `FK_Shifts_Employees (TenantId, EmployeeId) → Employees(TenantId, Id)`. **A shift can't cross tenants** (analysis invariant 3).
- `ClockInAt datetimeoffset(7) NOT NULL`, `ClockInSource varchar(64) NOT NULL`
- `ClockOutAt datetimeoffset(7) NULL`, `ClockOutSource varchar(64) NULL`
- `RowVersion rowversion`
- `UX_Shifts_OpenPerEmployee UNIQUE (TenantId, EmployeeId) WHERE ClockOutAt IS NULL`: **at most one open shift** (analysis invariant 1)
- `CK_Shifts_ClockOutAfterClockIn CHECK (ClockOutAt IS NULL OR ClockOutAt >= ClockInAt)`
- `CK_Shifts_ClockOutComplete CHECK ((ClockOutAt IS NULL AND ClockOutSource IS NULL) OR (ClockOutAt IS NOT NULL AND ClockOutSource IS NOT NULL))`
- `IX_Shifts_Employee_ClockIn (TenantId, EmployeeId, ClockInAt DESC)`: employee history, status and per-employee admin filter
- `IX_Shifts_Tenant_ClockIn (TenantId, ClockInAt) INCLUDE (EmployeeId, ClockOutAt)`: admin range reports

Database-level notes:
- Filtered unique indexes need `ANSI_NULLS` and `QUOTED_IDENTIFIER` set to ON. SqlClient and EF use these defaults.
- **Recommended DB setting:** `READ_COMMITTED_SNAPSHOT ON`. Readers don't block the writers of punches. It is the default on Azure SQL. It is set by a dev setup script, not a migration, because `ALTER DATABASE` can't run inside the migration transaction.
- `DataProtectionKeys` table (EF key store): auth-cookie keys are shared across instances from day one, at the cost of one table.

**D6: no idempotency keys in the MVP. Retries are made safe by database constraints and informative 409 responses.**

*Decided on 2026-12-04, after weighing both options with the developer.*

**What protects the data without keys:**

| Situation | Outcome |
|---|---|
| Double click, two tabs or a retried clock-in | `UX_Shifts_OpenPerEmployee` allows only one open shift. The second request gets `409 already_clocked_in`. |
| Two clock-outs at once | The rowversion check lets exactly one request close the shift. The other gets `409 not_clocked_in`. |
| Time-provider failure | Nothing is written, so a retry is always safe. |

A duplicate or corrupted shift is therefore impossible. That is the integrity payroll depends on.

**What keys would add:** the right *response* to a retry.
- Without keys, a clock-in whose response was lost on the network gets "already clocked in" when retried, instead of "clocked in at 08:01".
- This is mitigated by **informative 409s**:
  - `already_clocked_in` returns the `openShift`.
  - `not_clocked_in` returns the `lastShift`.
  - The SPA treats these as reconciliation: it shows the current state and refreshes the status.

**Remaining edge case, accepted:**
- Suppose a clock-out's response is lost and an *automatic* retry arrives after a new clock-in. That retry would close the new shift.
- The SPA therefore does **no automatic retries** on punch endpoints. The button is disabled while a request is pending, and the employee retries manually after seeing the current state. A manual click is always an intentional punch.

**Why defer:**
- Integrity is already guaranteed.
- Keys cost about half a day of a 3-day schedule, for 2 columns, 2 indexes, header validation, replay and concurrent-duplicate branches, a cross-operation reuse check, client retry logic and about 6 tests.
- Fewer states make the flow easier to reason about and change.

**When to add keys:** a client with automatic or offline retries, such as a mobile app, a kiosk, or third-party integrations through the API.

**Ready design for that moment:**
- Store the key on the `Shift` row as `ClockInRequestId` and `ClockOutRequestId`.
- Enforce it with unique indexes `(TenantId, EmployeeId, ClockInRequestId)` and `(…, ClockOutRequestId) WHERE NOT NULL`.
- Require an `Idempotency-Key` header on the punch endpoints.
- A replay returns the original shift without calling the time provider.
- A key reused across operations gets `409 idempotency_key_reused`.
- It is additive: no breaking change for existing clients if the header is introduced as optional first.

**Alternatives considered:**

| Alternative | Pros | Cons |
|---|---|---|
| Keys on the Shift row now | Correct retry responses; safe automatic retries | Time and complexity, as above |
| Generic `IdempotencyRecords` table with middleware | Reusable for any endpoint; byte-identical replays | Extra write, a 2-table transaction, a cleanup job and in-flight locking. Overkill for two endpoints. |

## 4. Tenant isolation

Isolation is enforced in four layers, and each one fails closed.

1. **Tenant resolution.**
   - `ITenantContext.TenantId` is read **only from the `tenant_id` claim** of the authenticated cookie.
   - It is never read from the route, query, body or headers.
   - Authenticated requests without the claim get a 403 from middleware.
2. **EF global query filters.**
   - `HasQueryFilter(e => e.TenantId == _tenantContext.TenantId)` applies to `Employee`, `Shift` and `ApplicationUser` queries outside Identity sign-in.
   - With no tenant (for example a background or anonymous context), the filter matches nothing.
   - `IgnoreQueryFilters()` is allowed only in seeding and in the sign-in lookup, and each use is grep-able and commented.
3. **A write guard, implemented as a `SaveChanges` interceptor.**
   - For an `Added` tenant-owned entity, `TenantId` is stamped from the context, or the write throws if it differs.
   - For a `Modified` entity, the write throws if `TenantId` changed.
   - DTOs never carry `TenantId`.
4. **Database composite FKs.** `(TenantId, EmployeeId)` and `(TenantId, UserId)` make a cross-tenant reference physically impossible, even with a bug in layers 1 to 3.

Other rules:
- Lookup by id of another tenant's resource returns **404** (not 403), which leaks no existence information.
- Integration tests:
  - Tenant A's admin can't list, read, update or deactivate tenant B's employees.
  - They can't see tenant B's shifts.
  - An employee can't read another employee's shifts through any endpoint.

**D7: shared DB with `TenantId` and filters**, as decided in analysis section 8.
- SQL Server Row-Level Security (`SESSION_CONTEXT` set per connection) is the planned defense-in-depth upgrade.
- It isn't in the MVP: connection-interceptor plumbing and testing it costs more than it is worth for a 3-day build.

## 5. Authentication and authorization

**Authentication:** ASP.NET Core Identity (`AddIdentityCore` + `SignInManager`), using **cookie authentication**.
- **Cookie settings:**
  - `HttpOnly`, `Secure`, `SameSite=Strict`.
  - 8 h sliding expiration, non-persistent.
  - The cookie name has the `__Host-` prefix in production.
- **API behaviour:** API requests get `401` and `403` responses instead of redirects (`Events.OnRedirectToLogin` and `OnRedirectToAccessDenied` are overridden).
- **Claims issued at sign-in:**
  - `sub` (user id), `tenant_id`, `role`(s), `employee_id` (if the user has an Employee record).
  - Implemented with a custom `IUserClaimsPrincipalFactory`.
- **Lockout:** 5 failed attempts lock the account for 15 min.
- **Login failures:**
  - Unknown email, wrong password and locked account all return the same `401 invalid_credentials`, so accounts can't be enumerated.
  - A locked account is logged server-side.
- **Deactivated tenant or employee:**
  - Sign-in is refused for an inactive employee or tenant.
  - The `SecurityStamp` is rotated on deactivation, and `SecurityStampValidator` runs every 1 min, so existing cookies die within a minute.
  - **And** the punch use cases re-check `Employee.IsActive` from the DB, which makes punch checks immediate.
- **Passwords:** Identity defaults, minimum length 10. The admin sets an initial password when creating an employee; there is no email infrastructure, which is a documented limitation.
- **CSRF:**
  - `SameSite=Strict`.
  - No CORS policy: in dev the SPA is served same-origin through the Vite proxy.
  - Middleware requires the custom header `X-Requested-With: XMLHttpRequest` on every non-GET `/api` request. Browsers can't send that header cross-site without a CORS preflight, and the preflight would fail.

**Authorization:**
- **Fallback policy:** authenticated. Every endpoint is protected unless it is marked `AllowAnonymous`; only `POST /api/auth/login` and the health endpoints are.
- **Policy `Employee`:** requires an `employee_id` claim. It applies to `/api/attendance/*`.
- **Policy `TenantAdmin`:** requires the role `TenantAdmin`. It applies to `/api/admin/*`.
- **Resource ownership:** the employee endpoints take **no** employee id parameter. The employee is always `ICurrentUser.EmployeeId` from the claims, so a horizontal privilege escalation has no parameter to tamper with.

**D8: cookies + Identity rather than JWT bearer.**
- A same-origin SPA with an `HttpOnly` cookie keeps tokens away from JavaScript. That gives better XSS posture, with no refresh-token logic, and revocation via security stamp is built in.
- JWT is worth it only for third-party or mobile clients or for cross-origin APIs; none of those exist yet.
- External SSO (OIDC per tenant) is the production path, and it plugs into the same cookie scheme.
- *Trade-off:* cookies require CSRF defence (above) and sticky Data Protection keys (DB key store, section 3).

## 6. API contracts

General conventions:
- JSON with camelCase.
- Times are ISO-8601 with an offset, for example `"2026-12-04T08:01:12.3456789+01:00"`.
- Durations are given as `durationSeconds` (integer), for payroll.
- Errors are **RFC 9457 ProblemDetails** with extensions `code` (stable machine-readable) and `traceId`.
- Range queries take **Zurich-local dates**: `from` and `to` as `yyyy-MM-dd`, inclusive.
  - They are converted to instants with the Europe/Zurich tz rules, which is DST-correct.
  - The maximum span is 62 days, giving 400 `range_too_large` otherwise.
  - Because the span is bounded, these endpoints don't need pagination (D10).

**Auth**

| Method & path | Request | Success | Errors |
|---|---|---|---|
| `POST /api/auth/login` | `{ "email", "password" }` | `204` + cookie | `400 validation_failed`, `401 invalid_credentials`, `429 rate_limited` |
| `POST /api/auth/logout` | none | `204` | none |
| `GET /api/me` | none | `200 { userId, email, displayName, roles[], employeeId?, tenant: { id, name, timeZoneId } }` | `401` |

**Attendance** (policy `Employee`; the employee comes from the claims)

| Method & path | Request | Success | Errors |
|---|---|---|---|
| `GET /api/attendance/status` | none | `200 { state: "clockedIn" \| "clockedOut", openShift?: Shift }` | `401`, `403` |
| `POST /api/attendance/clock-in` | **no body** | `201 Shift` + `Location` | `403 employee_inactive`, `409 already_clocked_in` (body includes `openShift`), `429`, `503 time_source_unavailable` (+`Retry-After` when known), `503 time_source_invalid`, `503 time_source_inconsistent` (the time is earlier than the previous clock-out; section 16) |
| `POST /api/attendance/clock-out` | **no body** | `200 Shift` | `403 employee_inactive`, `409 not_clocked_in` (body includes `lastShift`, or null), `429`, `503 time_source_unavailable` (+`Retry-After` when known), `503 time_source_invalid`, `503 time_source_inconsistent` |
| `GET /api/attendance/shifts?from&to` | query | `200 { items: Shift[] }`, newest first | `400 range_too_large` / `validation_failed` |

`Shift` has this shape:

```json
{ "id": "…", "clockInAt": "2026-12-04T08:01:12.34+01:00", "clockInSource": "timeapi.io",
  "clockOutAt": null, "clockOutSource": null, "durationSeconds": null,
  "isOpen": true, "isOverdue": false, "needsReview": false }
```

**Admin** (policy `TenantAdmin`, scoped to the caller's tenant)

| Method & path | Request | Success | Errors |
|---|---|---|---|
| `GET /api/admin/employees?includeInactive=false` | none | `200 { items: [{ id, displayName, email, employeeNumber?, isActive, isAdmin, isClockedIn }] }` | none |
| `POST /api/admin/employees` | `{ email, displayName, employeeNumber?, initialPassword, isAdmin }` | `201` + `Location` | `400 validation_failed`, `409 email_taken`, `409 employee_number_taken` |
| `PUT /api/admin/employees/{id}` | `{ displayName, employeeNumber? }` | `200` | `404`, `409 employee_number_taken` |
| `POST /api/admin/employees/{id}/deactivate` | none | `204` | `404`, `409 employee_has_open_shift`, `409 cannot_deactivate_self` |
| `POST /api/admin/employees/{id}/activate` | none | `204` | `404` |
| `GET /api/admin/shifts?from&to&employeeId?` | query | `200 { items: [Shift + { employeeId, employeeName }] }` | `400 range_too_large`, `404` for an unknown employee |

**Ops**

`GET /health/live` and `GET /health/ready` are anonymous.
- `ready` checks the DB.
- `ready` **excludes the time provider**, so a provider outage doesn't make an orchestrator kill otherwise healthy instances.
- Circuit state is visible in logs and metrics instead.

**D9: explicit state-transition endpoints (`/deactivate`, `/activate`) instead of `PUT { isActive }`.** Each transition has its own rule (no open shift, not yourself), its own audit point and its own error codes. A generic PUT would hide those rules.

**D10: bounded date ranges instead of pagination.**
- A 62-day cap is predictable and simple for payroll periods.
- Keyset pagination can be added if tenants grow large.
- CSV export, if time allows, would reuse the same query.

**D11: `isOverdue`** means "open longer than `Attendance:OverdueAfterHours`", default 16.
- It needs "now". It is computed in the Api layer with the injected `TimeProvider` and is **display-only**: it is never persisted and never used for a punch.
- Same rule as D5, and DECISIONS.md documents it.

## 7. Clock In and Clock Out flows

Shared request pipeline:
- authentication cookie
- tenant middleware
- CSRF header check
- rate limiter (per-user fixed window, default 10 punches/min, configurable)
- use case

**Clock In**

```
1. Read phase (no transaction; EF opens/closes the connection per command)
   a. employee = Employees.Find(currentUser.EmployeeId)         -- tenant-filtered
      └ missing/inactive → 403 employee_inactive
   b. open = Shifts.FindOpen(employee)
      └ found → 409 already_clocked_in { openShift }. No time call (saves quota).
   c. previous = Shifts.FindLatest(employee)                     -- closed, since none is open
2. Time phase (NO DB connection or transaction held)
   ts = await timeSource.GetCurrentAsync(ct = RequestAborted)
      └ TimeSourceUnavailableException → 503 time_source_unavailable (+Retry-After)
      └ TimeSourceInvalidResponseException → 503 time_source_invalid
      → nothing has been written
   ts < previous.ClockOutAt → 503 time_source_inconsistent (overlap), nothing written (section 16)
   Employees.IsActive(employee) re-read → inactive → 403 employee_inactive (section 16)
3. Write phase (one INSERT = one implicit, short transaction)
   shift = Shift.Open(tenant, employee, ts)
   result = shiftRepo.AddOpenShiftAsync(shift, CancellationToken.None)
      Added                       → 201 Created
      UX_Shifts_OpenPerEmployee   → re-read open shift → 409 already_clocked_in { openShift }
                                    (lost a race with a double click or another device)
```

**Clock Out**

```
1. Read phase (no transaction)
   a. employee active check (as above)
   b. open = Shifts.FindOpen(employee) → none → 409 not_clocked_in { lastShift }
      (keep open.Id and open.RowVersion)
2. Time phase (no DB resources held) → 503 on failure, nothing written
3. Domain check: open.Close(ts)
      ClockOutBeforeClockIn → 503 time_source_inconsistent, logged (provider skew/step);
      no write, no clamping
4. Write phase (one UPDATE … WHERE Id=@id AND RowVersion=@rv)
      1 row               → 200 Shift
      0 rows (concurrency)→ re-read → 409 not_clocked_in { lastShift }
                            (another request closed it first)
      CK_Shifts_ClockOutAfterClockIn (547, defence in depth) → 503 time_source_inconsistent
```

**Retry semantics (see D6):**
- The punch endpoints have **no idempotency keys** in the MVP.
- A repeated request can never create a second shift or close one twice; the DB constraints settle it.
- Every 409 carries the current state, `openShift` or `lastShift`, so the client can show the employee exactly where they stand.
- The client **never retries a punch automatically**. The employee retries manually after seeing the current state.

**Transaction boundaries (D12):**
- No explicit transactions.
- Every state change is **one single-row SQL statement**, atomic by itself. Correctness under concurrency comes from **unique indexes, CHECK constraints and the rowversion token**, not from locks.
- The external HTTP call happens strictly **between** the read and write phases, while no connection or transaction is held. A slow provider (up to 8 s) therefore can't hold locks or exhaust the connection pool.
- *Alternative rejected:* `SERIALIZABLE` transaction or `UPDLOCK` around read, HTTP call and write.
  - It would serialise per employee, but it holds locks for up to 8 s of network time.
  - It risks deadlocks and pool starvation, and it violates the approved "no transaction around HTTP" rule.
- *Trade-off:* the "already clocked in" read check is advisory, and races are resolved at write time. The cost is one wasted time-API call in a race, which is acceptable.

**Cancellation (D13):**
- `RequestAborted` is passed to the time call: if the user leaves, don't wait for the time.
- `CancellationToken.None` is used for the single write once a valid timestamp is held.
- This means a record is never left half-written by a cancellation. A client that disconnected after the write sees the recorded shift through `GET /api/attendance/status`, or through the 409 with `openShift` if it clicks again.

**Error mapping (D14):**
- Expected business outcomes are **result types**, mapped to HTTP status in the endpoint:
  - `AlreadyClockedIn`
  - `NotClockedIn`
  - `EmployeeInactive`
  - `ClockOutBeforeClockIn`
- Infrastructure failures are **exceptions**, mapped by a single `IExceptionHandler`:
  - `TimeSourceUnavailableException`
  - `TimeSourceInvalidResponseException`
- *Why the split:* business outcomes are part of the contract and must be handled. Time-provider failures cross many layers and are always handled the same way.

## 8. External time provider (implementation design of the approved policy)

- **Ports:**
  - `IZurichTimeSource` lives in Application: `Task<ZurichTimestamp> GetCurrentAsync(CancellationToken)`.
  - It throws `TimeSourceUnavailableException` on transport, timeout or circuit failures, and `TimeSourceInvalidResponseException` for a bad payload.
- **Implementation:** `ExternalZurichTimeClient` is a typed HttpClient in Infrastructure.
  - It is registered with `AddHttpClient<…>().AddResilienceHandler("zurich-time", …)`.
  - The pipeline, from outer to inner, is: total timeout (8 s) → retry (2, exponential, jitter, transient only: `HttpRequestException`, 5xx, 408, 429, attempt `TimeoutRejectedException`) → circuit breaker → attempt timeout (2 s).
- **Options:**
  - Class `TimeProviderOptions`: `BaseUrl`, `ProviderName`, and `Resilience { AttemptTimeout, MaxRetryAttempts, BaseDelay, TotalTimeout, CircuitBreaker { FailureRatio, MinimumThroughput, SamplingDuration, BreakDuration } }`.
  - Bound from `appsettings.json` and validated at startup with `ValidateDataAnnotations` + `ValidateOnStart`.
  - Cross-field validation:
    - The total timeout must be at least the attempt timeout.
    - The sampling duration must be at least twice the attempt timeout.
- **Response validation, in the client:**
  - HTTPS base URL only.
  - JSON schema check.
  - Time zone equals `Europe/Zurich`.
  - An unambiguous instant: the UTC value or explicit offset is required.
  - The offset is in {+01:00, +02:00} and is consistent with the DST flag when the provider sends one.
  - Then `ZurichTimestamp` is built.
- **Logging, with `LoggerMessage` source-generated logs:**
  - Each attempt failure: provider, attempt number, status code or exception type, elapsed ms.
  - Circuit opened, half-open and closed events.
  - The final failure, with the request's `traceId`.
  - **Never** employee ids, names or emails here; the time client doesn't know who is punching.
  - Default HttpClient header logging is reduced to path and status (`RedactLoggedHeaders` for all headers).
- **Retry-After:** when the circuit is open, the 503 carries `Retry-After` equal to the remaining break duration, rounded up. Otherwise it is a short default of 5 s.
- **Provider choice:** **timeapi.io**, decided by a trial on 2026-12-04. Since 2026-12-05 it is the *primary*, with **time.now** as secondary (section 15).
  - **Endpoint:** `GET https://timeapi.io/api/timezone/zone?timeZone=Europe%2FZurich`. It returns `currentLocalTime` plus an explicit `currentUtcOffset`, so the instant is unambiguous even in the repeated hour when clocks fall back. `isDayLightSavingActive` is cross-checked against the offset.
  - **worldtimeapi.org was rejected:** it reset every connection during the trial.
  - **timeapi.io's reliability:** it answered in about 0.3–1.2 s, but returned a 502 roughly once in five calls, and a live check also saw a 2 s attempt timeout followed by a successful retry. This confirms the retry policy is needed. It is also a known limitation of a free provider with no service-level agreement.
  - **Logging:** Polly's built-in logging category is set to `Critical` in `appsettings.json`, because it writes full stack traces for every timeout and retry. Our own `LoggerMessage` events 1001–1006 cover every attempt, circuit transition and final failure, without personal data. Polly's metrics are unaffected.

## 9. Frontend design (brief)

**Stack:** `web/`, built with Vite, React and TypeScript, and React Router.
- No state library: a small `AuthContext` plus `fetch` wrappers.
- In dev, Vite proxies `/api` → API, giving same-origin cookies. In production the API serves `web/dist` as static files.

**API client:**
- It always sends `X-Requested-With`.
- It parses ProblemDetails, and maps `code` to a friendly message.

**Punch button:**
- It is disabled while a request is pending, which prevents double clicks.
- **No automatic retry** (D6). On a network error it reloads the status and shows the real current state; the employee decides whether to click again.
- A 409 is handled as reconciliation: it shows the `openShift` or `lastShift` from the response and refreshes the status.
- It shows the server's recorded time.
- On 503 it shows *"Not recorded — time service unavailable, please try again"*.
- It never shows or sends a client time.

**Pages:**
- `/login`
- `/` (employee): status, the button, and the shift list for the current week
- `/admin/employees`: list, create, edit, activate and deactivate
- `/admin/shifts`: date range, employee filter, overdue highlighted

## 10. Testing (maps to the design)

**Unit tests:**
- `Shift.Open` and `Close` invariants: Close before ClockIn, closing an already-closed shift.
- `ZurichTimestamp` offset validation.
- DST durations: fall-back 9 h and spring-forward 7 h.
- Use-case branching with fake ports: a 409 skips the time call and carries the current shift; a time failure means no repository write.
- Time client:
  - parsing and validation cases
  - retry on 5xx then success
  - no retry on 400
  - attempt timeout
  - total-timeout bound
  - circuit opens and fails fast
  - options validation failures

**Integration tests** (real SQL Server):
- Happy path.
- 20 parallel clock-ins: exactly 1 row, the rest 409 with `openShift`.
- Parallel clock-outs: exactly 1 succeeds, the rest 409 with `lastShift`.
- Clock-in while already clocked in, sequentially: 409 with the existing `openShift` and no time-API call.
- Time failure: 503 and **zero rows**.
- Inactive employee.
- Cross-tenant isolation (each admin and employee endpoint).
- Employee → admin endpoint: 403.
- Unauthenticated: 401.
- Missing CSRF header: 400 or 403.
- Migration applies cleanly.

**Build-time guard:** the banned-API analyzer (section 1).

## 11. Configuration summary (`appsettings.json` sections)

- `ConnectionStrings:Attendance`: from user-secrets or an env var. The README gives the docker-compose value.
- `TimeProvider:*`: section 8.
- `Attendance:OverdueAfterHours` (16).
- `RateLimiting:Punch` (10/min/user) and `RateLimiting:Login` (5/min/IP).
- `Auth:CookieLifetimeHours` (8), `Auth:SecurityStampValidationMinutes` (1).
- `Seed:Enabled`: Development only. It seeds 2 tenants, each with 1 admin and 2 employees, and documented demo passwords.

## 12. Implementation notes (step 4, persistence)

Decisions taken while implementing, where the code refines this design:

- **`ApplicationUser` has no global query filter**, unlike section 4, layer 2.
  - ASP.NET Core Identity looks users up by email at sign-in, before a tenant is known. `UserStore` can't use `IgnoreQueryFilters()` for that lookup.
  - Users are therefore reached only through `Employee`, which is filtered, or by the id from the user's own claims. The composite FK `FK_Employees_Users (TenantId, UserId)` keeps user and employee in one tenant.
  - The write guard covers `Employee`, `Shift` and `Tenant`, not Identity's own updates such as the failed-login counter during sign-in.
- **Email is unique in the database:** `EmailIndex` is a filtered unique index, not just Identity's `RequireUniqueEmail` check in code. Two concurrent "create employee" requests can't both succeed.
  - *Trade-off:* creating an employee with an email used in another tenant fails with `email_taken`, which reveals that the address exists somewhere. This follows from analysis A3 (one user, one tenant) and is documented as a known limitation.
- **No `EnableRetryOnFailure`** on the SQL Server connection.
  - A transparent retry of an INSERT whose first attempt had actually committed would turn a successful clock-in into "409 already clocked in".
  - Transient database errors surface as 500 and the employee retries manually. A production deployment can add a targeted retry for reads only.
- **`RowVersion`** is an EF shadow property, and **ids** are generated by EF (sequential GUIDs) on insert. Neither is part of the domain classes.
- **READ_COMMITTED_SNAPSHOT** is switched on by `DatabaseInitializer` after migrating, not by a migration, because `ALTER DATABASE` can't run in a migration's transaction. A production deployment applies it once in its database setup.
- **Demo data seeding:** two tenants, each with an admin (TenantAdmin + Employee) and two employees, and **no shifts**. A seeded punch would be a fabricated time that didn't come from the time API.

## 13. Implementation notes (step 5, API)

Decisions taken while implementing, where the code refines this design:

- **Extra endpoints:**
  - `GET /api/attendance/shifts/{id}` is the target of the clock-in `Location` header. Another employee's shift is 404.
  - `GET /api/me` returns `{ userId, email, displayName, roles, employeeId, tenant }` for the SPA.
- **Error codes added to section 6:**
  - `401 unauthenticated` for any anonymous request. The fallback policy also covers unknown routes, so they return 401, not 404.
  - `403 forbidden` when the role or policy is missing.
  - `403 tenant_missing` when a signed-in principal has no tenant claim.
  - `400 csrf_header_missing` when a non-GET request lacks `X-Requested-With`.
  - `429 rate_limited` with `Retry-After`.
- **Clock-out race:**
  - If the `RowVersion` check fails because another request closed the shift first, the result is `409 not_clocked_in` with the latest shift.
  - A CHECK violation (547 on `CK_Shifts_ClockOutAfterClockIn`) maps to `503 time_source_inconsistent`, the same as the domain check.
- **Sign-in:**
  - It is refused (the generic `401 invalid_credentials`) when the tenant or employee is inactive. This is checked after the password, so a lockout still counts failed attempts.
  - Deactivation rotates the security stamp, so cookies stop working at the next validation (1 min).
  - The punch use cases re-check `Employee.IsActive` on every call, so punching stops immediately (`403 employee_inactive`).
- **Creating an employee** is the only explicit transaction: Identity user → roles → `Employee`. It calls no external service, so the no-transaction rule for punches is unaffected.
- **Data Protection keys** are stored in the database (migration `AddDataProtectionKeys`), so cookies survive restarts and work across instances.
- **`TimeProvider`** (display-only `isOverdue`) is the same instance that ASP.NET Core uses for cookie expiry and security-stamp checks. It never touches a punch. Integration tests replace it with `FakeTimeProvider`.
- **Rate limits** are fixed windows. Punches are limited per user (10/min) and login per client IP (5/min). Both are configurable under `RateLimiting`.
- **Observed during the step-5 smoke run:**
  - timeapi.io returned `502 Bad Gateway` for about a minute.
  - The API answered `503 time_source_unavailable`, the circuit opened, nothing was written, and the next punch succeeded once the provider recovered.
  - This is the availability trade-off recorded in the analysis. A secondary provider stays a future improvement (DECISIONS.md).

## 14. Implementation notes (step 6, web app)

- **Stack:** Vite, React 19, TypeScript (strict), React Router. There is no state library: `AuthContext` and one `fetch` wrapper (`web/src/api/client.ts`). Tests use Vitest and Testing Library.
- **Same origin in both modes:**
  - In development, Vite proxies `/api` and `/health` to the API.
  - Otherwise `npm run build` writes into the API's `wwwroot`, and the API serves the SPA itself. The output is git-ignored.
  - The SPA fallback route is `{*path:nonfile:regex(^(?!(api|health)(/|$)).*$)}`: client routes get `index.html`, while files and unknown API routes keep their normal 404 or 401 answers.
- **Security headers** (all responses):
  - a strict same-origin CSP (Vite emits no inline scripts)
  - `X-Frame-Options: DENY`
  - `nosniff`
  - `Referrer-Policy: no-referrer`
  - HSTS outside Development
- **Punch button:**
  - It sends no body and no time.
  - It is disabled while pending, with "Getting official time…".
  - No automatic retry (D6).
  - After every attempt, successful or not, it reloads status and shifts before re-enabling.
  - A network error is reported as "unknown whether your punch was recorded", with the reloaded state shown.
  - A 409 shows the `openShift` or `lastShift` from the response as information, not as an error.
- **Browser clock:** it is used only for `zurichToday()`, which chooses the default week shown in date filters. It is formatted in Europe/Zurich and never sent as a time. Range bounds are plain dates the server validates.
- **Display:** times are formatted in Europe/Zurich (`Intl.DateTimeFormat`, `de-CH`) whatever the browser's zone. Durations come from the server (`durationSeconds`).
- **Session expiry:** a 401 on any call except login or `/api/me` signs the SPA out locally and shows the login page.

## 15. Secondary time provider (2026-12-05, D15)

The plan is [2026-12-05-secondary-time-provider.md](2026-12-05-secondary-time-provider.md), approved with the recommended answers.

**D15: sequential failover to a second, independent provider; no time shopping, no cross-check.**
- **Trigger:** on 2026-12-05 timeapi.io was too slow (4–10 s) for more than 10 minutes, and every punch was refused.
- **How it works:**
  - `FailoverZurichTimeSource` asks the primary (timeapi.io) first.
  - It asks the secondary (time.now) only when the primary produced **no valid time**: unavailable or invalid response.
  - It never fails over on `time_source_inconsistent`, which is decided after a valid time was obtained, or on caller cancellation.
- **Separate pipelines:** each provider is a named HttpClient with its own resilience pipeline and circuit breaker. While the primary's circuit is open, punches go straight to the secondary.
- **Time budget:** the approved 8 s is split, primary 4.5 s (2 s attempts, 1 retry) and secondary 3.5 s (1.5 s attempts, 1 retry). Startup validation requires the budgets to add up to at most `TimeProvider:TotalTimeout`, and an outer deadline enforces it at runtime.
- **When both fail:** the result is `time_source_invalid` only if both answered with invalid data, otherwise `time_source_unavailable`. `Retry-After` is the shorter break if both circuits are open; otherwise the default.
- **time.now validation:** zone `Europe/Zurich`; `datetime` with an explicit offset; `utc_offset`, `dst`, `utc_datetime` and `unixtime` must agree with it (within 1 s); then the tz-rule check in `ZurichTimestamp`.
- **Alternatives rejected:**

  | Alternative | Why rejected |
  |---|---|
  | Parallel ("hedged") requests | Twice the provider calls, and a "which answer wins" rule |
  | Cross-checking both providers on every punch | Twice the calls and latency, plus a tolerance rule to define |
  | Raising the timeout instead | Longer waits that don't help when the provider is down |

- **Trade-offs:**
  - The primary loses one retry.
  - Clock-in and clock-out can come from different providers, so a duration can be off by the providers' clock difference (normally well under 1 s).
  - time.now has no SLA, and its terms are contradictory about commercial use.
  - `Secondary:Enabled = false` restores the single-provider policy.
- **Attribution:** the web app footer links both providers.

## 16. Review fixes (2026-12-05)

Plan: [2026-12-05-review-fixes-payroll-integrity.md](2026-12-05-review-fixes-payroll-integrity.md). These fixes add no time source, fallback or transaction.

- **No overlapping shifts.** A clock-in reads the latest (closed) shift with the open-shift check. After the time call, a time earlier than its `ClockOutAt` returns `503 time_source_inconsistent` and writes nothing. This is the same rule as a clock-out before the clock-in. Equal instants are allowed. The other provider isn't asked (no time shopping, D15). It matters since D15, because consecutive punches can come from providers with different clocks.
- **Deactivation vs clock-in race.**
  - A clock-in re-reads `IsActive` (fresh, untracked: `IEmployeeRepository.IsActiveAsync`) right before its insert.
  - `DeactivateAsync` checks for an open shift again after saving. If a concurrent clock-in won, it reactivates the employee and returns `409 employee_has_open_shift`.
  - Clock-out still requires an active employee. Allowing it for inactive employees was proposed and not approved.
- **No cached time.** Both providers are asked with `Cache-Control: no-cache, no-store` and `Pragma: no-cache`. A response with `Age` > 0 is `time_source_invalid`, so the primary fails over.
- **Forgotten clock-outs are visible.**
  - `GET /api/admin/shifts` also returns open shifts that started before `from`. The employee's own list is unchanged.
  - Shift DTOs get `needsReview`: closed, and longer than `Attendance:OverdueAfterHours`. It is display-only and computed from the two instants, without "now" (like D11).

## 17. Controllers and CI (2026-12-05, D16)

Plan: [2026-12-05-hand-in-fixes.md](2026-12-05-hand-in-fixes.md).

- **D16: controllers instead of minimal APIs.** Decided by the developer.
  - `AuthController` handles `/api/auth/*` and `/api/me`.
  - `AttendanceController` handles `/api/attendance/*`, under the `Employee` policy.
  - `AdminEmployeesController` and `AdminShiftsController` handle `/api/admin/*`, under the `TenantAdmin` policy.
  - Routes, request and response shapes, status codes and ProblemDetails `code`s are unchanged. The existing integration tests passed without edits.
  - Every action has exactly one of `[Authorize]` (action or controller) or `[AllowAnonymous]`. The fallback policy still protects anything else.
  - `[ApiController]` binding errors go through `InvalidModelStateResponseFactory` to `400 validation_failed`.
  - Actions return `IResult`, so `ApiProblems` and the 503 time-source result are shared with middleware.
- **The TenantAdmin policy also requires an active employee.** `ActiveEmployeeRequirement` re-reads `IsActive` on each admin request, so a deactivated admin is refused at once instead of after the security-stamp interval.
- **Clock-in conflict:** if the competing shift is already closed again, the 409 carries `openShift: null` instead of failing with 500.
- **CI:** `.github/workflows/ci.yml` runs the .NET build and all tests (SQL Server 2022 service container) and the web test, lint and build.
