# Owner appointment details and lifecycle (T-37)

Implements Epic 6 → Feature 6.2 → Stage 6.2.1 → Sub-stage 6.2.1.1. `GET /api/v1/appointments/{id}` and `PUT /api/v1/appointments/{id}/status` follow API contracts §4.2–4.3. The local backlog manifest and implementation phase record agree with the task; no additional ticket comments were available in those records. No contract amendment or additional approval was required.

The details projection selects exactly the contract fields, including historical service name, price and duration, UTC start/end and the customer's ID, name, normalized phone, validity flag and email (explicit null when absent). It never selects CRM notes or loads the customer entity. Current catalog values do not replace historical snapshots.

## Lifecycle

Rules live in the reusable domain `AppointmentLifecycle` class.

| Current | Allowed changes | Same status |
|---|---|---|
| Pending | Confirmed, Cancelled | 200 |
| Confirmed | Completed, Cancelled | 200 |
| Completed | None | 200 |
| Cancelled | None | 200 |

Only exact named status strings are accepted; null, unknown, numeric, combined and differently cased values return 400. There are no temporal restrictions. Unknown JSON properties are rejected, including tenant identifiers and attempts to change appointment timing or associations. SQL updates mark only `Status` modified; timing, reference, tenant, customer, service and historical snapshots remain unchanged.

## Preconditions and validation order

Both endpoints reuse `OwnerControllerBase` and authenticated `ITenantContext`. Authentication/authorization, global CSRF protection, model binding and existing tenant/activation filters run before the action. Anonymous users receive 401, Admin users 403. Inactive owners retain GET access but PUT returns 403. Client-supplied business identifiers use existing tenant rejection; owner/tenant query identifiers and unexpected body fields also return 400.

Within PUT, prohibited query identifiers precede header validation. Missing `If-Match` returns 428; malformed headers return 400. Parsing reuses T-24's strict validator: exactly one quoted `"0x"` plus 16 uppercase hexadecimal digits, with no weak prefix, wildcard, list or alternative encoding. The token comes from **Appointment.RowVersion**, never the T-35 SHA-256 list ETag. A syntactically valid token then permits the tenant-scoped appointment lookup: nonexistent and foreign-tenant IDs both return 404. Token mismatch returns 412 before lifecycle validation, including for same-status and unsupported-status requests. A current token with an unsupported status or forbidden transition returns 400.

Same-status requests with a current token return the projected representation and unchanged ETag without attaching or saving an appointment. This is a read at the token comparison point, not a lock on subsequent mutations. Every successful change returns the details representation with the committed status and generated RowVersion ETag.

## Database concurrency

A changed status attaches the already tenant-verified appointment by ID, sets the supplied original RowVersion and marks only Status modified. The existing SQL Server concurrency configuration emits `UPDATE ... WHERE Id = ... AND RowVersion = ... OUTPUT INSERTED.RowVersion`. A zero-row write raises `DbUpdateConcurrencyException`, translated specifically to 412 through `AppointmentChangedException`. There is no concurrency retry and no replacement of the client's original token with a newer one. Each change is one atomic SQL update; no schema or migration changes are needed. The response retains the explicitly projected details and uses SQL's returned token, avoiding a later requery that could report another writer's status.

## Verification

Focused tests cover the complete 16-pair transition matrix in both unit and SQL Server integration tests, undefined enum values, exact DTO shape and raw JSON privacy, snapshot and association preservation, idempotency with unchanged persisted RowVersion, stale same-status rejection, malformed/missing/multiple preconditions, unsupported values, tenant isolation, prohibited input, anonymous/Admin rejection, inactive read/write policy and CSRF token/origin enforcement. Past appointments are used to verify that no temporal restriction was added.

The mandatory cancellation test creates Pending, cancels with its valid ETag, verifies persisted Cancelled and a fresh ETag, then submits Confirmed with that fresh ETag: 400 and an unchanged persisted row. The competing-update test barriers both SQL UPDATEs, inspects their original token predicates and asserts exactly one 200 and one 412, with the winner's response token matching the database.

An empty HTTP header is dropped by HttpClient/TestServer and reaches the API as missing; a direct controller unit test verifies that a genuinely present empty header returns 400. The HTTP suite separately checks an empty quoted validator.

Tests use unique disposable SQL Server LocalDB databases; development database configuration and credentials are unchanged. No frontend tests, browser checks, rescheduling or T-38 work are included.

## Implementation files

- API: `AppointmentsController.cs` adds GetById/UpdateStatus and preserves the existing list endpoint; `Program.cs` registers the details service alongside the existing directory service.
- Application: `IAppointmentDetailsService.cs`, `AppointmentDetails.cs` and `AppointmentChangedException.cs` define the service boundary, explicit DTOs and concurrency failure.
- Domain: `AppointmentLifecycle.cs` centralizes the matrix without modifying the entity or schema.
- Infrastructure: `AppointmentDetailsService.cs` implements tenant-scoped projection and the conditional status write.
- Tests: `AppointmentDetailsTests.cs`, `AppointmentLifecycleTests.cs` and `AppointmentStatusPreconditionTests.cs`.
- Records: this document and the Phase 6 implementation record. Existing T-35/T-36 changes, including their API contract edits, are preserved.

## Executed checks (2026-12-12)

Focused command: `dotnet test tests/BookFlow.Api.Tests/BookFlow.Api.Tests.csproj --no-restore --filter "FullyQualifiedName~AppointmentDetailsTests|FullyQualifiedName~AppointmentLifecycleTests|FullyQualifiedName~AppointmentStatusPreconditionTests" --logger "console;verbosity=normal"`. Result: **57 passed, zero failed or skipped** (19 lifecycle unit cases, one precondition unit case and 37 SQL integration cases). Initial execution found the empty-header transport issue described above; the corrected focused suite passed. Evidence: `tests/t37-focused.log` (ignored local log).

Full regression commands: `dotnet test tests/BookFlow.Api.Tests/BookFlow.Api.Tests.csproj --no-restore` and `dotnet test tests/BookFlow.Infrastructure.Tests/BookFlow.Infrastructure.Tests.csproj --no-restore`, with minimal console logging captured in `tests/t37-api-regression.log` and `tests/t37-infrastructure-regression.log`. Each full suite was executed once: **400 API + 189 infrastructure = 589 passed, zero failed or skipped**, versus the 532-test baseline.

`dotnet build backend/BookFlow.sln --no-restore` passed with zero warnings and errors (`tests/t37-build.log`). `git diff --check` passed. T-37 is ready for review and recommended for Done following approval of this implementation. No staging, commits, pushes, Trello changes or development-database migrations were performed. Git remains dirty with the preserved T-35/T-36 work and the T-37 files listed above; local execution logs are ignored. The API contract diff remains exclusively the pre-existing T-35/T-36 changes.

## T-38 owner details drawer and status actions

Implements Epic 6 → Feature 6.2 → Stage 6.2.1 → Sub-stage 6.2.1.2, frontend only. The local backlog manifest agrees with the supplied scope. No additional ticket comments were available in the connected tools or local ticket record. T-35–T-37 changes are preserved. No API contract or backend implementation changes were made for T-38.

### Components and design

- `components/appointments/appointment-details-drawer.tsx` owns the individual details query, lifecycle mutation, native modal drawer, cancellation confirmation, notifications and refresh recovery.
- `status-action-menu.tsx` renders a labelled action group: Pending → Confirm / Cancel Appointment; Confirmed → Mark Completed / Cancel Appointment; Completed and Cancelled → no mutation actions. These are visible buttons rather than a hidden dropdown so permitted actions remain discoverable.
- `lib/appointments.ts` adds the individual details and status client functions, response-ID validation, strong ETag validation, tenant/details keys and the existing exact-decimal decoder for historical price snapshots.
- `app/(owner)/portal/appointments/page.tsx` replaces the selection handoff with a drawer keyed by tenant and appointment ID. It sits outside directory result rendering so filtered-out rows do not close the drawer. Existing Calendar/Agenda filtering, pagination and query keys are unchanged.

The accepted local OWN-02 export and frozen foundation remain the references. The drawer uses existing surface, border, primary and status tokens, shared Button/StatusBadge and currency formatting. A right-side panel is capped at 512px and fills smaller screens, with independent vertical scrolling and stacked mobile actions. Native `dialog.showModal()` supplies modal focus containment and background inertness. Opening focuses the close button; closing restores the initiating card when it still exists. Escape dismisses only the top dialog and is disabled during a write. Body scroll is restored on unmount. Cancellation initially focuses the safe dismissal action. Existing shared Modal styles informed the confirmation; native dialog supplies the focus behavior absent from that component without changing unrelated modal consumers.

Only contract-supported customer fields, reference, historical service name/duration/price and start/end timestamps are displayed. Both times use the business IANA timezone. The contract has no created/updated timestamps, so none are invented. No current catalog lookup, CRM notes or rescheduling workflow is present.

### Writes, concurrency and synchronization

GET details uses the central header-aware API client, `cache: 'no-store'`, TanStack's AbortSignal and `['appointment-details', tenant, id]`. A freshly opened drawer refetches even when cached. Background focus/reconnect refresh is disabled for details so a conflict requires an explicit owner refresh. Actions remain disabled during reads, read failures, writes or missing/malformed individual ETags.

PUT sends `{ status }` and the exact quoted strong ETag from that appointment's details response as `If-Match`. The directory ETag is never read or used. As in the existing availability editor, an authenticated CSRF bootstrap runs before each mutation, then the shared API client sends the current token and same-origin credentials. A failed bootstrap sends no PUT and allows a safe retry. This avoids stale anonymous tokens after client-side login; it was discovered in real-browser verification.

A synchronous ref lock prevents repeated clicks, including during CSRF bootstrap; TanStack mutation retries are explicitly disabled. Status changes only after a successful response. The successful details body and committed ETag replace the matching query, and invalidation of `['/api/v1/appointments', tenant]` reaches all Calendar/Agenda filters and pages for that tenant only. Explicit details refresh also invalidates this prefix to reconcile changes made elsewhere or an uncertain outcome. A removed filtered card leaves the drawer open. Unmounted drawers cannot apply late mutation bodies; cleared authenticated caches are not repopulated. Request cancellation, tenant/ID query keys, response-ID checking and keyed selection isolate late detail responses.

HTTP 412 shows an accessible error toast, keeps the drawer open, and blocks writes with the rejected token. Only successful explicit refresh unlocks eligible actions from the latest status/ETag. Refresh failure leaves actions blocked. No mutation is replayed. Network/transport failures and 5xx responses are treated as potentially committed writes and require authoritative refresh. Invalid lifecycle/precondition and missing-appointment responses also require refresh. HTTP 403 disables further mutations and explains inactive-business read-only access. The existing auth/profile contracts expose no activation flag, so restriction is learned from the authoritative API rather than inferred from an unsupported frontend field. GET inspection remains available.

Cancel Appointment opens a second labelled/described modal before any PUT. Its copy explains that cancellation releases the reserved slot subject to current availability rules. Keep appointment and Escape dismiss without writing. Explicit confirmation sends Cancelled with the same concurrency safeguards. Terminal responses expose no lifecycle action controls.

### Focused coverage

`appointment-details-drawer.test.tsx` covers loading, snapshots/contact/reference, local time/currency, all four statuses, cancellation dismissal and confirmation, authoritative status/ETag replacement, both tenant directory variants, foreign-tenant isolation, duplicate clicks, 412 blocking and explicit recovery, failed conflict refresh, terminal refresh, 403/400/500/network failures, no automatic mutation retries, invalid ETags, CSRF bootstrap failure, selection/read races, late mutation/cache cleanup, focus/scroll cleanup and absence of rescheduling. The existing directory tests now assert the drawer selection integration.

The mandatory component test uses the real appointment API functions and shared fetch client: clicking Confirm on Pending asserts `/api/v1/appointments/one/status`, `PUT`, `{ status: 'Confirmed' }`, exact `If-Match: "0x00000000000007D1"`, current CSRF header and same-origin credentials. A deliberately different directory ETag is seeded and never used. The successful server response supplies `"0x00000000000007D2"`; the cache and available actions reflect it.

### Real API and responsive evidence (2026-12-12)

Visible in-app browser checks used the real T-37 API at loopback port 5079 through the production Next.js proxy at localhost:3000. The disposable `BookFlow_T38_Verify_20261212` LocalDB database was migrated using the existing EF migration assembly through `20261211200651_CustomerPhoneBinaryCollation`, then seeded with three fictional appointments. The development database, configuration and credentials were not changed. As in the existing disposable SQL verification infrastructure, the helper used the production DbContext/migrations and an explicitly named isolated connection; no backend test endpoint was added. Sandbox restrictions on LocalDB/cookie-key access required running the isolated API/helper outside the sandbox.

Observed checks:

- Agenda opened T38FLOW with historical `Historical precision cut`, 60 minutes and `₦12,500.75 NGN`, while the fixture's current service was 30 minutes / ₦9,000.00. UTC 09:00 rendered as 10:00 Africa/Lagos.
- T38FLOW completed Pending → Confirmed → Completed through actual PUTs (both 200); each response changed the available actions. Closing the drawer showed Completed in the directory. Terminal details had no mutation controls.
- Calendar opened T38CANCEL. Keep appointment left it Pending; explicit confirmation returned Cancelled (200). Reopening after a page reload still showed Cancelled with no mutation actions. SQL inspection confirmed persisted Cancelled with `"0x0000000000002713"`; T38FLOW persisted Completed with `"0x0000000000002712"`.
- T38RACE was opened Pending. A separate helper process updated that row to Confirmed, producing `"0x0000000000002714"`. Clicking Confirm in the unchanged drawer returned genuine HTTP 412 (API trace `eb9e8f7a5ea4899e28d45eb0a6ffe4b9`); the drawer stayed open, its conflict message appeared, and both Confirm and Cancel Appointment were disabled. Explicit Refresh appointment loaded Confirmed and Mark Completed, with no mutation replay.
- Both Confirmed-filtered Calendar and Agenda queries were populated. After completing T38RACE, the drawer remained open with Completed and a dismissible success toast while its card disappeared from Agenda; switching back to cached Calendar also showed the filtered empty state. Removing the filter restored all three appointments. SQL inspection confirmed T38RACE Completed with `"0x0000000000002715"`.
- Drawer viewport checks at 1280×900, 768×900, 390×844 and 320×740 reported document scroll/client widths of 1280/1280, 768/768, 390/390 and 320/320. Drawer widths were 512, 512, 390 and 320px; drawer scroll widths equalled its client widths at every size. Desktop/tablet right alignment, full-width mobile layout, stacked actions and vertical scrolling were visually inspected. The cancellation dialog and final dismissible success toast were checked at 320px (toast width 280px, left 20px). Escape dismissed confirmation while retaining the drawer, and Escape on the drawer restored card focus. Temporary viewport overrides were reset.

Limitations: browser checks were targeted rather than a repetition of the T-36 directory suite; inactive-business, network ambiguity, race/duplicate submission and read-error permutations are covered by components rather than every permutation in a browser. No screen-reader/axe audit was run. The in-app screenshot surface occasionally scaled a mobile override into its larger display surface; viewport/overflow measurements and earlier correctly sized screenshots supported the responsive checks. No full backend regression was run. Rescheduling and T-39/T-40 were not started.

### Final T-38 check results

- Focused: `npm test -- --maxWorkers=1 src/components/appointments/appointment-details-drawer.test.tsx src/components/appointments/appointments.test.tsx` — **30 passed** (21 drawer + 9 directory cases). The mandatory PUT/If-Match case passed. An initial immediate-render assertion was corrected to await the pending UI; real-browser CSRF findings added the bootstrap failure case before final verification.
- Full frontend regression on final code: `npm test -- --maxWorkers=1` — **249 passed across 27 files**, zero failed or skipped (baseline 228; 21 added). Duration 373.43s. An earlier 246-test run preceded the final CSRF/recovery cases and was superseded by this final run.
- `npm run lint` and `npx tsc --noEmit` — passed. `npm run build -- --webpack` — passed on final code, including generated route `/portal/appointments`. `git diff --check` — passed; only pre-existing line-ending notices for T-35/T-37 files were emitted.
- API project build was used only to start the existing real API, with zero warnings/errors. No backend regression suite was run.
- Cleanup completed: the isolated SQL database was deleted, the temporary verification helper removed, both verification servers stopped and their loopback URLs confirmed unavailable. Browser viewport overrides were reset and the verification tab closed. Existing logs were retained; no unrelated resources were removed.

Verdict: **PASS**. All T-38 acceptance criteria are met within the documented browser/accessibility limitations. Recommend moving T-38 to Done after review. Final Git status remains dirty with the preserved T-35–T-37 files plus the frontend implementation/tests and the four updated records (details, appointments UI, screen inventory and phase plan); nothing was staged, committed, pushed or updated in Trello. Stop after T-38 for review.
