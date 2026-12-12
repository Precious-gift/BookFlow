# T-32 Serializable booking creation

`POST /api/v1/public/b/{slug}/bookings` is anonymous and returns the six-field §2.4 summary only after commit. Unknown payload properties are rejected. The client cannot set tenant, service snapshots, status or end time. Required name/phone, optional email, field bounds and strict UTC `Z` timestamps are validated before opening the transaction. Past/unsupported instants return 400. Resource resolution uses the active slug and a tenant-qualified service query: unknown/inactive business or missing/cross-tenant service returns 404; owned inactive service returns 400.

The user approved optional `customerPhoneRegion` on December 12, 2026. It accepts the ISO alpha-2 region set used by T-31, case-insensitively, and supplies uppercase explicitly to T-30. Null/omitted supplies no region. No locale, currency, timezone or server default is inferred. Existing international clients remain compatible. T-30's valid E.164, deterministic invalid-number fallback, identity length and extension rules remain authoritative. Frontend submission remains T-33 work.

## Transaction and SQL protection

Each attempt creates a new DI scope, DbContext and Serializable SQL Server transaction. It resolves the business with parameterized `SELECT * FROM dbo.Businesses WITH (UPDLOCK, HOLDLOCK) WHERE Slug = @slug AND IsActive = 1`. The existing unique `IX_Businesses_Slug` supports resolution. The retained update lock coordinates booking writers across all services within the business and conflicts with T-24's parent-first schedule update. SQL locks supply the guarantee across processes.

Within that transaction the service reads persisted service activation/duration/price/name, all weekly working periods, intersecting unavailable periods and a business-wide appointment `EXISTS`. The latter uses `BusinessId = @business AND Status <> 'Cancelled' AND StartTime < @end AND EndTime > @start`. Serializable reads protect records and absent ranges until commit. Existing appointment indexes include `(BusinessId, ReferenceCode)`, composite service/customer foreign-key indexes and the clustered primary key. SQL Server can choose broad clustered range scans; no chronological-index performance claim is made. DMV verification observes business update locks and appointment `RangeS-*` key locks; correctness does not depend on forcing a particular index. No schema change is needed.

T-28's pure calculator validates the requested exact start/end on the business-local start date using the authoritative duration, shifts and blocks. It preserves the 15-minute shift anchor, split-shift gaps, continuous touching coverage, midnight flags, DST gaps/folds and elapsed duration. Every non-Cancelled appointment blocks time across services. Half-open bounds permit adjacency. Advisory availability never reserves a slot; any withdrawn/non-grid/out-of-hours slot returns the contract's 409 `Time slot unavailable` Problem Details.

T-30 matching uses the same attempt's context and caller-owned transaction. Its `UPDLOCK, HOLDLOCK` identity query and existing unique identity index remain unchanged. Its customer save does not commit. The appointment stores Pending plus all three authoritative service snapshots, then saves and commits. Failure disposes/rolls back the transaction, including earlier customer inserts or updates. A response is never returned before commit.

## Recovery and security

An explicit loop recognizes SQL 1205 through wrapped exceptions. Deadlocks and reference collisions share three retries after the first attempt, for four attempts total, including mixed failures. Every replay resolves fresh persisted state and matching services. Deadlock delays are 50/100/200 ms by retry ordinal plus 0–50 ms jitter; cancellation interrupts delay and SQL calls. A retrying EF provider strategy is rejected rather than nested. Other SQL failures and ambiguous commit errors are not blindly replayed. Exhaustion returns existing generic 500 Problem Details, never a confirmed 409 conflict.

Reference codes follow the five-character uppercase alphanumeric API example. Each character is selected cryptographically using `RandomNumberGenerator.GetString`. The existing `IX_Appointments_BusinessId_ReferenceCode` unique index is the final guard. Only 2601/2627 naming this exact index qualify as reference collisions. Customer identity/other constraints do not qualify. Collision recovery rolls back the whole transaction and discards its context, preventing retained invalid appointment entities or partial customer writes.

The existing configurable `BookingCreation` limiter defaults to 10 requests/minute/IP, with no queued requests. Existing forwarded-header middleware trusts configured proxies only. The global antiforgery synchronizer-token and origin/referer filters apply, including anonymous requests. The endpoint logs no request/customer/token data and returns no customer identities, private business fields or exception details. Existing per-process rate-limit scaling limitations remain.

## Verification — December 12, 2026

`BookingCreationTestFactory` migrates a GUID-named isolated SQL Server LocalDB database, including the pending T-30 binary-collation migration, and deletes it on disposal. Development database configuration, credentials and schema are untouched. HTTP tests use the production controller, security middleware, EF SQL provider and real database. No InMemory/SQLite or browser substitutes are used.

- Five requests synchronize immediately before the business lock query, using five distinct SQL connections and valid CSRF credentials with rate capacity. Expected/passing outcomes: one 201, four 409s; one persisted appointment and one linked customer, zero orphans.
- Concurrent different-service/different-start overlaps produce one 201 and one 409. Concurrent adjacent appointments both commit. Pending/Confirmed/Completed block; Cancelled permits rebooking.
- A real SQL Server cycle holds a service X lock in a peer transaction while booking holds the business U lock; the peer then requests the business X lock. Booking uses low deadlock priority. EF diagnostics record actual SQL error 1205; the complete booking replays and returns 201 on its second attempt, persisting one appointment/customer.
- Separately, simulated wrapped provider 1205 failures occur at appointment insertion after customer save. One injected failure succeeds on attempt two with distinct DbContext IDs. Repeated failures stop at four attempts with 500 and zero appointment/customer rows. These injections are explicitly simulations, not actual server deadlocks. Tests also cover service-state revalidation and cancellation.
- Actual unique-index reference violations recover with a new code, or exhaust after four attempts with no partial writes. A mixed collision/deadlock test stops at four attempts. Unrelated 547/2601/timeout failures receive no retry; existing customer updates roll back.
- Focused coverage includes strict timestamp and customer/region validation, protected property rejection, authoritative snapshots, tenant reuse/separation, schedule/block/appointment freshness, exact response/privacy, DST, midnight, alignment/gaps, CSRF/origin, rate limits, spoofed forwarded IPs and separate IP capacity.

| Check | Final result |
| --- | --- |
| Focused `BookingCreationTests` | 57 passed, zero failed/skipped |
| Full `dotnet test backend/BookFlow.sln --no-restore -m:1` | 511 passed: 189 Infrastructure + 322 API; zero failed/skipped |
| `dotnet build backend/BookFlow.sln --no-restore -m:1 --verbosity quiet` | Passed, zero warnings/errors |
| `git diff --check` | Passed; existing LF/CRLF notices only |

The first full run found the architecture audit's explicit public-controller list lacked the new `BookingsController` (510 passed, one failed). Adding it alongside `PublicBookingController` preserved the existing audit; the complete rerun passed. Focused development runs also corrected a simulated SqlException helper signature and a test's overly narrow index-plan assumption. No production workaround or forced index was introduced.

Final Git state: `main`, 22 modified tracked files, 91 untracked files and nothing staged, including the pre-existing dependency/UI work. T-32 contributes 10 new files and changes six existing files. No frontend tests or browser verification were run for this backend-only ticket. T-32 is ready for review and can move to Done after acceptance; live Trello comments remain unverified and the pending T-30 development-database migration remains unapplied.

## T-32 files

- API: `Controllers/BookingsController.cs`; registrations in `Program.cs`; slot-specific conflict title in `Middleware/ExceptionHandlingMiddleware.cs`.
- Application: `Interfaces/IBookingCreationService.cs` (creation/reference contracts), `Models/PublicBooking/CreateBookingRequest.cs` (request/response), `Validation/BookingValidation.cs`, `Exceptions/BookingSlotUnavailableException.cs`.
- Infrastructure: `Services/BookingCreationService.cs`, `Services/BookingReferenceGenerator.cs`.
- Tests: `tests/BookFlow.Api.Tests/Integration/BookingCreationTestFactory.cs`, `BookingCreationTests.cs`; public-controller classification in the existing `TenantIsolationTests.cs` architecture audit.
- Documentation: this record, API contracts §2.4, concurrency/integrity §1 and the Phase 5 implementation record. Existing working-tree changes in these documents and `Program.cs` are retained.

## Limits

Live Trello comments were unavailable; the supplied ticket, local backlog manifest, phase plan, architecture and dependency records were inspected. The five-character format follows the contract example; uniqueness scope and bounded recovery were already specified. Business-level serialization favors correctness over same-business write throughput. SQL Server may take broad range locks with current indexes. No email/SMS/payment, receipt lookup, frontend or T-33 implementation is included. No staging, commits, pushes or Trello changes are performed.
