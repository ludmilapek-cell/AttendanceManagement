# Plan: Secondary external time provider

- **Date:** 2026-12-05
- **Status:** Approved by the developer on 2026-12-05 with the recommended answers: Q1 yes (time.now), Q2 a (split the 8 s), Q3 yes, Q4 yes.
- **Changes an approved constraint:** "Punch time: external time API only" (CLAUDE.md). The policy stays *external time only, no fallback to any clock*, but a punch may now be stamped by a **second external provider** when the first gives no valid time. This needs explicit approval, and updates to CLAUDE.md, the design and DECISIONS.md.

## Why

On 2026-12-05, timeapi.io was degraded for more than 10 minutes:
- **Direct probes:** one gave no answer within 10 s, others took 7.2 s and 3.9 s, and one returned `502`.
- **Our attempts:** every one timed out at 2 s, the circuit breaker kept re-opening, and every punch was refused with `503`.

That was the correct fail-closed behaviour. Employees still couldn't punch, though, and a lost punch can't be entered later, because there is no correction workflow yet. DECISIONS.md already lists a secondary independent provider as the first mitigation.

## Candidate providers (checked 2026-12-05)

| Provider | Result | Verdict |
|---|---|---|
| **time.now** `GET https://time.now/developer/api/timezone/Europe/Zurich` | 10/10 OK, average 0.32 s, max 0.70 s. Returns `datetime` with offset, `utc_datetime`, `unixtime`, `utc_offset`, `dst`, `timezone`. | **Proposed secondary** |
| worldtimeapi.org | Connection fails, as in the step-3 trial | Rejected |
| timeapi.world | Connection fails | Rejected |
| timezonedb.com | Needs an API key; free tier limited to 1 request/s | Rejected: too slow for the shift-change rush, and adds a secret |
| api-ninjas.com | Needs an API key | Rejected for now |

**About time.now:**
- **Operator:** Mobile Gateway Limited, Hong Kong. It is independent of timeapi.io (different operator and hosting, served through BunnyCDN).
- **The response is self-checking:** it contains the same instant three ways (local time with offset, UTC time, Unix seconds), so we can verify that the three agree.
- **Risks to accept:**
  - **Terms are contradictory.** The developer page says *"Free World Time API for personal and commercial projects"*, but the general Terms of Service (website) say *"personal, non-commercial purposes"*. For a paying customer this needs confirmation with legal@time.now, or a paid provider.
  - **Attribution:** the developer page asks for a link back to time.now.
  - **No SLA, no stated rate limits,** and the terms can change without notice.
- **Takeaway:** it's a good *secondary*. The production recommendation is unchanged: a paid provider with an SLA (DECISIONS.md section 8).

## Design

### Flow (sequential failover, one overall time budget)

```
punch → FailoverZurichTimeSource
          ├─ primary   (timeapi.io; its own retry, circuit breaker, attempt timeout, budget)
          │    valid time → use it (secondary is NOT called)
          │    unavailable or invalid response → log failover
          └─ secondary (time.now; its own retry, circuit breaker, attempt timeout, budget)
               valid time → use it
               failure → 503 (as today), nothing written
```

The rules:
- **Never "time shopping".** The secondary is asked only when the primary produced **no valid time**. Both are never called to pick one, and a valid primary answer is never replaced.
- **What triggers failover:** `time_source_unavailable` (timeout, retries exhausted, circuit open, transport error, non-success status) and `time_source_invalid` (bad payload). A broken payload means the provider is unhealthy.
- **What doesn't trigger failover:**
  - **`time_source_inconsistent`** (provider time earlier than the clock-in). It is decided *after* a valid time was obtained. Asking another provider for a time that "fits better" would be time shopping. The behaviour stays as today: 503, the shift stays open.
  - **Cancellation by the caller** (`RequestAborted`). If the employee is gone, nothing is retried.
- **Independent circuits.** Each provider has its own circuit breaker. While the primary's circuit is open, punches skip it instantly and go to the secondary, so a long primary outage becomes almost invisible to employees.
- **Recorded source.** `ClockInSource` / `ClockOutSource` store the provider that actually answered (`timeapi.io` or `time.now`). No schema change: the columns are `varchar(64)`. Payroll and audits can see which punches came from which provider.
- **Unchanged:** no DB transaction or connection during the time calls, single-row writes, 503 with zero writes, and no clock, cache or queue fallback.

### Time budget (decision needed: see Q2)

The approved limit on how long an employee waits is **8 s in total**. Recommended split, with the overall 8 s enforced by an outer deadline:

| | Attempt timeout | Retries | Provider budget | Worst case |
|---|---|---|---|---|
| Primary: timeapi.io | 2 s | **1** (was 2) | 4.5 s | about 4.4 s |
| Secondary: time.now | 1.5 s | 1 | 3.5 s | about 3.3 s |
| **Total** | | | **8 s** | **8 s** |

Expected behaviour in today's situation:
- **Before the primary circuit opens:** about 4.5 s, then the secondary answers in about 0.3 s.
- **Once the primary circuit is open:** about 0.3 s per punch.

### Configuration (`TimeProvider` section, validated at startup)

```jsonc
"TimeProvider": {
  "TotalTimeout": "00:00:08",            // approved overall bound, across both providers
  "Primary":   { "BaseUrl": "https://timeapi.io/", "ProviderName": "timeapi.io",
                 "Resilience": { "AttemptTimeout": "00:00:02", "MaxRetryAttempts": 1, "TotalTimeout": "00:00:04.5", "CircuitBreaker": { … } } },
  "Secondary": { "Enabled": true, "BaseUrl": "https://time.now/", "ProviderName": "time.now",
                 "Resilience": { "AttemptTimeout": "00:00:01.5", "MaxRetryAttempts": 1, "TotalTimeout": "00:00:03.5", "CircuitBreaker": { … } } }
}
```

Startup validation adds these checks:
- primary budget + secondary budget ≤ `TotalTimeout`
- both base URLs are HTTPS
- the two provider names are distinct
- the existing per-provider rules (attempt ≤ budget, sampling window ≥ 2 × attempt)

With `Secondary:Enabled = false`, the behaviour is exactly today's single-provider policy. That is also the switch if time.now's terms turn out not to allow our use.

### Code changes (Infrastructure only; Domain, Application, Api and the DB are unchanged)

| File | Change |
|---|---|
| `Time/TimeNowClient.cs` (new) | Typed HttpClient for time.now. Validates: `timezone == Europe/Zurich`; `datetime` parses with an explicit offset; `utc_offset` equals that offset; `utc_datetime` and `unixtime` agree with `datetime` (within 1 s); `dst` agrees with the offset; then `ZurichTimestamp.Create` (offset must match the tz rules). Anything else is invalid. |
| `Time/FailoverZurichTimeSource.cs` (new) | Implements `IZurichTimeSource`: primary, then secondary, with an outer deadline of `TotalTimeout`. If both fail, it throws `TimeSourceUnavailableException`, with `Retry-After` = the shorter remaining break of the two circuits, or 5 s. |
| `Time/TimeApiIoClient.cs` | Unchanged parsing. Registered as a named primary instead of directly as `IZurichTimeSource`. |
| `Time/TimeSourceServiceCollectionExtensions.cs` | One pipeline factory used for both providers (separate pipeline names, so separate circuits). Registers the failover source as `IZurichTimeSource`. |
| `Time/ExternalTimeProviderOptions*.cs` | New shape (Primary / Secondary / TotalTimeout) and validation |
| `Time/TimeSourceLog.cs` | New events: `1007` failover to the secondary (provider, reason, elapsed), `1008` both providers failed. Same no-personal-data rule. |
| `appsettings.json` | New section, as above |
| `web/` footer | "Official time: timeapi.io · time.now" with links (attribution, see Q4) |

Expected size: about half a day, in 3 commits:
1. time.now client and tests
2. failover source, options and wiring, with tests
3. docs

## Edge cases

| Case | Behaviour |
|---|---|
| Clock-in stamped by timeapi.io, clock-out by time.now | Allowed. Each punch records its own source. The duration can be off by the providers' clock difference (normally well under 1 s). |
| Provider clock difference makes a very short shift negative | Existing rule: `503 time_source_inconsistent`, the shift stays open, the event is logged. No clamping. |
| Primary slow but answering in 2–4 s | Answered by the primary on its first attempt or its one retry |
| Primary returns a valid but wrong time (e.g. minutes off) | Not detectable without comparing providers. Accepted, as today; cross-checking is out of scope (doubles calls and needs a tolerance rule). |
| Both providers down | `503`, nothing written: identical to today |
| Secondary disabled in config | Exactly today's behaviour |
| Employee closes the tab during the call | Cancelled; the secondary is not tried; nothing written |

## Tests

**Unit tests:**
- time.now parsing:
  - valid winter (+01:00) and summer (+02:00) payloads
  - the repeated hour when clocks go back, distinguished by its offset
  - wrong zone
  - offset vs `utc_offset` mismatch
  - `unixtime` or `utc_datetime` disagreeing
  - `dst` flag mismatch
  - malformed JSON and missing fields
- Resilience for the secondary pipeline: the existing harness with a fake handler.
- Failover:
  - primary OK → the secondary is never called
  - primary unavailable → secondary used, source `time.now`
  - primary invalid → secondary used
  - primary circuit open → the secondary is called without waiting
  - both fail → `TimeSourceUnavailableException` with `Retry-After`
  - caller cancellation → no failover
  - the overall 8 s deadline holds
  - secondary disabled → single-provider behaviour
- Options validation: budgets over the total, a non-HTTPS secondary, duplicate provider names.

**Integration tests:**
- The existing must-keep tests stay unchanged: 503 with zero rows written, parallel clock-ins, cross-tenant isolation, DST.
- New: startup wiring resolves the failover source, and the API refuses to start with an invalid secondary configuration.

**Manual check:** with the real providers, plus one run with the primary's base URL pointed at an unreachable address, to see a real failover to time.now.

## Docs to update

- **CLAUDE.md:** the punch-time rule ("one of two approved external providers, primary then secondary, only when the primary gives no valid time"), the resilience table (per-provider budgets, 8 s overall) and the logging events.
- **Design doc:** section 8 (providers and pipeline) and a new decision D15 (sequential failover, no time shopping, no cross-check).
- **DECISIONS.md:** section 2 (the secondary provider moves from future work to done; time.now's terms and SLA risks; mixed-source durations) and section 7 (limitations).
- **README:** configuration note and attribution.

## Out of scope

- Hedged or parallel requests to both providers
- Cross-checking providers against each other
- More than two providers
- A paid provider with an SLA
- The audited manual correction workflow

## Decisions needed from the developer

- **Q1. Approve time.now as the secondary provider,** knowing its terms are contradictory about commercial use and that it has no SLA? (Recommended for this assignment. For production, confirm with time.now or replace it with a paid provider.)
- **Q2. Time budget:**
  - a. **Split the 8 s** (primary 1 retry, 4.5 s; secondary 3.5 s). *Recommended:* employees still wait at most 8 s.
  - b. Keep the primary at 8 s and use the secondary only when the primary fails fast (circuit open). It doesn't help in the first seconds of a slowdown.
  - c. Raise the overall limit, e.g. to 12 s (primary 8 s + secondary 4 s). Longer waits, and it widens the "delay ≤ about 8 s" assumption (A8).
- **Q3. Fail over on invalid responses too,** not only on unavailability? (Recommended: yes.)
- **Q4. Add the attribution link** ("Official time: timeapi.io · time.now") to the web app footer? (Recommended: yes; time.now asks for it.)
