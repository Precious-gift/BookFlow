# Owner appointment rescheduling (T-39)

Implements Epic 6 → Feature 6.3 → Stage 6.3.1 → Sub-stage 6.3.1.1, backend only. `PUT /api/v1/appointments/{id}/reschedule` accepts only `{ startTimeUtc }`. Reconnaissance covered the supplied task, local backlog manifest, API §4.4, data model/concurrency specifications, phase record and T-28/T-32/T-37 implementations. No additional ticket comments were available locally; live Trello comments were not accessed.

## Approved decisions

The user explicitly approved these previously undefined cases in this chat on December 12, 2026:

- Same-slot requests revalidate all current availability rules. A valid request returns 200 with unchanged representation/ETag; an unavailable same slot returns 409.
- Inactive catalog services permit rescheduling historical appointments using their original snapshots.
- Proposed starts must be current/future. A past Pending/Confirmed appointment may move to a future slot; past proposed starts return 400.

API and concurrency specifications are unchanged by T-39. The approved decisions are recorded here.

## Contract and validation precedence

The endpoint inherits Owner authorization, authenticated tenant resolution, business activation and global CSRF/origin protection. Authentication/authorization, CSRF, model binding and tenant/activation infrastructure run before action validation as in T-37. Unknown JSON properties are rejected. Inactive-business mutations return 403; the existing activation infrastructure's documented deactivation race policy is unchanged.

Within the action, prohibited owner/tenant query identifiers precede header checks. Missing If-Match returns 428; malformed If-Match returns 400. The existing parser requires exactly one strong quoted `"0x"` plus 16 uppercase hexadecimal digits. Weak tags, wildcard, lists, alternative encodings and directory ETags are rejected.

The transaction locks the business, then projects details scoped by appointment ID and authenticated BusinessId. Missing and foreign-tenant IDs return the same 404. Token mismatch returns 412 before lifecycle or timestamp validation. Only Pending/Confirmed may proceed; Completed/Cancelled return 400. Strict UTC requires seconds, capital Z and at most seven fractional digits, using the same extracted parser as public booking. Past, overflowing or unsupported-calendar instants return field-validation 400. A target interval absent from authoritative availability returns 409. Success returns the T-37 details representation and appointment ETag after commit.

## Historical integrity and availability

Only StartTime and EndTime are marked modified. EndTime uses the original ServiceDurationSnapshot. Identity/reference, tenant, customer/service associations, historical name/duration/price, status and all other fields remain untouched. No current service lookup or snapshot recalculation occurs. The response reuses the explicit T-37 projection without loading CRM notes or the Customer entity.

`AppointmentSlotValidation` extracts T-32's existing temporal/slot checks for booking and rescheduling. It invokes T-28's calculator with caller-supplied duration: current catalog duration for new bookings, historical duration for rescheduling. Working periods, split shifts, contiguous midnight coverage, timezone/DST, shift-anchored 15-minute alignment and unavailable periods retain existing behavior. The SQL overlap predicate spans all business services, excludes Cancelled appointments and excludes the rescheduled ID. Half-open bounds (`existing.Start < new.End && existing.End > new.Start`) permit adjacency.

## Transaction and concurrency

Each attempt owns a fresh DI scope, context, connection and Serializable transaction. The first transactional resource is the same Businesses row used by T-32, acquired with `UPDLOCK, HOLDLOCK`, selected here by authenticated ID rather than public slug. Appointment details/token/lifecycle, working periods, blocks, overlap validation and save execute under that transaction. Parent-before-appointment/schedule ordering coordinates public bookings, reschedules and existing schedule replacements. No new lock mechanism, process lock, index, migration or schema change is introduced. Current indexes may allow broad SQL range locks; same-business reservation writes deliberately serialize.

The SQL write uses the exact original client RowVersion, modifies only time columns and returns OUTPUT INSERTED.RowVersion. A zero-row write becomes 412. Serializable read protection prevents a concurrent status change silently bypassing validated lifecycle. Same-slot success commits its protected read without updating.

Direct/wrapped SQL 1205 alone permits three replays (four attempts), following T-32's 50/100/200 ms backoff plus 0–50 ms cryptographic jitter. Each replay reruns the entire operation, including original ETag, lifecycle, current time and full availability validation. The client token is never replaced. Retry-on-failure providers are rejected to avoid nested retries. Exhaustion returns generic 500. Unrelated SQL failures and ambiguous commit failures are not replayed. Cancellation interrupts database work/backoff. Rollback preserves the original slot and row, including an uncommitted SQL update.

## Verification — December 12, 2026

Tests use the existing AvailabilityTestFactory and GUID-named, migrated, disposable SQL Server LocalDB databases, production HTTP/security/EF paths and actual SQL locking/rowversion. Development configuration, credentials and database migrations are untouched.

- Mandatory scenario passes for Pending and Confirmed: seed 09:00–09:45 UTC, change catalog duration to 15/price to 999/name to Changed catalog, reschedule to 11:00 using a valid ETag, verify persisted 11:00–11:45. Full stored-row comparison preserves status, customer/service/business associations, reference, historical name, price 12.34 and duration 45. The response equals details GET and excludes private notes. Public availability exposes 09:00 and omits 11:00; a new booking at 09:00 returns 201. The moved row remains unchanged after rebooking; its original ETag subsequently returns 412.
- Barriers synchronize distinct real SQL connections before the business lock. Same appointment/same ETag at competing targets: one 200, one 412. Different appointments into one target: one 200, one 409. Public booking versus rescheduling: one success (201 or 200), one 409. Persisted rows show one reservation; losing reschedules retain their original row.
- Concurrent status/reschedule checks original RowVersion SQL predicates and yields one 200 and one 412. Two deliberately inverted real SQL lock cycles force rescheduling to be the low-priority deadlock victim. Whole-operation replay succeeds on attempt two for competing schedule locks. When the peer cancels, replay returns 412 with original timing and the peer's cancellation preserved.
- Separate simulated wrapped SQL 1205 failures after a real SQL update prove rollback, recovery on attempt two, and exhaustion after four attempts with the complete original row unchanged. These injections are distinct from the actual server deadlock scenarios.
- Focused tests cover partial-old-slot self-exclusion, same-slot revalidation/idempotency, inactive catalog/past source approval, terminal/stale precedence, strict UTC/calendar bounds, all-services conflicts, Cancelled exclusion, adjacent intervals, split shifts/blocks, both DST transitions (later fold occurrence only), continuous/discontinuous midnight coverage, missing/malformed/stale and fresh ETags, tenant isolation, protected inputs, anonymous/Admin denial, inactive business, CSRF and untrusted origin.

| Check | Final result |
| --- | --- |
| Focused `dotnet test tests/BookFlow.Api.Tests/BookFlow.Api.Tests.csproj --no-restore --filter FullyQualifiedName~AppointmentRescheduling --verbosity minimal` | 55 passed: 46 SQL integration cases and nine unit cases; zero failed/skipped |
| Full `dotnet test backend/BookFlow.sln --no-restore -m:1 --verbosity minimal` (one complete run) | 644 passed: 455 API + 189 infrastructure; zero failed/skipped; baseline 589 + 55 T-39 cases |
| `dotnet build backend/BookFlow.sln --no-restore -m:1 --verbosity quiet` | Passed, zero warnings/errors |
| `git diff --check` and separate checks of T-39 untracked files | Passed; line-ending notices only |

Test compilation emitted two pre-existing xUnit2031 analyzer warnings in AppointmentDetailsTests; those T-37 assertions were preserved. Early focused attempts corrected compile errors before the passing SQL runs. SQL execution used approved access outside the sandbox. No frontend tests or browser checks were run. Live ticket comments remain unverified, the existing activation race policy remains applicable, and business-level serialization retains its throughput/range-lock tradeoffs. No unresolved T-39 acceptance failure remains. Recommend Done after user review.

## Files and scope

- API: AppointmentsController adds Reschedule; Program registers IAppointmentReschedulingService.
- Application: new IAppointmentReschedulingService, RescheduleAppointmentRequest and UtcTimestamp; BookingValidation delegates to the shared parser.
- Infrastructure: new AppointmentReschedulingService and AppointmentSlotValidation; BookingCreationService delegates to shared slot checks and exposes its existing SQL error classifier internally.
- Tests: new AppointmentReschedulingTests and AppointmentReschedulingValidationTests; AppointmentStatusPreconditionTests receives the new controller constructor argument.
- Documentation: this record and the Phase 6 implementation record.

No frontend/T-40 work, customer self-rescheduling, schema/dependency additions, development database changes, staging, commits, pushes or ticket updates are included. Pre-existing T-35–T-38 changes remain. Completion is subject to review.

Final Git state: `main`, six modified tracked files, 35 untracked files and zero staged files, including the retained T-35–T-38 work. T-39 changes 14 files in the categories above; the pre-existing API-contract and screen-inventory edits are not T-39 changes.

## T-40 owner rescheduling modal and approved availability correction

Implements Epic 6 → Feature 6.3 → Stage 6.3.1 → Sub-stage 6.3.1.2. The mandatory compatibility check found that the public endpoint uses the current catalog duration, includes the appointment itself in overlap checks and rejects inactive services. The user explicitly approved the narrow owner-only GET correction on December 12, 2026 before implementation. Public booking behavior/contracts, schema, lifecycle rules and the authoritative reschedule PUT are unchanged.

### Availability integration

`GET /api/v1/appointments/{id}/reschedule-availability` resolves the authenticated owner's appointment and business, rejects inactive businesses (403) and terminal appointments (400), and returns the existing UTC slot response for an inclusive business-local range of at most 31 dates. A missing/foreign appointment returns 404. Historical duration and self-exclusion come from the stored appointment; no catalog lookup or client duration/appointment override exists. It reads schedule/blocks/business-wide non-Cancelled appointments within a Serializable transaction and calls the existing calculator. Availability remains advisory; PUT still validates under T-39's business lock and exact ETag protection.

The drawer checks today's owner availability before exposing Reschedule, since the profile/auth contracts do not expose business activation. Empty availability still proves eligibility. The modal requests the displayed month (clipped to business-local today), reuses T-29's AvailabilityCalendar, TimeSlots and timezone labels, and sends the exact returned UTC start string. Historical duration/current timing are visible. Unavailable dates, loading, empty month/date, unverified dates and request errors are distinct. Query keys contain tenant, appointment and date bounds; query cancellation and separate keys prevent late date/month responses replacing the active range. Date/month changes clear selection; only a selected slot still present in the current availability revision enables Save. No frontend availability engine is added.

### Mutation and recovery

`rescheduleAppointment` reuses authenticated CSRF bootstrap, shared API client, exact decimal decoder and individual appointment If-Match. A synchronous ref lock plus disabled controls prevents duplicate submission. Mutations never retry and never optimistically change times. Success replaces authoritative details/ETag, closes the modal, shows a success notification and invalidates tenant directory, appointment details, tenant rescheduling availability and the matching business's public availability cache.

409 keeps the modal open, explains the lost slot, clears selection and reloads availability. 412 and ambiguous transport/server outcomes block further writes in both modal and drawer, including after dismissal. An explicit refresh loads authoritative details and availability, reevaluates lifecycle eligibility and never replays the mutation. Failed refresh stays blocked. Validation/auth/activation errors use existing Problem Details conventions. T-38 continues to own all status transitions.

### Design and accessibility

Uses the accepted local OWN-02 `exports/bookflow_appointments_schedule` reference and frozen foundation tokens. The nested native dialog supplies top-modal focus trapping, Escape dismissal and inert background behavior, with an explicitly captured trigger for focus restoration. Busy controls/dismissal are disabled. The layout stacks calendar/slots and footer actions on mobile, uses two columns on larger screens and scrolls vertically within the viewport. Styling is scoped to `.reschedule`; existing public booking components and styling remain unchanged.

### Verification

Verification ran December 12–13, 2026 (Africa/Lagos), using existing disposable SQL Server LocalDB/migration infrastructure and the real API at 127.0.0.1:5079 behind production Next.js localhost:3000. The explicitly isolated `BookFlow_T40_Verify_20261212` database was fully migrated; development configuration/credentials/database were untouched.

| Check | Result |
| --- | --- |
| Focused T-40 components | 19 passed, including mandatory exact PUT/UTC/If-Match/CSRF test |
| Focused SQL `FullyQualifiedName~RescheduleAvailability` | 6 passed, zero failed/skipped |
| Full frontend `npm test -- --maxWorkers=1` | 268 passed across 28 files, zero failed/skipped; baseline 249 + 19; 318.77 seconds |
| Full backend `dotnet test backend/BookFlow.sln --no-restore -m:1 --verbosity minimal` | 650 passed (461 API + 189 infrastructure), zero failed/skipped; baseline 644 + 6 |
| ESLint and `npx tsc --noEmit` | Passed |
| Webpack production build | Passed, including production TypeScript checks and `/portal/appointments` |
| `git diff --check` plus explicit untracked T-40 file checks | Passed; pre-existing Program.cs line-ending notice only |

Component coverage includes all four statuses and activation suppression; business-local display and exact fractional UTC preservation; loading/unavailable/empty/error states; success/closure/cache scoping; duplicate saves; 409 clearing/refetch; 412/network/server ambiguity blocking and explicit fresh-ETag recovery; failed refresh and terminal reevaluation; stale month responses and removed slots; Escape/focus restoration; CSRF preparation failure and validation/activation errors. The T-38 suite mocks the new action boundary to preserve its status-only request assertions; the T-40 suite exercises the real integrated drawer, availability client and mutation client. SQL cases verify historical 45-minute slots after catalog duration changes to 15, partial-old-slot self-exclusion, inactive services, terminal statuses, cross-tenant/missing identity, anonymous access, inactive business, date validation, other-appointment/block exclusion and agreement with accepted/rejected authoritative PUTs. Admin rejection is additionally asserted in the existing T-39 security test.

Visible browser evidence:

- Opened T40FLOW from the real directory and drawer. The service was inactive with current duration 15 minutes; the modal showed historical duration 45 minutes and eligible slots, including the source interval. Current UTC 09:00–09:45 rendered as 10:00–10:45 Africa/Lagos.
- Selected December 14 and 11:00–11:45 local, then Save. Real PUT returned 200 (trace `58100bd0ffeae046bd36f5fc17d6ffe8`). The modal closed, success notification appeared and both drawer/directory changed to 11:00 local.
- Selected 12:00 local while eligible. A separate CSRF-protected guest POST through the same proxy created competing booking OD586 at 11:00–11:15 UTC (201). Save produced genuine 409 (trace `3984a210a43d419ad18e1761369f710d`); the modal stayed open, selection cleared, Save disabled and the lost slot disappeared after availability refresh.
- Selected 13:00 local. A separate SQL helper changed T40FLOW to Confirmed, producing version `0000000000002713`. Save with the original appointment ETag produced genuine 412 (trace `3f6f7f635fac348e7f0d919a73573cca`); modal stayed open and Save disabled. Explicit refresh loaded authoritative details/availability with zero selected radios and no automatic mutation replay. Explicit reselection/Save then returned 200 (trace `bf6f7ea58e3b7e5308eea602bd3726b4`), closed the modal and showed Confirmed at 13:00–13:45 local.
- SQL inspection confirmed T40FLOW Confirmed at 12:00–12:45 UTC with fresh version `0000000000002714`; competing OD586 remained Pending at 11:00–11:15 UTC. Historical duration and financial display remained unchanged.
- Viewports 1280×900, 768×900, 390×844 and 320×740 were visibly inspected. Document scroll widths equalled 1280/768/390/320. Modal client/scroll widths were respectively 751/751, 719/719, 341/341 and 271/271. Calendar/slots used two columns at desktop/tablet, stacked on mobile, with bounded vertical scrolling. The 320px Close label received a no-wrap/shrink fix; the final build and targeted mobile check cover that style-only correction. Temporary viewport overrides were reset.

Verification limitations and recovery notes: no screen-reader/axe audit was run. Browser screenshots occasionally scaled/cropped after viewport changes; DOM viewport/overflow measurements and correctly sized tablet/mobile screenshots supplied the responsive evidence. On closing the final tab immediately after success, an in-flight availability read was cancelled; the existing tenant SQL read/filter logged a provider batch-aborted 500, after the successful PUT and other refreshes completed. This cancellation/logging behavior is outside the narrow correction; persisted success and UI were unaffected. Sandbox LocalDB/cookie-key restrictions required the successful backend run/API/helper outside the sandbox. The initial sandbox backend attempt was interrupted after LocalDB access failures; one complete authorized backend regression then passed. An early frontend run was interrupted to normalize newly generated files to UTF-8; one complete final regression passed. Initial focused assertions/typing/encoding errors were corrected before the passing runs. Two pre-existing xUnit2031 warnings remained in AppointmentDetailsTests. No T-36/T-38 browser suite was repeated.

### T-40 files and scope

- Backend: AppointmentsController adds the owner GET; IAppointmentReschedulingService and AppointmentReschedulingService add its advisory read; AppointmentReschedulingTests adds focused SQL/security coverage. No schema, DI registration, public endpoint or PUT changes.
- Frontend: new reschedule-action, reschedule-modal/styles/tests and rescheduling client; drawer integration; shared existing decimal decoder export; T-38 test isolation at the new action boundary.
- Records: API contract §4.5, this development record, OWN-02 inventory and Phase 6 implementation record.

### Final verification and cleanup

The final style-only production rebuild passed, and final ESLint passed. The 320×740 browser recheck showed Close on one line with a 70×44px button, modal client/scroll width 271/271 and document width 320. Escape dismissed only the modal and restored focus to Reschedule. No functional code changed after the complete regression runs; only no-wrap styling and line-ending normalization followed.

Cleanup completed on December 13, 2026: both verification servers stopped; the isolated SQL database was deleted; the explicitly resolved T40Verify helper directory was removed; localhost ports 3000 and 5079 were unavailable. Temporary browser tabs were closed and viewport overrides reset. Verification logs are retained outside the repository. No development configuration, credentials, database, migrations or unrelated resources were changed.

Verdict: **PASS**, within the recorded accessibility/cancelled-read logging limitations. Recommend moving T-40 to Done after user review. Final Git state: six modified tracked files, 40 untracked files and zero staged files, retaining all T-35–T-39 changes. T-40 changes four backend implementation/test files, eight frontend implementation/test/style files and four documentation records; nothing was staged, committed, pushed or updated in Trello. T-41 was not started. Stop for review.
