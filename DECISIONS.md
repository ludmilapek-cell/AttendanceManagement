# Decisions, edge cases and limitations

This document explains **why** the system is built the way it is, what was deliberately left out, and what is
missing before paying customers can use it.

Two detailed documents sit behind it:
- the requirements analysis, [docs/plans/2026-12-03-attendance-system-analysis.md](docs/plans/2026-12-03-attendance-system-analysis.md), with assumptions A1–A12
- the system design, [docs/plans/2026-12-04-system-design.md](docs/plans/2026-12-04-system-design.md), with decisions D1–D15 and implementation notes

## Contents

1. [The constraint that shapes everything](#1-the-constraint-that-shapes-everything)
2. [External time API: failure policy](#2-external-time-api-failure-policy)
3. [Key decisions and alternatives](#3-key-decisions-and-alternatives)
4. [Edge cases](#4-edge-cases)
5. [Assumptions to confirm with the business](#5-assumptions-to-confirm-with-the-business)
6. [What was not built](#6-what-was-not-built)
7. [Known limitations](#7-known-limitations)
8. [Production readiness](#8-production-readiness)
9. [How this was built with Claude Code](#9-how-this-was-built-with-claude-code)

---

## 1. The constraint that shapes everything

> Every Clock In and Clock Out time must come from an external time API for Europe/Zurich. Neither the browser
> nor the server clock may be used.

Payroll is computed from these records, so the design puts **integrity before availability**. A punch that is
rejected can be repeated. A punch that is recorded with an invented time silently corrupts payroll. Five
mechanisms enforce the constraint:

| Mechanism | Where |
|---|---|
| Punch endpoints take **no request body**. The client can't send a time, an employee id or a tenant id. | `Api/Attendance/AttendanceEndpoints.cs` |
| The only punch time type is `ZurichTimestamp`. It can be created only with a Zurich offset (+01:00 or +02:00) that matches the tz rules for that instant, plus the provider name. | `Domain/Time/ZurichTimestamp.cs` |
| **Build-time ban:** `DateTime.Now/UtcNow/Today`, `DateTimeOffset.Now/UtcNow` and `TimeProvider.System` are banned by an analyzer in Domain, Application and Infrastructure. Any use is build error RS0030, and a unit test keeps the ban list from being weakened. | `BannedSymbols.txt`, `Directory.Build.targets` |
| **No fallback except a second external provider:** no server clock, browser time, cached or last-known value, "anchor + stopwatch", or queue. If the primary (timeapi.io) gives no valid time, the secondary (time.now) is asked. | `Infrastructure/Time` |
| A failed time lookup writes nothing and returns `503`. | Section 2 |

"Now" is used in exactly two places, and neither is a punch:
- **The Api layer:** it uses an injected `TimeProvider` for the display-only `isOverdue` flag, and for cookie expiry.
- **The SPA:** it uses the browser date to pick the default week shown in date filters.

Neither value is ever persisted or sent as a punch time.

## 2. External time API: failure policy

### What happens on a punch

```
read (no transaction)  →  time API call (no DB connection held)  →  one single-row INSERT or UPDATE
     409 if the state is wrong     503 if no valid time                409 if a concurrent request won
```

1. **Read:** load the employee and their open shift. If the state is already wrong, answer `409` before calling the time API, to save provider quota.
2. **Time call:** `IZurichTimeSource.GetCurrentAsync(RequestAborted)`. The primary provider is asked first, and the secondary only if the primary gives no valid time (see *Two providers* below). No database transaction, lock or connection is held during the call, so a slow provider can't block other employees or exhaust the connection pool.
3. **Write:** one statement with `CancellationToken.None`. Once a valid time is held, a client disconnect doesn't leave the punch half-done.

### Two providers: primary, then secondary (added 2026-12-05, D15)

- **Primary: timeapi.io.** Always asked first.
- **Secondary: time.now.** Asked **only** when the primary gave no valid time: unavailable (timeout, retries exhausted, circuit open, transport error, error status) or an invalid response.
- **No "time shopping".** The two are never both asked so that one answer can be picked, and a valid primary time is never replaced.
  - The secondary is not asked on `time_source_inconsistent` (a valid time that is earlier than the clock-in), because asking for a time that "fits better" would be choosing the time.
  - It is not asked when the employee's request was cancelled.
- **Each punch stores the provider that answered** in `ClockInSource` / `ClockOutSource`.
- **Why:** on 2026-12-05 timeapi.io answered in 4–10 s, or not at all, for more than 10 minutes, and every punch was refused. With the secondary, punches during such an outage take about 4.5 s until the primary's circuit opens, then about 0.3 s.
- **The plan and alternatives:** [docs/plans/2026-12-05-secondary-time-provider.md](docs/plans/2026-12-05-secondary-time-provider.md).

### Resilience settings (under `TimeProvider`, validated at startup)

Each provider has its own HttpClient, retry policy and circuit breaker:

| Setting | Primary (timeapi.io) | Secondary (time.now) | Why |
|---|---|---|---|
| Attempt timeout | 2 s | 1.5 s | They normally answer in 0.3–1.2 s and about 0.3 s |
| Retries (transient only: `HttpRequestException`, 5xx, 408, 429, attempt timeout), exponential backoff with jitter | 1 | 1 | Free providers fail intermittently. Jitter avoids synchronized retries. |
| Provider budget | 4.5 s | 3.5 s | Together they fit the approved 8 s |
| Circuit breaker | 50 % failures (at least 4 calls in 30 s) opens it for 15 s | same | During an outage, that provider is skipped instantly |
| **Overall total** | **8 s** | | The hard upper bound on how long an employee waits |
| Provider `Retry-After` | ignored | ignored | Keeps the worst case bounded by our own settings |

Startup validation (`ValidateOnStart`) rejects inconsistent values:
- the providers' budgets must add up to at most the overall total
- each budget must be at least its attempt timeout
- each sampling window must be at least twice its attempt timeout
- both base URLs must be HTTPS
- the two provider names must differ

With `TimeProvider:Secondary:Enabled = false`, the system behaves as originally built: one provider, which can then be given 2 retries and the full 8 s.

### Response validation

A response is accepted only if all of these hold:
- the zone is `Europe/Zurich`
- the local time and its **explicit UTC offset** parse cleanly
- the offset is +01:00 or +02:00
- the offset matches the provider's DST flag
- the offset matches the tz rules for that instant
- for time.now: its `utc_offset`, `utc_datetime` and `unixtime` fields agree with the local time (within 1 s)
- the response doesn't come from a cache: requests send `Cache-Control: no-cache, no-store` and `Pragma: no-cache`, and a response with an `Age` header above 0 is refused. A cached answer would be an old time that passes every other check. (Checked 2026-12-05: neither provider sends `Age`; time.now's CDN reports `BYPASS`.)

Anything else is `time_source_invalid`. Timestamps are **never clamped or adjusted**.

### Failure outcomes

| Situation | HTTP | `code` | Database |
|---|---|---|---|
| Neither provider gave a valid time, and at least one was unavailable (timeout, retries exhausted, circuit open, DNS or TLS failure) | 503 + `Retry-After` | `time_source_unavailable` | unchanged |
| Both providers answered with malformed or implausible data | 503 + `Retry-After` | `time_source_invalid` | unchanged |
| Provider time earlier than the open shift's clock-in | 503 | `time_source_inconsistent` | unchanged; the shift stays open |
| Provider time earlier than the previous shift's clock-out (the new shift would overlap it) | 503 | `time_source_inconsistent` | unchanged; no shift is created |

- **Message to the employee:** *"Your clock-in was NOT recorded. Please try again in a moment."*
- **`Retry-After`:** the shorter break duration if both circuits are open; otherwise 5 s.
- **Logging:**
  - Each failed attempt, each circuit transition and each provider failure is logged (events 1001–1006), with the provider, attempt number, status or exception type, elapsed time and circuit state.
  - Each failover (1007) and each final "NOT recorded" failure (1008) is logged too.
  - The time client doesn't know who is punching, so no employee data can reach those log lines.
  - HttpClient header logging is redacted.

### Provider choice

**Primary: timeapi.io** (`GET /api/timezone/zone?timeZone=Europe%2FZurich`), chosen after a trial on 2026-12-04.
- **Why it fits:** it returns the local time **with an explicit UTC offset**, so the instant is unambiguous even in the repeated hour when clocks go back.
- **worldtimeapi.org** was rejected: it reset every connection during the trial, and it was still unreachable on 2026-12-05.

**Secondary: time.now** (`GET /developer/api/timezone/Europe/Zurich`), chosen on 2026-12-05.
- **Why it fits:**
  - 10/10 calls succeeded, averaging 0.32 s.
  - It needs no API key.
  - It is run by a different company (Mobile Gateway Limited, Hong Kong) on different hosting.
  - Its response states the same instant three ways, and all three are checked against each other.
- **Risks accepted for this assignment:**
  - No SLA and no stated rate limits.
  - Its developer page allows "personal and commercial projects", while its general Terms of Service say "non-commercial". This needs confirmation before real customers.
  - It asks for a link back, which the web app footer provides.
- **Rejected candidates:** timezonedb.com (API key; a 1 request/s free tier is too slow for a shift-change rush), api-ninjas (API key), timeapi.world (unreachable).

### Timestamp accuracy

- **The recorded time is when the provider answered, not when the employee clicked.** The gap is one network round-trip, normally under 1.5 s. With retries it can reach the 8 s total timeout.
- **The provider's own clock accuracy is out of our control.** A free provider gives no accuracy guarantee. If its clock steps backwards between a clock-in and a clock-out, the clock-out is refused with `time_source_inconsistent` rather than recorded as a negative duration.
- **Mixed providers:** a clock-in stamped by timeapi.io and a clock-out stamped by time.now can differ by the two providers' clock difference, normally well under a second. The same `time_source_inconsistent` rule applies.
- **Precision:** stored with sub-second precision (`datetimeoffset(7)`). Rounding is a payroll rule, not a recording rule, so the raw value is kept.

### Assumption: a small bounded delay is acceptable

**We assume that recording the provider's answer time, up to about 8 s after the click, is acceptable for payroll.**
This is **pending confirmation by the business** (analysis A8).

If it isn't acceptable, the options are:
- shorter timeouts, which means more 503s
- a provider with a better latency SLA

Back-dating to the click time isn't an option, because it would require a client or server clock.

### Availability vs. integrity

Failing closed means **an outage of the time providers is an outage of punching**.
- **What we observed while building:**
  - Twice, timeapi.io returned `502 Bad Gateway` for about a minute at a time.
  - On 2026-12-05 it was too slow for more than 10 minutes.
- **What happened each time:** the API answered 503 within the timeout, the circuit opened, nothing was written, and punching resumed by itself when the provider recovered.
- **Since 2026-12-05:** a second independent provider covers an outage of the first. Punching stops only if **both** fail at the same time.

This trade-off was chosen deliberately. The alternatives either break the constraint or fabricate time:

| Alternative | Why rejected |
|---|---|
| Server clock (even NTP-synced) as a fallback | Forbidden by the constraint |
| Browser time | Forbidden, and the user can tamper with it |
| Cached or last-known provider time | Fabricates a time |
| "Anchor + stopwatch": one provider sync, then elapsed monotonic time | Survives outages, but every punch is then really a server-clock reading. It breaks the intent of the constraint. |
| Queue the punch and stamp it later | Records the wrong time: the time of processing, not of the punch |
| Second provider | **Adopted on 2026-12-05** after the long timeapi.io slowdown, as a sequential failover (D15). Parallel requests and cross-checking were rejected: twice the calls, and a "which answer wins" rule. |

### Business impact of a long outage

- **Who is affected, and how:** when both providers are down, employees can't clock in or out for the duration of the outage. Each failed attempt is clearly reported as *not recorded*, so nobody believes they punched when they didn't.
- **What happens to the missing punches:** there is no automatic recovery. The punch is lost, and a supervisor must reconstruct the hours outside the system.
  - For a short outage (minutes), employees simply retry.
  - For hours, this is a payroll-correctness and labour-law record-keeping risk. Switzerland requires working-time records (ArG/ArGV 1).
- **Mitigations:**
  1. **Done (2026-12-05):** a **secondary independent provider** (time.now), asked when the primary gives no valid time. Each punch records which provider stamped it.
  2. *Future:* an **audited manual correction workflow**: an admin enters a missed punch with a reason. It is stored as a *correction* (who, when, why, original value), never as an API punch. Payroll can then tell the two apart.
  3. *Future:* a **paid provider with an SLA** as primary, plus **alerting** on circuit-open, failovers and the 503 rate.

## 3. Key decisions and alternatives

| # | Decision | Main alternative(s) | Why |
|---|---|---|---|
| D1 | **Layered modular monolith in 4 projects**: Domain → Application → Infrastructure → Api. Modules are folders. | One project; a project per module; microservices | The compiler enforces the layering (Domain and Application can't touch EF, HTTP or the clock). The domain is too small for more projects. An architecture test guards project references. |
| D2 | **Narrow repositories** with result types, e.g. `AddOpenShiftAsync` → `Added` or `OpenShiftExists` | `IAppDbContext`, generic `IRepository<T>` | SQL error translation (2601/2627/547, keyed by constraint name) stays in Infrastructure. Use cases stay testable with fakes. |
| D3 | **Shift rows** (`ClockInAt`, `ClockOutAt?`) | Append-only punch event log | "At most one open shift" becomes a database index, and payroll queries are trivial. An audit and correction table can be added beside it. |
| D4 | **`datetimeoffset` with the provider's Zurich offset**, plus the provider name | UTC `datetime2` with the offset re-derived on read | One column holds the exact instant *and* the wall time the employee saw, as evidence from the provider |
| D6 | **No idempotency keys in the MVP.** The database guarantees integrity, 409s carry the current state, and the SPA never auto-retries. | `Idempotency-Key` stored on the shift row; a generic idempotency table | Duplicates are already impossible: keys would only improve the *response* to a retry. They become necessary for clients that retry automatically (mobile, kiosk, integrations). The design for keys is ready in D6. |
| D7 | **Shared database with a `TenantId` column**, in four layers: claims-only tenant, EF global query filters, a write-guard interceptor, composite FKs that include `TenantId` | Schema or database per tenant; SQL Server Row-Level Security | Cheapest to run, with one migration path. Isolation is enforced by software *and* by FKs. RLS is the planned defence in depth. |
| D8 | **Cookie auth with ASP.NET Core Identity**, same-origin SPA, `SameSite=Strict` plus a required `X-Requested-With` header | JWT bearer tokens | No token in JavaScript and no refresh logic. Revocation is built in through the security stamp. JWT pays off only for third-party or mobile clients. |
| D9 | Explicit `/deactivate` and `/activate` endpoints | `PUT { isActive }` | Each transition has its own rules (no open shift, not yourself) and its own error codes |
| D10 | Date ranges in **Zurich-local dates**, inclusive, **max 62 days**; no pagination | Paging | Predictable and simple for pay periods. Converted to instants with the tz rules, which is DST-correct. |
| D11 | `isOverdue` (open longer than 16 h) is **display-only**, computed with the injected `TimeProvider` | Persisted flag, or auto-closing shifts | It needs "now", so it must never be stored or affect a punch |
| D12 | **No explicit transactions on the punch path.** Each write is one statement; concurrency is settled by a filtered unique index, a CHECK and `rowversion`. | `SERIALIZABLE` or `UPDLOCK` around read + HTTP + write | That would hold locks for up to 8 s of network time, risking deadlocks and pool exhaustion. Here a race costs at most one wasted time-API call. |
| D13 | `RequestAborted` for the time call, `CancellationToken.None` for the write | One token throughout | Don't wait for a time nobody will see. Never abandon a write once a valid time is held. |
| D14 | Business outcomes are **result types** mapped to HTTP in endpoints; time-source failures are **exceptions** mapped by one `IExceptionHandler` | Exceptions everywhere; results everywhere | Business outcomes are part of the contract. Infrastructure failures cross layers and are always handled the same way. |
| D15 | **Second external time provider as a sequential failover:** timeapi.io first, time.now only if it gives no valid time. The 8 s budget is split 4.5 s / 3.5 s. | Single provider; parallel or cross-checked providers; longer timeouts | Keeps punching available through a single-provider outage without ever choosing between times. Each punch records its provider. |
| D16 | **API controllers** (`[ApiController]`, attribute routes, `[Authorize(Policy)]`, `[EnableRateLimiting]`) instead of minimal-API groups. Decided by the developer on 2026-12-05. Routes, contracts and error codes are unchanged. | Minimal APIs (used until 2026-12-05) | The familiar MVC structure for the team. Authorization and rate limits are visible as attributes on each action, and a reflection test enforces them. Binding errors keep the `validation_failed` contract. |

Smaller decisions made during implementation:
- **No SQL connection retry-on-failure.** A transparent retry of an INSERT that actually committed would turn a successful clock-in into "409 already clocked in". Transient DB errors surface as 500, and the employee retries manually.
- **The Identity user table is not tenant-filtered.** Sign-in must find a user by email before any tenant is known. Users are reached only through the filtered `Employee`, and the FK `(TenantId, UserId)` keeps a user and their employee record in the same tenant.
- **Email is unique across all tenants** (a filtered unique index). A user belongs to exactly one tenant (A3).
- **Sign-in failures all return the same `401 invalid_credentials`:** unknown email, wrong password, locked out, inactive employee or inactive tenant.
- **Deactivating an employee:**
  - It rotates their security stamp, so existing sessions end within 1 minute.
  - Punches re-check `IsActive` on every call, so punching stops immediately.
- **Data Protection keys are stored in the database,** so cookies survive restarts and work across several instances.
- **Readiness checks only the database, not the time provider,** so a provider outage doesn't make an orchestrator restart healthy instances.
- **Rate limits:** 10 punches per minute per user, and 5 logins per minute per IP. Both are configurable.
- **Seed data contains no shifts.** A seeded punch would be a time that didn't come from the time API.

## 4. Edge cases

| Case | Behaviour | Guaranteed by |
|---|---|---|
| Double click, two tabs, two devices clocking in at once | Exactly one shift; the others get `409 already_clocked_in` with the open shift | Filtered unique index `UX_Shifts_OpenPerEmployee`; integration test with 10 parallel clock-ins |
| Two clock-outs at once | One closes the shift; the other gets `409 not_clocked_in` with the last shift | `rowversion` concurrency token |
| Clock-in response lost on the network | The employee sees the reloaded status (clocked in). A manual retry gets a 409 showing the existing shift. | D6; the SPA never auto-retries |
| Primary time API down, slow or returning garbage | The secondary (time.now) stamps the punch; the punch records `time.now` as its source | `FailoverZurichTimeSource`; unit tests, and a manual run with an unreachable primary |
| Both time APIs down, slow or returning garbage | `503`, nothing written, the employee is told it was NOT recorded | Section 2; integration tests assert zero rows |
| Clock-in from timeapi.io, clock-out from time.now | Allowed; each punch keeps its own source. The duration can be off by the providers' clock difference (normally well under 1 s). | D15 |
| Provider time earlier than the clock-in (clock step or skew) | `503 time_source_inconsistent`, the shift stays open, the event is logged | Domain check plus CHECK `ClockOutAt >= ClockInAt` |
| Clock-in earlier than the previous clock-out (provider skew between timeapi.io and time.now, or a clock step) | `503 time_source_inconsistent`, nothing written, logged (event 2102). Overlapping shifts would pay the same time twice. Equal instants are allowed. Not re-asked from the other provider (no time shopping). | `AttendanceService.ClockInAsync`; unit and integration tests |
| A cached time response (CDN or proxy) | `time_source_invalid`; the primary fails over as for any invalid payload | `no-cache` request headers, `Age` check; unit tests |
| Night shift on the DST fall-back night, 22:00–06:00 | 9 h | Durations are differences between instants; unit tests for 9 h and 7 h |
| Repeated hour when clocks go back (02:00–02:59 twice) | Unambiguous: the provider's explicit offset distinguishes the two. Ordering and the overlap check use instants, so 02:10+01:00 correctly comes after 02:45+02:00. | Offset validation in `ZurichTimestamp`; API test |
| Shift across midnight | Stored as two instants. Listed under its clock-in date (Zurich). | A11 |
| Forgotten clock-out | Never auto-closed. Flagged *overdue* after 16 h for the employee and the admin. The admin shift list always includes open shifts that started before the chosen range. Once closed, a shift longer than 16 h is flagged `needsReview` ("Check") for payroll. | D11; API tests |
| Deactivating an employee who is clocked in | Refused with `409 employee_has_open_shift` | A10 |
| Admin deactivates while the employee's clock-in waits for the time API | The clock-in re-checks `IsActive` right before its insert and is refused (`403`). If the insert still wins, the deactivation sees the open shift afterwards, undoes itself and returns `409 employee_has_open_shift`. No inactive employee is left with a shift they can't close. | `AttendanceService`, `EmployeeAdminService`; unit tests and an API race test |
| Admin deactivates themselves | Refused with `409 cannot_deactivate_self`, so a tenant can't lock itself out | `EmployeeAdminService` |
| A deactivated employee still holds a valid cookie | Punches are refused immediately (`403 employee_inactive`); the session ends at the next security-stamp check (1 min) | Use cases re-check `IsActive`; API test for the session end |
| A deactivated admin still holds a valid cookie | Admin endpoints are refused immediately (`403`) | `TenantAdmin` policy re-reads `IsActive`; API test |
| Admin uses another tenant's employee id | `404 not_found` on every admin endpoint, so the id's existence isn't revealed | Query filters; integration tests on each endpoint |
| Email already used in another tenant | `409 email_taken`. This reveals that the address exists somewhere (limitation 7.4). | Global unique email |
| Session expires mid-shift | The next call gets 401, the SPA shows the login page, and the open shift is unaffected | Cookie expiry; SPA unauthorized handler |
| A request without the CSRF header | `400 csrf_header_missing`, before any time-API call | `CsrfHeaderMiddleware` |

## 5. Assumptions to confirm with the business

The full list (A1–A12) is in the analysis document. These matter most:

- **A8:** recording the provider's answer time, up to about 8 s after the click, is acceptable (section 2).
- **A6 / A7:** forgotten clock-outs are flagged, not auto-closed, and admins can't edit punches until an audited correction workflow exists.
- **A3:** one login belongs to exactly one company.
- **A4:** Europe/Zurich is the only supported zone. Every tenant has a `TimeZoneId` column, but only `Europe/Zurich` is accepted.
- **A5:** breaks are gaps between shifts, so several shifts a day are allowed. There is no separate break model.

## 6. What was not built

Each item below was left out on purpose. Each can be added without redesigning what exists.

- **Corrections and audit trail:** admins can't add, edit or delete punches. This is needed for outages and forgotten clock-outs (section 2).
- **Payroll:** rounding, overtime, night or Sunday supplements, and exports. The data is stored so that payroll can be computed exactly later.
- **Idempotency keys** (D6). They are needed before any client retries automatically.
- **Account self-service:** password reset, email confirmation, invitations and SSO. Admins set an initial password; there is no email infrastructure.
- **Tenant onboarding:** tenants come from the development seed (A1). There is no platform-admin UI.
- **Kiosk or PIN mode, a mobile app, offline punching.** Offline punching is impossible under the constraint anyway.
- **Localization:** the UI is English only. Times are always shown in Zurich time with Swiss formatting.
- **CSV export and pagination** (D10).
- **Row-Level Security** in SQL Server (D7).

## 7. Known limitations

1. **Both free time providers have no SLA.** timeapi.io failed several times during development. The secondary (time.now) covers those outages, but punching stops if both fail at once. time.now's terms are contradictory about commercial use (section 2).
2. **Punch time is the provider's answer time,** up to about 8 s after the click (A8). The provider's clock accuracy is not guaranteed.
3. **A lost punch during an outage can't be entered later,** because there is no correction workflow yet.
4. **Email addresses are unique across tenants.** Creating an employee with an address used elsewhere returns `email_taken`, which reveals that the address exists.
5. **A retry after a lost response gets a 409, not the original success.** The 409 includes the shift, and the SPA shows it as the current state (D6).
6. **Rate limiting is in memory and per instance.** With several instances, the effective limit multiplies.
7. **A deactivated user's existing session lives on for up to 1 minute,** until the next security-stamp check, and then gets `401`. During that minute only their own read endpoints still work: punches are refused at once (`403 employee_inactive`), and so are admin endpoints, because the `TenantAdmin` policy re-reads `IsActive` on every request (`403 forbidden`).
8. **Transient database errors are not retried** (section 3). They surface as 500 and the user retries.
9. **The `Tenant.IsActive` flag** blocks sign-in, but no endpoint or UI changes it yet.
10. **Overlap protection is in the application, not the database.** A clock-in is checked against the previous clock-out read before the time call. A second device would have to complete a whole clock-in and clock-out during that call to slip past it. A database guarantee would need triggers or locks (rejected in D12).
11. **Deactivation vs clock-in leaves a window of milliseconds.** If a clock-in's insert lands after both re-checks, an inactive employee has an open shift. The admin sees it as clocked in and can reactivate them so they can clock out. Letting inactive employees clock out would close this fully; that design change was not approved (2026-12-05).
12. **Local development only:** the SQL Server image is amd64. On Apple Silicon it needs Docker Desktop with Rosetta (see the README).

## 8. Production readiness

### Already in place

- **Tenant isolation in four layers,** tested on every endpoint.
- **Invariants enforced by the database:** filtered unique index, CHECK, composite FKs, `rowversion`, no cascades and no deletes.
- **Fail-closed time source with two independent providers:** sequential failover, bounded latency (8 s), configurable values validated at startup, and logs without personal data.
- **Security:**
  - cookie auth with lockout, rate limits and a CSRF header check
  - security-stamp revocation
  - CSP and baseline security headers; HSTS outside Development
  - Data Protection keys in the database
- **ProblemDetails with stable `code` values,** and health endpoints.
- **Continuous integration:** GitHub Actions builds and runs all tests (integration tests against a SQL Server 2022 service container) and the web checks on every push and pull request.
- **Migrations, and automated tests:**
  - backend: unit, architecture and SQL Server integration tests, including the must-keep set (503 with zero writes, parallel clock-ins, cross-tenant isolation, DST)
  - frontend: Vitest tests

### Needed before the first paying customer

| Area | What | Why |
|---|---|---|
| Time source | Paid provider with an SLA as primary (keeping a secondary); confirm the secondary's terms; alert on circuit-open, failovers and the 503 rate | Availability of punching (section 2) |
| Corrections | Audited manual correction workflow (who, when, why, original value) | Outages and forgotten clock-outs need a lawful recovery path |
| Hosting | Managed SQL Server with point-in-time restore and tested backups; Swiss data residency (e.g. Azure Switzerland North); secrets in a vault; TLS everywhere | Payroll data, revFADP/nDSG |
| Delivery | CI is in place (build, tests, `npm` checks). Still needed: a deployment pipeline with migrations applied as a separate, reviewed deployment step (not on app start); READ_COMMITTED_SNAPSHOT set by the database setup | Safe, repeatable releases |
| Observability | OpenTelemetry traces and metrics (punch latency, time-provider attempts, circuit state); central logs with the trace id; dashboards and alerts | Diagnose problems without logging personal data |
| Scale-out | Distributed rate limiting (e.g. Redis or the gateway); the Data Protection key ring encrypted at rest | Several instances behind a load balancer |
| Accounts | Password reset and invitation emails, MFA or per-tenant SSO (OIDC), platform-admin tenant onboarding | Real users |
| Compliance | Retention policy (Swiss working-time records: about 5 years), data processing agreement, data-subject requests (export and erasure vs. retention duty), audit log of admin actions | Legal obligations |
| Security | External penetration test, dependency scanning, SQL Server RLS as defence in depth | A cross-tenant leak is the worst-case incident |
| Performance | Load test of the punch spike at shift change (e.g. 500 clock-ins within a minute) against the time provider's rate limits | Every punch calls the provider. A spike may hit its limits; batching isn't allowed by the constraint. |

## 9. How this was built with Claude Code

The Claude Code artifacts are part of the deliverable:

| Artifact | Purpose |
|---|---|
| [CLAUDE.md](CLAUDE.md) | Project rules for the agent: commands, layout, the **non-negotiable constraints** (time source, transactions, tenant isolation, data), conventions, testing and workflow |
| [.claude/settings.json](.claude/settings.json) | Permissions. Build, test and read-only git commands are allowed. Database updates, `docker compose down` and `git push` ask first. Reading `.env` files and destructive commands (`down -v`, force-push) are denied. |
| [docs/plans/](docs/plans) | The requirements analysis and the system design, each approved by the developer before any code was written. The design records how implementation refined it (sections 12–14). |

How the work was run:
- **Plan first, code second.** The analysis (requirements, ambiguities, invariants, risks) and the design (D1–D14) were written and approved before implementation.
- **Delivery in 7 approved steps,** each ending with a green `dotnet build` and `dotnet test` and focused commits:
  1. repo setup
  2. layered projects
  3. domain and time source
  4. persistence
  5. API
  6. web app
  7. documentation
- **The developer's decisions are recorded where they were made:**
  - the time-API failure policy (specified by the developer, section 2), and the later addition of a second provider after a real outage (D15)
  - deferring idempotency keys (D6)
  - Docker Desktop for SQL Server
  - English documentation
- **Guardrails in code, not only in prompts:** the system-clock ban, the layering rules and the migration check are enforced by the build and tests. A rule in CLAUDE.md can't be broken silently.
- **Issues found during development, each fixed and covered by a test:**
  - Identity's email index wasn't unique. It became a unique filtered index, so concurrent creates can't duplicate an email.
  - An EF query in the employee directory couldn't be translated.
  - The SPA fallback route was answering requests for static files.
