# Attendance (Time Clock) System: Requirements Analysis and Architecture Plan

- **Date:** 2026-12-03
- **Status:** Approved. No implementation yet; this is analysis and plan only.
- **Author:** Analysis prepared with Claude Code (plan mode), reviewed and amended by the developer.

## Context

This is a home assignment for a production-minded, multi-tenant SaaS time clock where employees clock in and out of shifts:
- Stack: ASP.NET Core, SQL Server and React. The backend is the focus.
- The first customer is in Zurich.
- Payroll will later be computed from the stored data; payroll itself is out of scope.
- Hard constraint: every Clock In and Clock Out timestamp must come from an **external time API for Europe/Zurich**. The browser clock and the server's local clock must never be used to record a punch.

Deliverables:
- A GitHub repo with full commit history.
- A README covering local setup, including the database.
- DECISIONS.md, including a short production chapter.
- The Claude Code work products: CLAUDE.md, the `.claude/` folder and plan documents.

Starting point:
- An empty `src/AttendanceManagement` class library and an `tests/AttendanceManagement.Tests` xUnit project.
- Both target `net9.0`.

Decisions made while planning:
1. **Local SQL Server** runs in Docker Desktop through docker-compose, using the `mcr.microsoft.com/mssql/server` image. SQL Server doesn't run natively on Apple Silicon.
2. **Time API failure policy** (developer-specified, detailed in section 7):
   - One external provider behind a resilient typed HttpClient.
   - If no valid timestamp is obtained, return HTTP 503 and write nothing.
   - No fallback to any clock, no cache and no queue.
   - A secondary provider and an audited manual correction workflow are *future* improvements.
3. **Documentation language:** English.

---

## 1. Requirements: explicit vs. proposed

**Explicit, from the assignment:**

| # | Requirement |
|---|---|
| E1 | Employees clock in and clock out of a shift. |
| E2 | Multi-tenant SaaS: each company manages its own employees. |
| E3 | The first customer is in Zurich. |
| E4 | The stored data must be enough to compute payroll later. Payroll itself is out of scope. |
| E5 | Backend in ASP.NET Core, database in SQL Server, frontend in React. A simple UI is enough. |
| E6 | Every punch timestamp comes from an external API for Europe/Zurich. The browser and server clocks are forbidden for recording. |
| E7 | Treat the system as a production product. |
| E8 | Deliverables: repo with history, README with local setup including the DB, DECISIONS.md with a production chapter, and the Claude Code artifacts (CLAUDE.md, `.claude/`, plans). |

**Implied requirements, needed to make the explicit ones work:**
- Authentication.
- Tenant isolation.
- An admin role, so a company can manage its employees.
- Employees can view their own shifts.
- Admins can view their tenant's shifts, so the data is usable for payroll.

**Proposed enhancements.** Each is marked as in the MVP or deferred.

| Enhancement | MVP? |
|---|---|
| Health checks (liveness, plus readiness covering the DB) | Yes, cheap |
| Structured logging with correlation id | Yes |
| ProblemDetails error contract | Yes |
| Rate limiting on login and punch endpoints | Yes, a few lines |
| Account lockout on login | Yes, built into Identity |
| Flag shifts open longer than N hours ("possibly forgotten clock-out") | Yes, read-side only |
| CSV export of shifts for payroll | Maybe, if time allows |
| Audited manual correction workflow | **Future** |
| Independent secondary time provider | **Future** |
| Idempotency-Key header | Future. The DB invariants already make retries safe. |
| SSO/OIDC per tenant, password reset by email, tenant self-signup | Future |
| SQL Server Row-Level Security as defense in depth | Future |
| Geo-fencing, kiosk/PIN mode, buddy-punching prevention | Out of scope |

## 2. Non-functional requirements

- **Correctness and auditability come before availability.** Payroll depends on this data. A wrong timestamp is worse than a rejected punch, which is why the system fails closed.
- **Tenant isolation:** no cross-tenant read or write, enforced in more than one layer.
- **Security:** authentication, authorization by role, no client-supplied time, tenant, or employee id, and protection of PII.
- **Latency:** a punch normally takes under 1 s. The worst case is bounded at about 8 s by the total timeout.
- **Observability:** structured logs, time-provider failures and the circuit state are visible, and health endpoints exist.
- **Testability:** the time source sits behind an interface so tests are deterministic. HTTP behaviour is tested with a fake handler.
- **Portability and reproducibility:** one `docker compose up` brings up SQL Server. EF Core migrations create the schema.
- **Compliance awareness:**
  - Swiss data protection law (revFADP/nDSG), and GDPR if employees are EU residents.
  - Swiss labour law requires working-time records and retention for about 5 years (ArG/ArGV 1).
  - These are documented, not fully built.

## 3. Ambiguities and assumptions

| # | Ambiguity | Assumption, confirm with business |
|---|---|---|
| A1 | Who creates tenants? | A seeded platform setup or a dev seed script creates them. There is no self-signup. |
| A2 | How do employees authenticate? | Each employee has their own login (email and password). A kiosk or PIN mode is out of scope. |
| A3 | Roles? | `TenantAdmin` manages employees and views every shift in the tenant. `Employee` punches and views their own shifts. One user belongs to exactly one tenant. |
| A4 | Is Europe/Zurich fixed for every tenant, or just the first customer's zone? | It is the global recording zone, per the constraint. Tenants get a `TimeZoneId` column defaulting to `Europe/Zurich`, and only that value is supported now. |
| A5 | Breaks and multiple shifts per day? | Several shifts per day are allowed. A break is the gap between shifts. There is no separate break model. |
| A6 | Forgotten clock-out? | The shift is never closed automatically, because closing it would invent a time. Shifts open longer than a configurable limit (default 16 h) are flagged for the admin. Fixing them needs the future correction workflow. |
| A7 | Can admins edit punches? | Not in the MVP. Records are immutable once closed. Corrections are a future audited workflow. |
| A8 | Is a short delay between the click and the API's answer acceptable as the recorded time? | **Yes. A small, bounded delay (at most about 8 s) is acceptable, pending business confirmation.** |
| A9 | Precision and rounding? | Store second precision or finer. Rounding is a payroll rule, not a recording rule. |
| A10 | Deactivated employee with an open shift? | Deactivation is blocked while a shift is open. Alternatively the admin is warned. MVP: block with a 409. |
| A11 | Which date does a shift that crosses midnight belong to? | Store instants. Reports group by the Zurich-local clock-in date. Payroll can split by day later, because the instants are exact. |
| A12 | UI language? | English. Localization is future work. |

## 4. Business invariants

1. An employee has **at most one open shift** at any time.
2. Clock-out requires an open shift. `ClockOut >= ClockIn`, compared as instants.
3. A shift, its employee and its tenant always match: a shift never references an employee from another tenant.
4. A punch time is only ever an external-API timestamp, together with its provider name. It is never supplied by the client.
5. Shift rows are not deleted, and a closed shift is not changed (until the corrections workflow exists).
6. Only active employees can clock in.
7. A failed time lookup changes nothing in the database.

Enforcement of these invariants: in the DB where possible, and in the application everywhere.

| Invariant | DB enforcement |
|---|---|
| 1 | Filtered unique index `(TenantId, EmployeeId) WHERE ClockOutAt IS NULL` |
| 2 | CHECK constraint `ClockOutAt IS NULL OR ClockOutAt >= ClockInAt` |
| 3 | Composite FK `(TenantId, EmployeeId)` to `Employees(TenantId, Id)` |

## 5. Time zone and DST

- **Storage:**
  - Store `datetimeoffset` with the Zurich offset the provider reported (+01:00 for CET, +02:00 for CEST). One column holds both the exact instant and the local wall time.
  - SQL Server compares `datetimeoffset` values by UTC, so ordering and constraints are correct.
  - Also store the provider name (`ClockInSource` and `ClockOutSource`).
- **Duration:** always the difference between instants, never between wall-clock times. Two examples:
  - A shift from 22:00 to 06:00 on the fall-back night (late October) lasts **9 h**.
  - The same shift on the spring-forward night (late March) lasts **7 h**.
  - Both cases get tests.
- **Ambiguous and nonexistent local times:**
  - When clocks fall back, 02:00–02:59 happens twice. When they spring forward, 02:00–02:59 doesn't exist.
  - If a provider returns only a local time without an offset, the instant is ambiguous in the fall-back hour. The chosen provider must therefore return the **UTC instant or the offset** (or a DST flag), and parsing must reject a response it can't resolve.
- **Validation of each provider response:**
  - The time zone is `Europe/Zurich`.
  - The offset is +01:00 or +02:00.
  - The offset agrees with the provider's DST flag, if it sends one.
  - The values parse cleanly.
- **Reporting queries:**
  - Filters such as `from` and `to` take Zurich-local dates. They are converted to instants with `TimeZoneInfo.FindSystemTimeZoneById("Europe/Zurich")`; .NET supports IANA zone ids on every OS.
  - This uses the time zone *rules*, not the clock, so it doesn't violate E6.
- **Never** use `DateTime.Now`, `DateTimeOffset.Now`, or the browser's `new Date()` for a punch. A unit test or analyzer guards the punch code path.

## 6. Concurrency

- **Double click, two tabs, or two devices clocking in at once:**
  - The application check (`no open shift`) runs first, to avoid a wasted API call.
  - The filtered unique index is the real guarantee. A unique violation (SQL errors 2601 and 2627) maps to **409 Already clocked in**.
- **Concurrent clock-outs:** use a conditional update, `UPDATE … SET ClockOutAt=@t WHERE Id=@id AND ClockOutAt IS NULL`, or EF with a `rowversion` concurrency token. Zero affected rows maps to **409 Not clocked in**.
- **Ordering:**
  - Read the open shift, without a transaction.
  - Call the time API, with no transaction or locks open.
  - Run a short write transaction that relies on the constraints above.
  - A race during the API call is resolved by the DB constraints.
- **Clock-out time earlier than clock-in:**
  - This can happen through provider skew, or when the provider's clock steps backwards.
  - The CHECK constraint and an application check reject it with 503 or 409, and it is logged.
  - The time is not clamped, because clamping would fabricate a time.
- **Multiple API instances:** the app is stateless. Data Protection keys (used for auth cookies) must be shared in production; this is noted in the production chapter.

## 7. External time API: failure policy (specified by the developer)

**Mechanism.** A typed `HttpClient` (for example `ExternalZurichTimeClient`) implements `IZurichTimeSource.GetCurrentAsync(ct)` and returns `ZurichTimestamp(DateTimeOffset Value, string Source)`. The client uses `Microsoft.Extensions.Http.Resilience`, with values bound from the `TimeProvider:Resilience` section in appsettings:

| Setting | Value |
|---|---|
| Attempt timeout | **2 s** per attempt |
| Retries | **up to 2 extra attempts**, only for transient failures: HttpRequestException, 5xx, 408, 429 and per-attempt timeouts |
| Backoff | **exponential with jitter** |
| Total request timeout | **8 s** across all attempts |
| Circuit breaker | Opens after the failure ratio crosses a threshold within a sampling window, then fails fast during its break duration |

Notes on these settings:
- Three attempts of 2 s plus backoff fit inside 8 s. The total timeout is the hard bound on how long a user waits.
- For the circuit breaker, Polly validation requires the sampling duration to be at least twice the attempt timeout.
- All values come from configuration and are validated at startup with `ValidateOnStart`.

**Outcomes.**
- **Valid timestamp:** proceed.
- **Failure:** any of these counts:
  - timeout
  - exhausted retries
  - open circuit
  - DNS or TLS failure
  - non-success status
  - malformed JSON
  - wrong zone
  - offset other than +01:00 or +02:00
  - an ambiguous local time
- **On failure the API returns HTTP 503** as a ProblemDetails response, for example: *"The official time service is temporarily unavailable. Your clock-in was NOT recorded. Please try again in a moment."* A `Retry-After` header is added when the circuit is open.
- **No database writes** happen on failure.
- **No fallback** to the server clock, the browser time, a cached timestamp, or a "last known plus elapsed" anchor. **No queue.**
- **Logging:**
  - Log each failed attempt and the final failure, with the provider, attempt number, status or exception type, elapsed time and circuit state.
  - Use only an opaque correlation or request id. Don't log employee names, emails or other PII, and don't log tokens or cookies.
  - The client also suppresses the default `HttpClient` logging of headers.
- **The database transaction never wraps the HTTP call** (section 6).

**Candidate providers.** Free, no-key options include worldtimeapi.org, which returns `datetime` with offset, `utc_datetime` and `dst`, and timeapi.io, which returns local time plus `dstActive`. The choice is confirmed with a short spike during implementation. It must return an unambiguous instant or offset over HTTPS. Free providers have no SLA, which is a known limitation.

**Accuracy concerns, for DECISIONS.md:**
- The recorded time is when the provider answered, not when the user clicked. The gap is the network round-trip plus retries, at most about 8 s.
- The provider's own clock accuracy is out of our control.
- There may be a step change if the provider resyncs.

**Availability vs. integrity:**
- Failing closed means a provider outage becomes a punch outage: employees can't clock in or out.
- During a long outage, punches are lost and supervisors must reconstruct them manually. That is a payroll and compliance risk.
- This trade-off was chosen deliberately, and DECISIONS.md documents the business impact.
- Mitigations are future work:
  - a **secondary independent provider**
  - an **audited manual correction workflow** for an admin to enter a missed punch with a reason, recorded as a correction rather than an API punch
  - a paid provider with an SLA, and alerting on circuit-open

**Alternatives considered:**

| Alternative | Why rejected |
|---|---|
| Server clock (NTP-synced) | Forbidden by the constraint. |
| Synced anchor plus monotonic stopwatch | Survives outages, but arguably breaks the letter of the constraint. |
| Cache the last timestamp | Fabricates time. |
| Queue and stamp later | Records the wrong time. |
| Accept the browser's time | Forbidden, and the client can tamper with it. |
| Secondary provider now | Deferred to keep the MVP small. Disagreeing clocks between providers add their own edge cases. |

## 8. Multi-tenancy

**Options:**

| Approach | Pros | Cons |
|---|---|---|
| **Shared DB plus `TenantId` column** (chosen) | Simple, cheap, one migration path, easy cross-tenant ops | A missed filter means a data leak. Isolation is in software. |
| Schema per tenant | Some isolation | Migration fan-out, EF model caching complexity |
| Database per tenant | Strong isolation, per-tenant restore and residency | Ops cost, connection management, provisioning. Overkill for the MVP. |
| Shared DB plus SQL Server RLS | DB-enforced isolation | Session context plumbing. Kept as a future defense in depth. |

**Controls in the chosen approach:**
- The tenant is resolved **only from the authenticated principal's claims**, never from the route, body or query.
- An `ITenantContext` is scoped per request.
- EF Core **global query filters** apply on `TenantId` for every tenant-owned entity.
- `TenantId` is set server-side on insert, and DTOs never contain it, to prevent mass assignment.
- Composite FKs include `TenantId`.
- Every index leads with `TenantId`.
- Resource lookups by id return **404**, not 403, for other tenants' resources, so they don't reveal that the resource exists.
- Integration tests check that tenant A can't see or modify tenant B's employees or shifts.

## 9. Security risks and mitigations

| Risk | Mitigation |
|---|---|
| Cross-tenant IDOR | Claims-based tenant, global filters, composite FKs, tests |
| Client-supplied time, tenant or employee | Punch endpoints take **no body**. The identity comes from claims and the time from the provider. |
| Privilege escalation (an employee calling admin APIs) | Role-based authorization policies on the admin endpoint group |
| Credential stuffing or brute force | Identity lockout plus rate limiting on login |
| CSRF (cookie auth) | SameSite=Strict cookies, same-origin SPA through the Vite proxy in dev, and an antiforgery token or custom-header check on state-changing requests |
| XSS | React escaping by default, no `dangerouslySetInnerHTML`, a CSP in production |
| PII in logs | Log only ids and correlation ids. Configure HttpClient logging to drop headers. |
| Secrets in the repo | User secrets or environment variables for the connection string. The dev SA password is clearly dev-only. |
| Time API response tampering or spoofing | HTTPS only, strict schema and range validation |
| Punch endpoint abuse or cost | Rate limit per user, circuit breaker |
| Over-posting on employee create or update | Explicit request DTOs |

## 10. Proposed architecture (minimal, production-oriented)

**Shape:** a single deployable **modular monolith** with two backend projects, plus tests and a SPA. There is no CQRS, MediatR, microservices or message bus, because the domain is small.

```
src/
  AttendanceManagement/          (existing lib) Domain + application services:
                                 Shift, Employee, Tenant, invariants,
                                 IZurichTimeSource, AttendanceService
  AttendanceManagement.Api/      (new) ASP.NET Core host: minimal-API endpoints,
                                 Identity + cookie auth, EF Core DbContext + migrations,
                                 typed time client + resilience, ProblemDetails,
                                 health checks, rate limiting
tests/
  AttendanceManagement.Tests/    unit tests (domain, DST math, time-client parsing/
                                 resilience with fake HttpMessageHandler)
  (integration tests in the same project or AttendanceManagement.IntegrationTests,
   using WebApplicationFactory + the docker SQL Server, fake IZurichTimeSource)
web/                             Vite + React + TypeScript SPA
docker-compose.yml               SQL Server (mcr.microsoft.com/mssql/server:2022-latest)
docs/plans/                      analysis and work plans (this file)
CLAUDE.md, .claude/, DECISIONS.md, README.md
```

**Target framework:** retarget from `net9.0` to **`net10.0` (LTS)**. .NET 9 reached end of support in November 2026, and only the SDK 10 is installed.

**Data model (EF Core, SQL Server):**
- `Tenants(Id, Name, TimeZoneId default 'Europe/Zurich', CreatedAt)`
- Identity `AspNetUsers`, extended with `TenantId`
- `Employees(Id, TenantId, UserId, DisplayName, IsActive, CreatedAt)`, unique `(TenantId, Id)`
- `Shifts(Id, TenantId, EmployeeId, ClockInAt datetimeoffset, ClockInSource, ClockOutAt datetimeoffset NULL, ClockOutSource NULL, RowVersion)`
  - FK `(TenantId, EmployeeId)`
  - filtered unique index on open shifts
  - CHECK `ClockOutAt >= ClockInAt`
  - index `(TenantId, EmployeeId, ClockInAt)`

**Shift rows vs. punch event log:**
- Shift rows were chosen because they make invariant 1 a DB constraint and simplify payroll queries.
- A punch event log is more naturally append-only, but it needs pairing logic, and its invariants are app-only.
- Audit trails and corrections can be added as separate tables later.

**API surface:**
- `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/me`
- `GET /api/attendance/status`
- `POST /api/attendance/clock-in`, returning 201, 409 or 503
- `POST /api/attendance/clock-out`, returning 200, 409 or 503
- `GET /api/attendance/shifts?from&to`, for the employee's own shifts
- Admin endpoints:
  - `GET /api/admin/employees`
  - `POST /api/admin/employees`
  - `PUT /api/admin/employees/{id}`, including activate and deactivate
  - `GET /api/admin/shifts?employeeId&from&to`, with an open-too-long flag
- Health endpoints: `GET /health/live` and `GET /health/ready`. Readiness covers the DB. The time provider isn't included, so that a provider outage doesn't take the pods out.

**Auth choice:**
- ASP.NET Core Identity with **cookie authentication**, served to a same-origin SPA.
- Alternative: JWT bearer. That means token storage in the browser and refresh handling, which is more complexity and XSS exposure. It is worth it only for third-party or mobile clients.
- Production would add OIDC/SSO.

**Frontend:** minimal Vite, React and TypeScript. There are three pages:
- login
- employee: status, a big clock in/out button, and recent shifts
- admin: employee list and add form, and a shifts table

The UI shows the server's response, including 503 messages, and never computes a time.

## 11. Testing strategy

**Unit tests:**
- Domain invariants.
- Duration across DST, for both fall-back and spring-forward.
- Time-client response parsing and validation: wrong zone, bad offset, malformed JSON, missing fields.
- Resilience behaviour through a fake `HttpMessageHandler`:
  - retries on 5xx, then succeeds
  - no retry on 400
  - the per-attempt timeout fires
  - the total 8 s budget is respected
  - the circuit opens after repeated failures and fails fast
  - options binding and validation
- Tests use short configured timeouts or `FakeTimeProvider` where supported, so they stay fast.

**Integration tests** (WebApplicationFactory, SQL Server in Docker, fake `IZurichTimeSource`):
- The clock-in and clock-out happy path.
- Double clock-in returns 409, including the DB-level race by parallel requests.
- Clock-out without an open shift returns 409.
- Time source failure returns 503, and **no row is written**.
- Cross-tenant isolation.
- An employee gets 403 from the admin endpoints.
- A deactivated employee can't clock in.

**Guard:** a test asserts the punch code path doesn't use `DateTime.Now`, `UtcNow`, `DateTimeOffset.Now` or `UtcNow`. Alternatively, a BannedSymbols analyzer on the domain and API projects.

## 12. Delivery plan (each step starts after the developer's go-ahead)

Each step is one or more focused commits, to keep a readable history.
1. **Repo hygiene:**
   - CLAUDE.md with project rules and the **approved constraints**: the time API policy, no clock fallback, no queue, no transaction around HTTP, tenant from claims only, and the invariants.
   - `.claude/settings.json`.
   - Retarget to net10.0.
   - docker-compose for SQL Server.
2. **Domain and time source:**
   - Entities and invariants.
   - `IZurichTimeSource`, and the typed client with configurable resilience.
   - Provider spike.
   - Unit tests.
3. **Persistence:** EF Core, the DbContext with tenant filters, constraints and indexes, the initial migration and a dev seed (2 tenants, 1 admin and 2 employees each).
4. **API:**
   - Identity and cookie auth.
   - Attendance and admin endpoints.
   - ProblemDetails, 409 and 503 mapping.
   - Rate limiting and health checks.
   - Integration tests.
5. **Frontend:** the React SPA.
6. **Docs:**
   - README: prerequisites, `docker compose up -d`, `dotnet ef database update` or migrate-on-start in Development, seed users, and running the API, SPA and tests.
   - DECISIONS.md: decisions, alternatives, edge cases, the time-API section from section 7, what was not built, known limitations, and the production chapter.
7. **Push** to a GitHub repo, created by the user, and grant access to the reviewer.

## 13. Production readiness chapter (outline for DECISIONS.md)

**Already in the code:**
- tenant isolation in multiple layers
- DB-enforced invariants
- fail-closed, resilient time client with configuration
- ProblemDetails
- health checks
- rate limiting and lockout
- structured logs without PII
- migrations
- automated tests

**Still missing for paying customers:**
- Hosting: HTTPS and HSTS, a managed SQL Server with PITR backups, Swiss data residency (for example Azure Switzerland North), and a secrets vault.
- Shared Data Protection key ring for multiple instances.
- CI/CD running migrations and tests.
- OpenTelemetry traces and metrics, with alerts on circuit-open and 503 rate.
- A paid time provider with an SLA, plus a secondary provider.
- The audited correction workflow.
- Audit log.
- Onboarding and SSO, password reset and email.
- Retention policy (about 5 years) and a DPA.
- GDPR/nDSG data-subject processes.
- CSP and security headers.
- Penetration test.
- Load test.
- RLS as defense in depth.
