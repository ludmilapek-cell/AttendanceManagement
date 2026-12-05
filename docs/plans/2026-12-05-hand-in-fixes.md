# Plan: Hand-in fixes and the move to controllers

- **Date:** 2026-12-05
- **Status:** Approved by the developer on 2026-12-05 ("go ahead with 2, 3, 4, 5 and 6. Also use controllers instead of minimal API").
- **Source:** [docs/evaluation-checklist.md](../evaluation-checklist.md), items 2–6 of the suggested fixes
- **Changes a convention:** CLAUDE.md says "Endpoints are minimal-API groups". The developer decided on controllers. This is recorded as D16, and CLAUDE.md, the design and DECISIONS.md are updated.

## 1. `.gitignore` (evaluation item 2)

- **Add:** `.env.*`, keeping `!.env.example`, and `appsettings.*.local.json`.
- **Check:** `git check-ignore` on sample paths. No tracked file is affected.

## 2. Documentation errors (item 3)

- **DECISIONS.md limitation 7:** state the real behaviour after fix 4. A deactivated user's cookie lives up to 1 min. During that minute, punches **and** admin endpoints are refused at once; only the user's own reads still work.
- **Design doc:** the `Shift` JSON example says `worldtimeapi`. Change it to `timeapi.io` and add `needsReview`.
- **README:** the admin shift row mentions open shifts from before the range and the `isOverdue` / `needsReview` flags.

## 3. Clock-in conflict path never returns 500 (item 6)

**Problem.** After a clock-in loses the unique-index race, the code re-reads the open shift. If the winner already clocked out, the read is null and the code throws.

**Change:**
- `ClockInResult.AlreadyClockedIn.OpenShift` becomes nullable. It is null when the competing shift was already closed again.
- The 409 then carries `openShift: null`. The SPA already reloads the status after every 409.

**Test:** a unit test where the conflict leaves no open shift → `AlreadyClockedIn(null)`, with no exception.

## 4. Deactivated admin can't make changes (item 4)

**Problem.** The `TenantAdmin` policy checks only the role claim. A deactivated admin keeps access to admin endpoints until the security-stamp check (up to 1 min).

**Change:**
- New authorization requirement `ActiveEmployeeRequirement`, added to the `TenantAdmin` policy.
- Its handler re-reads `IsActive` for the `employee_id` claim through `IEmployeeRepository.IsActiveAsync`. The read is tenant-filtered; the tenant middleware runs before authorization.
- If the employee is inactive, the request gets `403`. This costs one primary-key read per admin request.
- The `Employee` policy is unchanged: punches already re-check `IsActive` and return `403 employee_inactive`.

**Tests (integration):**
- A second admin is deactivated. With their existing cookie, admin reads and writes get `403` immediately.
- **Security-stamp expiry:** after deactivation, once the display clock moves past the validation interval, the old cookie gets `401` on every endpoint.

## 5. Controllers instead of minimal APIs (developer decision, D16)

**Change:** the same routes, contracts, status codes and ProblemDetails `code`s. Only the hosting model changes.

- `AuthController` (`/api/auth/login`, `/api/auth/logout`, `/api/me`)
- `AttendanceController` (`/api/attendance/...`, `[Authorize(Policy = Employee)]`)
- `AdminEmployeesController` and `AdminShiftsController` (`/api/admin/...`, `[Authorize(Policy = TenantAdmin)]`)

Implementation details:
- **Rate limiting:** `[EnableRateLimiting]` on punch and login.
- **Anonymous endpoints:** `[AllowAnonymous]` on login and logout. The fallback policy still requires authentication everywhere else.
- **Validation errors:** `[ApiController]` with `InvalidModelStateResponseFactory` mapped to the existing `validation_failed` ProblemDetails, so binding errors keep the same contract.
- **Action results:** actions return `IResult` (supported in MVC since .NET 7), so `ApiProblems` and `TimeSourceProblemResult` stay as they are.
- **Shared helpers:** the date-range parsing and the rate-limit policy names move out of the endpoint classes into small shared classes.
- **Unchanged:** the SPA fallback, health checks and middleware order.

**Tests:** the existing 82 integration tests are the contract test. They must pass unchanged, apart from added tests. A new architecture test checks that every controller requires authorization or is explicitly `[AllowAnonymous]` per action.

## 6. CI (item 5)

New file `.github/workflows/ci.yml`, run on push and pull request. It has two jobs:

**backend** (ubuntu-latest):
1. .NET from `global.json`
2. SQL Server 2022 service container with a CI-only SA password
3. `dotnet build`
4. `dotnet test`, with `ATTENDANCE_TEST_SQL` pointing at the service

**web** (Node 22): `npm ci`, `npm test`, `npm run lint`, `npm run build`.

**Limit:** the workflow can only be proven by running it on GitHub after the push. Locally only the YAML syntax and the commands themselves are checked.

## Docs

- **CLAUDE.md:** the API-surface convention (controllers).
- **Design doc:** D16, plus sections 5 and 13.
- **DECISIONS.md:** D16, limitation 7, and the CI entry in the production chapter.
- **README:** layout and CI.
- **`docs/evaluation-checklist.md`:** add a "Fixed after the evaluation" section; the original findings stay as they were.

## Commits

One focused commit per item, in this order: 1, 2, 3, 4, 5, 6, then docs and the checklist. Verified with `dotnet build`, `dotnet test`, and `npm test`, `npm run lint` and `npm run build`. Nothing is pushed until you ask.
