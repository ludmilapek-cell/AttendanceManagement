# Plan: Review fixes for payroll integrity (H1, H2, M1, M2, tests)

- **Date:** 2026-12-05
- **Status:** Approved by the developer on 2026-12-05 with the review's suggested order: H1 and H2, M1 and M2, then the missing cross-tenant and API-level DST tests. Letting an inactive employee clock out was **not** approved, so clock-out still requires an active employee (H2 change 1 is dropped).
- **Source:** senior backend review of 2026-12-05

## Why

The review found three ways the system can store wrong but valid-looking punch data:

- **H1:** overlapping shifts, so the same time is paid twice.
- **H2:** an inactive employee is left with a shift nobody can close.
- **M1:** a cached time response is accepted as "now".

None of these fixes adds a time source, a fallback or a transaction. The approved constraints hold.

## H1: refuse a clock-in that would overlap the previous shift

**Problem.** `ClockInAsync` checks only that no shift is open. If the new time is earlier than the previous shift's `ClockOutAt`, the two shifts overlap. Two things can cause that:

- the clock difference between timeapi.io and time.now (consecutive punches can come from different providers since D15)
- a provider's clock stepping back

**Change (Application only):**

1. **Read phase:** after "no open shift", read the latest shift with the existing `FindLatestAsync`. The `IX_Shifts_Employee_ClockIn` index serves this query.
2. **After the time call:** if `now < latest.ClockOutAt`, return a new `ClockInResult.TimeInconsistent(latest.Id)`. Write nothing and never clamp. This is the same rule as "clock-out before clock-in". Equal instants are allowed.
3. **Endpoint:** map it to `503 time_source_inconsistent` with `Retry-After: 5`, and log it with the shift id only. The existing UI already shows "NOT recorded, try again".
4. **No failover:** a valid time that doesn't fit is never re-asked from the other provider (no time shopping, D15).

**Residual risk.** A second device would have to complete a full clock-in *and* clock-out during this request's time call. Accepted and documented. A DB-level non-overlap guarantee would need triggers or locks, which go against D12.

## H2: no stuck open shift for an inactive employee

**Problem.** Clock-in reads `IsActive`, then waits 0.3–8 s for the time call. If an admin deactivates the employee in that window, the deactivation sees no open shift, and then the INSERT lands. Clock-out requires `IsActive`, so the shift can't be closed until someone reactivates the employee.

**Changes:**

1. **Clock-in re-checks `IsActive` after the time call**, with a fresh, untracked read. This takes the race window from seconds down to the milliseconds before the INSERT. It needs a new port method, `IEmployeeRepository.IsActiveAsync(id)`, because `FindAsync` returns the already-tracked entity.
2. **Deactivate, then verify:** after saving `IsActive = false`, `DeactivateAsync` checks again for an open shift.
   - If it finds one (a concurrent clock-in won), it reactivates the employee and returns `409 employee_has_open_shift`.
   - Otherwise it invalidates the sessions as today.
   - The employee is never left inactive with an open shift that only a DB edit can close.

**Residual risk.** A clock-in whose INSERT lands within milliseconds after both checks. The admin sees `isClockedIn` on the inactive employee and can reactivate them so they can clock out. Accepted and documented. (Allowing clock-out while inactive would close this fully; it is a design change that was not approved.)

## M1: never accept a cached time response

**Problem.** time.now is served through a CDN, and a proxy could also cache. An old response passes every validation, because it is internally consistent.

**Change (Infrastructure, `ExternalTimeClient` and client registration):**

1. **Request headers on both providers:** `Cache-Control: no-cache, no-store` and `Pragma: no-cache`.
2. **Reject cached responses:** a response with an `Age` header greater than 0 is `time_source_invalid` (reason "cached response"). The primary then fails over as for any invalid payload (D15, Q3).
3. **Logging:** the existing 1004 invalid-response event, with no personal data.

The H1 check is the backstop for any stale time that gets through.

## M2: forgotten clock-outs are visible and flagged

**Problem.** Admin range views filter on `ClockInAt`, so an open shift that started before `from` isn't shown at all. A shift closed days later looks like any other row.

**Changes:**

1. **Admin shift list:** returns shifts with `ClockInAt` in the range **plus every open shift that started before the range** (of the tenant, or of the filtered employee). Open shifts that started after the range belong to a later period and stay out. The employee's own list is unchanged; their open shift is always on the status panel.
2. **`needsReview`** on shift DTOs (display-only, never persisted, like `isOverdue` in D11): true for a closed shift whose duration exceeds `Attendance:OverdueAfterHours`. Computed from instants, so no "now" is needed.
3. **Web:** the shift table highlights `needsReview` rows like overdue ones, with a "Check" badge and a tooltip. (The UI doesn't know the configured limit, so the label names no number.)

## Tests

**Unit tests (Application, fake ports):**
- Clock-in earlier than the last clock-out → `TimeInconsistent`, no write.
- Clock-in equal to or after the last clock-out → clocked in.
- Clock-in where the employee is deactivated during the time call → `EmployeeInactive`, no write.
- Deactivation that finds an open shift afterwards → reactivated, `HasOpenShift`, sessions not invalidated.

**Unit tests (time client, fake handler):**
- The request carries `Cache-Control: no-cache`.
- A response with `Age: 30` → invalid. For the primary, failover to the secondary.
- `Age: 0` → accepted.

**Unit tests (mapper):** `needsReview` false at exactly the limit, true above it, false while open.

**Integration tests (real SQL Server, fake time source):**
- Overlap → `503 time_source_inconsistent`, and the row count is unchanged.
- Admin shift list includes an open shift that started before `from`.
- A long closed shift has `needsReview: true`.
- Missing tests from the review:
  - `GET /api/attendance/shifts/{id}` of another employee of the same tenant, and of another tenant → 404.
  - DST at the API level: a fall-back night shift (2026-10-24 22:00+02:00 → 2026-10-25 06:00+01:00) returns `durationSeconds` 32400, and the range 2026-10-25..2026-10-25 includes a shift at 02:30+01:00 (the repeated hour).

## Docs

- **DECISIONS.md:** edge cases (overlap refused, deactivation race), limitations (the residual windows above), and the stale-response guard.
- **Design doc:**
    - section 7 (clock-in flow: latest-shift check, `IsActive` re-check)
  - section 8 (cache headers, `Age`)
  - section 13 (new 503 case on clock-in)
- **CLAUDE.md** "Data" section: one line, "a clock-in earlier than the previous clock-out is refused (`time_source_inconsistent`), never clamped".

## Commits

1. H1, overlap refusal, with tests
2. H2, `IsActive` re-check and deactivate-verify, with tests
3. M1, cache headers and `Age` rejection, with tests
4. M2, open shifts in admin views and `needsReview`, with tests
5. Missing cross-tenant and DST API tests
6. Docs

`dotnet build`, `dotnet test`, and in `web/` `npm test`, `npm run lint` and `npm run build`, run before reporting done.

## Out of scope

- The Low items, and the other missing tests from the review.
- Letting an inactive employee clock out (not approved).
- The stale-tab clock-out (needs a request body; separate decision).
