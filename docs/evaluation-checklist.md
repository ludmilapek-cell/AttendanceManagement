# Final evaluation against the assignment

- **Date:** 2026-12-05
- **Evaluated:** `main` at `317f1ed` (41 commits; the last 13 are not yet pushed to GitHub)
- **Measured against:** the assignment as recorded in [the requirements analysis](plans/2026-12-03-attendance-system-analysis.md) (E1–E8, invariants 1–7, assumptions A1–A12) and the approved constraints in [CLAUDE.md](../CLAUDE.md)
- **Scope:** findings only. The implementation was not changed for this evaluation.
- **Update, later on 2026-12-05:** several findings were fixed after this evaluation. See [Fixed after the evaluation](#fixed-after-the-evaluation) at the end. The findings below are left as originally recorded.

## How evidence is labelled

Each piece of evidence says how it was established:

| Label | Meaning |
|---|---|
| **[Test]** | Covered by an automated test that passed in the run below |
| **[Manual]** | Checked by hand against the running system during development (date given). Not repeatable automatically. |
| **[Code]** | Code or configuration inspection only. Not proven to work at runtime. |

**Verification run (2026-12-05, on this commit):**

| Check | Result |
|---|---|
| `dotnet build` (warnings are errors) | Succeeded, 0 warnings, 0 errors |
| `dotnet test`: unit tests | **159 passed**, 0 failed, 0 skipped |
| `dotnet test`: integration tests (real SQL Server 2022 in Docker) | **82 passed**, 0 failed, 0 skipped |
| `web`: `npm test` (Vitest) | **21 passed** (6 files) |
| `web`: `npm run lint` (ESLint and `tsc`) | OK |
| `web`: `npm run build` | OK |
| `npm audit --omit=dev` | 0 vulnerabilities |
| `dotnet list package --vulnerable --include-transitive` | No vulnerable packages in any project |
| Running API: anonymous `/health/ready`, failed login, security headers | 200; ProblemDetails with `code` and `traceId`; CSP, `X-Frame-Options`, `nosniff` and `Referrer-Policy` present |

**Not measured:** code coverage percentage (no coverage tool is configured), browser end-to-end tests (none exist), load and performance.

## Summary

| # | Area | Status | Highest open severity |
|---|---|---|---|
| 1 | Functional requirements coverage | Partial | Medium |
| 2 | Architecture and separation of concerns | Pass | Low |
| 3 | Multi-tenant isolation | Pass | Low |
| 4 | Authentication and authorization | Partial | Medium |
| 5 | Concurrency and data integrity | Pass | Low |
| 6 | External time provider reliability | Partial | High |
| 7 | Timestamp accuracy | Partial | Medium |
| 8 | Error handling | Pass | Low |
| 9 | Automated test coverage | Partial | Medium |
| 10 | Security and secrets management | Partial | Medium |
| 11 | Production readiness | Partial | High |
| 12 | Documentation accuracy | Partial | Medium |

No area is a **Fail**, and no **Critical** issue was found:
- No path was found that records a punch from a local clock.
- No path was found that writes to or reads from another tenant.
- No path was found that writes after a failed time lookup.

The **High** items concern running this for a paying customer, not the correctness of the code:
- two free time providers without an SLA
- no CI or deployment pipeline

---

## 1. Functional requirements coverage

**Status:** Partial. Every explicit requirement is implemented. Payroll usability (E4) is limited by the deliberately deferred correction workflow.

**Evidence:**

| Requirement | Evidence |
|---|---|
| E1: clock in and clock out | [Test] `Clock_in_then_clock_out_records_provider_times_with_the_Zurich_offset`, 409 paths, status endpoint. [Manual] punches through the web UI with timeapi.io and time.now, 2026-12-05. |
| E2: each company manages its own employees | [Test] `AdminApiTests`: list, create, update, deactivate and activate, all tenant-scoped |
| E3/E6: Zurich, external time only | See sections 6 and 7 |
| E4: data sufficient for payroll | [Test] instants with offsets, provider name per punch, `durationSeconds`, DST durations (9 h and 7 h) through the API. [Code] shifts are never deleted. |
| E5: ASP.NET Core, SQL Server, React | [Code] .NET 10, EF Core with SQL Server, React 19 SPA served by the API |
| Implied: own shifts, tenant shifts for admins | [Test] `/api/attendance/shifts`, `/api/admin/shifts`, including open shifts from before the range |
| Proposed MVP extras | [Test] health, ProblemDetails, rate limiting, lockout, overdue and `needsReview` flags |
| E8: deliverables | See section 12 |

**Issues:**
- **Forgotten clock-outs and punches lost during an outage can't be corrected.** There is no audited correction workflow (deferred by decision A6/A7, documented). A 50-hour shift can only be *flagged* (`needsReview`), not fixed, before payroll. *Medium.*
- **No export for payroll.** CSV export was optional ("if time allows") and wasn't built. *Low.*
- **Tenants can't be created or suspended through the product.** They come only from the dev seed (A1, documented). *Low.*

**Recommended improvements:**
1. An audited correction workflow: admin proposes, reason required, original kept, every change logged.
2. CSV export reusing the admin shift query.

## 2. Architecture and separation of concerns

**Status:** Pass

**Evidence:**
- [Test] `LayerDependencyTests` enforce Domain → nothing and Application → Domain only, with no "upward" references.
- [Test] `BannedSymbolsTests` guard the system-clock ban and its MSBuild wiring.
- [Code] Narrow ports: `IZurichTimeSource`, `IShiftRepository`, `IEmployeeRepository`. No generic repository and no `IAppDbContext`. SQL error translation is only in Infrastructure, keyed by constraint name.
- [Code] Central Package Management and a single target framework, as required.

**Issues:**
- `EmployeeAdminService.ListShiftsAsync` loads the whole employee directory to attach names. It's a performance shortcut rather than a layering problem. *Low.*

**Recommended improvements:** a read model that joins names in one query (see section 11).

## 3. Multi-tenant isolation

**Status:** Pass

**Evidence:** isolation is enforced in four independent layers.

| Layer | Evidence |
|---|---|
| Tenant id only from the cookie claim | [Code] `TenantContextMiddleware`, `ITenantContext`. No DTO contains `TenantId`. |
| EF global query filters; with no tenant, nothing matches | [Test] `Queries_only_return_the_current_tenants_rows`, `Without_a_tenant_queries_return_nothing` |
| Write guard interceptor | [Test] another tenant's write, no tenant, deletes and tenant moves are all refused before reaching the DB |
| Composite foreign keys in the DB | [Test] `Database_rejects_a_shift_that_points_to_another_tenants_employee`, `Database_rejects_an_employee_linked_to_another_tenants_user` |
| 404 (not 403) for other tenants' resources | [Test] `Other_tenants_employees_are_not_found_for_every_admin_operation`, `A_shift_of_another_employee_or_another_tenant_is_not_found`, admin shift list per tenant |

**Issues:**
- `ApplicationUser` isn't query-filtered. This is by design, because sign-in needs it, and users are reached only through filtered `Employee`. [Code] *Low.*
- Email addresses are unique across tenants, so `email_taken` reveals that an address exists in another tenant (documented limitation 7.4). *Low.*
- No database-level Row-Level Security (deferred, D7). *Low.*

**Recommended improvements:** SQL Server RLS with `SESSION_CONTEXT` as defense in depth before more tenants are onboarded.

## 4. Authentication and authorization

**Status:** Partial. The model is sound, and a few hardening gaps remain.

**Evidence:**
- [Test] Login sets a cookie, and `/api/me` returns the tenant, roles and employee. Logout ends the session.
- [Test] Five failed logins lock the account, even for the right password afterwards.
- [Test] Requests without the CSRF header are rejected (`400 csrf_header_missing`).
- [Test] Employees can't use admin endpoints (403). Anonymous access is 401, and the fallback policy requires authentication.
- [Test] A deactivated employee's punches are refused at once, and sign-in is refused.
- [Code] Cookie settings: HttpOnly, `SameSite=Strict`, `__Host-` prefix and `Secure` outside Development, 8 h sliding expiry, security stamp re-checked every minute, Data Protection keys in the DB.
- [Code] Password minimum length is 10.

**Issues:**

| Issue | Severity | Evidence |
|---|---|---|
| A deactivated **admin** keeps admin **write** access for up to 1 minute, until the security-stamp check. DECISIONS.md says that window is read-only. | Medium | [Code] Not tested. |
| Sign-in with an unknown email returns faster than a wrong password (no password hash is computed), which allows account enumeration by timing | Low | [Code] |
| `Tenant.IsActive` is checked only at sign-in. Users of a suspended tenant keep access until their cookie expires (up to 8 h sliding). | Low | [Code] No endpoint changes `Tenant.IsActive` yet. |
| Anyone who knows an email can lock that account for 15 min. A locked employee can't clock out. | Low | [Test] lockout itself is tested; the denial-of-service aspect is inferred. |
| No "last admin" protection: an admin can deactivate every other admin (self-deactivation is blocked) | Low | [Test] self-deactivation only |

**Recommended improvements:**
- Re-check `IsActive` (employee and tenant) inside the security-stamp validation.
- Hash a dummy password for unknown emails.
- Rate-limit per email as well as per IP.
- Refuse to deactivate the last active admin.

## 5. Concurrency and data integrity

**Status:** Pass

**Evidence:**

| Invariant or race | Evidence |
|---|---|
| At most one open shift | [Test] 20 parallel clock-ins at repository level and 10 through the API: exactly one shift |
| Two clock-outs at once | [Test] `Of_two_concurrent_clock_outs_exactly_one_wins` (rowversion, repository level) |
| Clock-out ≥ clock-in | [Test] domain rule, DB CHECK, and 503 through the API |
| No overlapping shifts (added 2026-12-05) | [Test] unit and API: refused with 503, row count unchanged. The repeated DST hour is handled by instant. |
| Deactivation vs clock-in race (added 2026-12-05) | [Test] API race test: deactivation during the time call wins and leaves no open shift. A unit test covers the deactivate-then-verify undo. |
| No transaction or connection during the time call; single-row writes | [Code] `AttendanceService` order: read, time call, write. The write uses `CancellationToken.None`. |
| Shifts never deleted or moved between tenants | [Test] `Shifts_are_never_deleted_and_never_move_tenant`. [Code] no cascade deletes. |
| `READ_COMMITTED_SNAPSHOT` on | [Test] `Read_committed_snapshot_is_enabled` |

**Issues:**
- **Overlap protection is in the application, not the DB.** It could be bypassed only if a second device completed a full clock-in *and* clock-out during one request's time call. Documented. *Low.*
- **A residual window of milliseconds** between the `IsActive` re-check and the insert. Documented. *Low.*
- **A stale tab can close a newer shift:** tab A left open, tab B clocks out and in again, then tab A clicks Clock out. An accepted consequence of having no idempotency keys (D6). *Low.*
- **A rare 500:** if a clock-in loses the race and the winner already clocked out before the re-read, `InvalidOperationException` gives a 500 instead of a 409. No data is affected. [Code] *Low.*
- **Gap:** parallel clock-outs aren't tested through the API, only at repository level. *Low.*

**Recommended improvements:**
- Return 409 instead of throwing in the clock-in conflict path.
- Have clock-out carry the expected shift id. This needs approval, because punch endpoints have no body today.

## 6. External time provider reliability

**Status:** Partial. The mechanism is robust and tested. The providers themselves are a business risk.

**Evidence:**
- **Retries and circuit breakers [Test]:** each provider has its own named client and resilience pipeline. Unit tests against a fake handler cover retry on 5xx, no retry on 400, attempt timeout, circuit opening and failing fast, the overall 8 s deadline, and options validation.
- **Failover [Test]:** primary OK → secondary never called; primary unavailable or invalid → secondary used and recorded as the source; caller cancellation → no failover; both fail → 503 with `Retry-After`.
- **Cached responses [Test]** (added 2026-12-05): a response with an `Age` header is refused, and requests send `no-cache`.
- **Startup validation [Test]:** the API refuses to start with an invalid `TimeProvider` configuration (4 cases).
- **Real failover [Manual, 2026-12-05]:** with the primary pointed at an unreachable address, punches were stamped by time.now in 0.5–0.7 s and the primary circuit opened. A normal run stamps `timeapi.io`.
- **Observed outage [Manual, 2026-12-05]:** timeapi.io was degraded for over 10 minutes (timeouts, 502s). Before the secondary existed, every punch was correctly refused with 503 and nothing written.

**Issues:**

| Issue | Severity |
|---|---|
| Both providers are free services with no SLA. If both are down, nobody can punch, and a lost punch can't be entered later (no correction workflow). | High |
| time.now's terms contradict each other on commercial use ("personal and commercial" on the developer page vs "personal, non-commercial" in the general terms) | High (legal; needs confirmation before a paying customer) |
| The response body is read outside the per-provider budget. A primary that sends headers quickly and its body slowly can use up the secondary's share of the 8 s. No maximum response size is set. [Code] | Low |
| Retries on `429` ignore `Retry-After` [Code] | Low |
| No metrics or alerting on circuit state. Provider health is visible only in logs (events 1001–1008). | Medium (see section 11) |

**Recommended improvements:**
1. Contract a paid time provider with an SLA as primary, or confirm time.now's terms in writing.
2. Read the body under the provider's budget and set `MaxResponseContentBufferSize`.
3. Export circuit state and failure counts as metrics, and alert on them.

## 7. Timestamp accuracy

**Status:** Partial. Every stored time is an external, validated Zurich time. Its accuracy relative to the click depends on an unconfirmed business assumption and on the providers.

**Evidence:**
- **No local clock in the code that records punches [Test, build-time]:** `DateTime.Now`/`UtcNow`, `DateTimeOffset.Now`/`UtcNow`, `DateTime.Today` and `TimeProvider.System` are banned in Domain, Application and Infrastructure (build error RS0030). A test guards the ban.
- **Validation [Test]:**
  - the zone must be `Europe/Zurich`
  - an explicit offset is required, and it must be +01:00 or +02:00 and match the tz rules for that instant
  - the DST flag must agree
  - for time.now, the local, UTC and Unix fields must agree within 1 s
  - nothing is clamped
- **The browser never sends a time [Code]:** punch requests have no body. [Test] in the SPA: the button shows the server's recorded time.
- **The display-only "now"** (`isOverdue`, cookie expiry) comes from the injected `TimeProvider` in the Api layer and is never persisted. [Test] `An_open_shift_is_flagged_overdue_by_the_display_clock_only`.
- **Storage [Test]:** `datetimeoffset(7)` with the provider's offset, and durations are differences between instants (DST 9 h and 7 h, repeated hour).

**Issues:**
- **Assumption A8 is not yet confirmed by the business.** The recorded time is the provider's *answer* time, up to about 8 s after the click (worst case: primary budget exhausted, then the secondary). *Medium.*
- **A provider that is consistently wrong by minutes is undetectable.** There is deliberately no cross-check between providers (D15). The overlap and clock-out-before-clock-in checks catch only steps *backwards*. *Medium.*
- **Mixed-source shifts:** a shift clocked in by one provider and out by the other is off by the providers' clock difference, normally well under 1 s. *Low.*

**Recommended improvements:**
- Get A8 confirmed in writing.
- Monitor the clock difference between the providers out of band (a periodic job that compares both and alerts, never used to stamp punches).

## 8. Error handling

**Status:** Pass

**Evidence:**
- **ProblemDetails [Test]:** every expected error is ProblemDetails with a stable `code`: `already_clocked_in`, `not_clocked_in`, `employee_inactive`, `range_too_large`, `csrf_header_missing`, `email_taken`, `employee_has_open_shift` and others. [Manual] `traceId` is included.
- **Time failures [Test]:** they map to `503` with `time_source_unavailable`, `time_source_invalid` or `time_source_inconsistent`, plus `Retry-After` and a message that says "NOT recorded". The row count is unchanged in each case.
- **Result types vs exceptions [Code]:** business outcomes are result types mapped in endpoints. Time-source failures are exceptions mapped by one `IExceptionHandler`.
- **409 responses [Test]:** they carry the current state (`openShift` / `lastShift`). The SPA never retries automatically.

**Issues:**
- **Transient SQL errors aren't retried** and surface as 500 (documented limitation 7.8). *Low.*
- **The clock-in conflict path can return 500** (section 5). *Low.*
- **The DB CHECK path isn't proven end to end:** the constraint itself is tested, but the repository's mapping of SQL error 547 to `time_source_inconsistent` isn't. *Low.*

**Recommended improvements:**
- EF Core's SQL Server execution strategy for reads only. Writes are single statements and safe to retry only with care.
- A repository test for the 547 mapping.

## 9. Automated test coverage

**Status:** Partial. Coverage of the risky paths is strong. Some gaps remain, and coverage isn't measured.

**Evidence:** 159 unit, 82 integration and 21 web tests, all passing (run above). The must-keep tests from CLAUDE.md all exist and pass:

| Must-keep test | Test |
|---|---|
| Time failure → 503 and zero rows written | `Time_provider_unavailable_returns_503_with_retry_after_and_records_nothing`, `Invalid_provider_response_returns_503_and_records_nothing` |
| Parallel clock-ins → exactly one shift | `Twenty_parallel_clock_ins_create_exactly_one_open_shift`, `Ten_parallel_clock_ins_create_exactly_one_shift` |
| Cross-tenant isolation on every endpoint | `TenantIsolationTests`, `Other_tenants_employees_are_not_found_for_every_admin_operation`, `A_shift_of_another_employee_or_another_tenant_is_not_found`, admin shift list tests |
| DST durations | Domain unit tests, plus API theories for fall-back (9 h) and spring-forward (7 h) and the repeated hour |

**Not covered by automated tests:**

| Gap | Severity |
|---|---|
| Session ends within about 1 min after deactivation (security-stamp expiry) | Medium |
| Deactivated admin's write window (section 4) | Medium |
| Parallel clock-outs through the API | Low |
| Repository mapping of the CHECK violation (547) | Low |
| Login rate limit (`429`) | Low |
| Time client: slow body, response size | Low |
| Real providers' payloads: covered only by recorded sample payloads and manual runs. A provider changing its format would be noticed only at runtime (as `time_source_invalid`, then failover). | Low |
| Browser end-to-end flow (login, punch, admin) | Low |
| Code coverage is not measured | Low |

**Recommended improvements:**
- Add the two Medium tests: use the `FakeTimeProvider` to move past the security-stamp interval.
- Add coverlet coverage reporting in CI.
- Add a scheduled (not per-commit) contract test against both real providers.

## 10. Security and secrets management

**Status:** Partial

**Evidence:**
- **No real secrets in the repository or its history [Manual, 2026-12-05]:**
  - No `.env`, key or certificate file was ever committed, checked across all 41 commits.
  - The only password ever in the history is the dev SA default `Attendance_Dev_2026!`.
  - The demo user password `Demo-Password-2026` is a constant in `DevDataSeeder`, and seeding is off outside Development.
  - No API keys are needed. The GitHub remote URL has no credentials.
- **Production configuration [Code]:** the base `appsettings.json` has no connection string. Production must supply it through environment variables or a secret store.
- **No personal data in logs [Code]:** time-client and API logs use opaque ids only, and HttpClient header logging is redacted. The time client doesn't know who is punching.
- **Browser hardening [Test]:** security headers (CSP, `X-Frame-Options: DENY`, `nosniff`, `Referrer-Policy`). [Code] HSTS outside Development.
- **Dependencies [Manual]:** `npm audit` and `dotnet list package --vulnerable` report nothing.

**Issues:**

| Issue | Severity |
|---|---|
| `.gitignore` covers `.env` but **not `.env.*`** (for example `.env.local`) and **not `appsettings.*.local.json`**. The Claude settings already deny reading those files, which suggests they may hold secrets, but `git add .` would commit them. | Medium |
| The dev SA password is tracked in 4 files: `appsettings.Development.json`, `docker-compose.yml`, the design-time factory and the integration tests. Accepted as a dev-only default, but it is `sa` with a known password on `localhost:1433`. | Low |
| Login rate limiting is partitioned by remote IP, and no `ForwardedHeaders` is configured. Behind a reverse proxy, every user shares one bucket (5 logins/min). | Medium |
| `AllowedHosts: "*"` and no `UseHttpsRedirection`. Acceptable behind a TLS-terminating proxy, but not documented as a deployment requirement. | Low |

**Recommended improvements:**
- Add `.env.*` (keeping `!.env.example`) and `appsettings.*.local.json` to `.gitignore`.
- Configure `ForwardedHeaders` with known proxies.
- Set `AllowedHosts` per environment.
- Add secret scanning (for example gitleaks) to CI.

## 11. Production readiness

**Status:** Partial

**Evidence (in place):**

| Item | Evidence |
|---|---|
| Health checks | [Test] `/health/live`; [Manual] `/health/ready` checks the DB and deliberately excludes the time provider |
| Schema and migrations | [Test] `Migrations_are_complete_and_match_the_model` |
| Options validated at startup | [Test] invalid time-provider configuration fails startup |
| Data Protection keys in the DB, so cookies survive restarts and work across instances | [Code] |
| Rate limiting, lockout, security headers, CSRF | [Test] |
| Production checklist | [Code] documented in DECISIONS.md section 8 |

**Issues:**

| Issue | Severity |
|---|---|
| No CI pipeline (no `.github/workflows`): build and tests run only locally | High |
| No container image or deployment definition for the API (Docker is used only for local SQL Server) | Medium |
| Time providers without an SLA (section 6) | High |
| Logs are plain console text. No structured JSON, no metrics, traces or alerting (for example on circuit-open or 503 rates). | Medium |
| The rate limiter is in memory and per instance, so the effective limit multiplies with several instances (documented 7.6) | Low |
| Retention and backup are not implemented: Swiss law requires working-time records for about 5 years (documented, not built) | Medium |
| Admin shift list: no paging, a key lookup per row (the index doesn't include the source columns), and the full employee directory is loaded for names. Fine at today's size. | Low |

**Recommended improvements:**
- A GitHub Actions workflow: build, unit tests, integration tests with a SQL Server service container, web test, lint and build, secret scan.
- A Dockerfile for the API.
- JSON logs plus OpenTelemetry metrics, with alerts on `time_source_*` 503s and circuit state.
- A backup and retention policy.

## 12. Documentation accuracy

**Status:** Partial. The documents are thorough. A few statements are stale or wrong, and the GitHub copy is behind.

**Evidence:**
- [Manual] **README:** the quick start, prerequisites (Rosetta), DB login, demo users, endpoints and web commands match the code. The commands were used successfully throughout development.
- [Code] **DECISIONS.md** covers the constraint, the time-API policy, D1–D15, edge cases, assumptions, what wasn't built, limitations, the production chapter and Claude Code usage.
- [Code] **CLAUDE.md** rules match the implementation, including the 2026-12-05 additions (secondary provider, no overlap, no cached time).
- [Code] **Plans:** `docs/plans` holds the analysis, the design and two approved change plans.

**Issues:**

| Issue | Severity |
|---|---|
| **13 commits are not pushed.** The GitHub repository (a deliverable) lacks the secondary provider, the review fixes and their docs. | Medium (trivial to fix) |
| DECISIONS.md limitation 7 says a deactivated user's session lives on "for read endpoints" for up to 1 minute. For an admin, write endpoints work too (section 4). | Medium |
| The design doc's `Shift` JSON example still shows `"clockInSource": "worldtimeapi"`, a provider that was rejected; the real values are `timeapi.io` / `time.now` | Low |
| The README endpoint table doesn't mention that `/api/admin/shifts` also returns open shifts from before the range, or the `needsReview` field | Low |
| `.claude/` contains only `settings.json`. The other Claude Code work products are CLAUDE.md and `docs/plans`. Acceptable, but thinner than the deliverable wording suggests. | Low |

**Recommended improvements:**
- Push `main`.
- Correct limitation 7.
- Update the JSON example and the README endpoint table.

---

## Consolidated findings, by severity

Each item is labelled as a bug or as an improvement or risk.

| Severity | Finding | Area | Type |
|---|---|---|---|
| High | Two free time providers without an SLA; punching stops if both fail | 6, 11 | Risk |
| High | time.now's terms are unclear on commercial use | 6 | Risk (legal) |
| High | No CI pipeline | 11 | Improvement |
| Medium | No correction workflow, so flagged long shifts and lost punches can't be fixed before payroll | 1 | Improvement (deferred by decision) |
| Medium | Deactivated admin keeps write access for up to 1 min; DECISIONS.md says read-only | 4, 12 | Bug (minor) and doc error |
| Medium | `.gitignore` misses `.env.*` and `appsettings.*.local.json` | 10 | Bug (configuration) |
| Medium | Login rate limit shares one bucket behind a proxy (no `ForwardedHeaders`) | 10 | Bug (deployment) |
| Medium | A8 (answer time up to about 8 s after the click) not confirmed by the business; a consistently wrong provider is undetectable | 7 | Risk |
| Medium | No structured logs, metrics or alerting; no retention or backup | 11 | Improvement |
| Medium | Security-stamp expiry and admin write window are untested | 9 | Test gap |
| Medium | 13 commits not pushed to GitHub | 12 | Deliverable gap |
| Low | Clock-in conflict path can return 500 | 5, 8 | Bug |
| Low | Login timing side channel; tenant `IsActive` not re-checked; lockout DoS; no last-admin protection | 4 | Bugs and improvements |
| Low | Body read not bounded by provider budget; `429` `Retry-After` ignored | 6 | Bug (minor) and improvement |
| Low | Stale-tab clock-out (D6 trade-off) | 5 | Accepted risk |
| Low | Stale doc details (worldtimeapi example, README admin shifts row) | 12 | Doc errors |

**Suggested next steps** (for your decision; nothing was changed):
1. Push `main`.
2. Fix `.gitignore` and DECISIONS.md limitation 7.
3. Add a CI workflow.
4. Address the admin write window and its test.
5. Settle the time-provider contract before a paying customer.

---

## Fixed after the evaluation

Plan: [2026-12-05-hand-in-fixes.md](plans/2026-12-05-hand-in-fixes.md), approved by the developer. The developer also decided to move the API to controllers (D16).

| Finding (severity) | Fix | Evidence |
|---|---|---|
| `.gitignore` misses `.env.*` and `appsettings.*.local.json` (Medium) | Both patterns added; `.env.example` stays committable | [Manual] `git check-ignore` on sample paths; no tracked file affected |
| Deactivated admin keeps admin write access for up to 1 min (Medium) | The `TenantAdmin` policy re-reads `IsActive` on each request (`ActiveEmployeeRequirement`) | [Test] `A_deactivated_admin_loses_admin_access_immediately` |
| Security-stamp expiry untested (Medium) | New test | [Test] `A_deactivated_users_session_ends_after_the_security_stamp_interval`. [Manual] checked that it fails when the deactivation is removed, so the 401 comes from the stamp check. |
| DECISIONS.md limitation 7 wrong; `worldtimeapi` example; README admin shift row (Medium/Low) | Corrected | [Code] |
| Clock-in conflict path can return 500 (Low) | Returns 409 with `openShift: null` | [Test] `Losing_the_race_to_a_shift_that_was_already_closed_again_is_a_conflict_not_an_error` |
| No CI pipeline (High) | `.github/workflows/ci.yml`: .NET build, unit tests, integration tests on a SQL Server 2022 service container; web test, lint, build | [Manual] the same commands passed in Linux containers (.NET 10 SDK, Node 22). **Not yet run on GitHub:** it runs for the first time on push. |
| (Developer decision) Controllers instead of minimal APIs | D16: four `[ApiController]` controllers with the same routes and contracts | [Test] the 84 existing integration tests passed unchanged. New: every action has exactly one of `[Authorize]`/`[AllowAnonymous]`; binding errors keep `400 validation_failed`. [Manual] HTTP smoke test against the running API. |

**Verification run after the fixes (2026-12-05):**

| Check | Result |
|---|---|
| `dotnet build` | 0 warnings, 0 errors |
| Unit tests | **160 passed** |
| Integration tests (SQL Server) | **102 passed** |
| Web: tests, lint, build | **21 passed**, lint OK, build OK |

**Still open from the evaluation:**
- **Provider SLA and time.now's terms (High):** business and legal decisions.
- **Correction workflow (Medium):** deferred by design.
- **`ForwardedHeaders` for the login rate limit (Medium):** a deployment requirement.
- **Observability, retention and backup (Medium).**
- **Business confirmation of A8 (Medium).**
- **The remaining Low items.**
- **Push:** the commits are still not pushed to GitHub, so the CI run there is still pending.

