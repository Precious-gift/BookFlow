# Owner availability (OWN-04)

T-25 implements `/portal/availability` in the existing owner portal. The sidebar already links to this route and highlights it by pathname. The editor requires an authenticated owner, a successful schedule read and a valid business profile timezone.

## Screen and draft behavior

The screen follows the [OWN-04 export](../../ui-ux/screens/exports/bookflow_working_hours_unavailable_periods/code.html) and [design foundation](../../ui-ux/design-system/AUTHORITATIVE_FOUNDATION_v1.1.md). It retains the Monday-first layout and separate weekly and unavailable-period sections. The export contains sample data, single shifts, placeholder actions and repeated save buttons. The implementation provides split shifts, temporal status, business timezone information and one aggregate Save Changes action. A fresh business opens with seven closed days.

- `WorkingHoursGrid` maps display days to .NET Sunday 0 through Saturday 6. Enabling a day adds an editable 09:00–17:00 shift. Turning it off removes all its shifts from the draft. Removing the last shift closes the day. Additional shifts start blank.
- `SplitShiftRow` edits local wall-clock minutes. An explicit end-of-day checkbox sends `00:00:00` with `endsAtMidnight: true`. A start at midnight with this flag covers 24 hours. Split an overnight shift between its two weekdays.
- `BlockedPeriodsManager` shows dates, times, reasons and text status. Its native modal dialog supports keyboard focus containment and Escape. Add, edit and remove affect the draft until Save Changes. Inline errors keep the entered values available for correction.
- Period rows wrap at narrow widths. Native controls, switch labels and text feedback are shared across desktop, tablet and mobile. Editor actions follow the two sections.
- The initial skeleton and retry state precede any editable schedule. An in-flight save disables edits and repeated submission. Success feedback follows the committed response. The editor warns about unsaved changes before document unload and ordinary same-origin link navigation. Explicit discard and conflict reload require confirmation. Browser Back/Forward within an App Router session and programmatic route changes have no general pre-navigation hook. Logout follows the portal’s session cleanup.

## Times and validation

The profile API supplies `timeZoneId`. Recurring shifts stay in local time. Block boundaries are absolute UTC instants. The blocked-period form resolves a local minute using the IANA rules available through `Intl.DateTimeFormat`. It samples offsets around the date and round-trips candidate instants through the business timezone. A gap yields zero matching instants and a fold yields two. Both require a different local time. Edited boundaries use ISO UTC with millisecond precision and uppercase Z.

The draft retains untouched timestamp strings, including seven-digit fractions, even when the other boundary or the reason changes. Working-time controls likewise retain the original `TimeOnly` strings until that field is edited. Interval comparisons preserve all seven digits. Validation sorts temporary interval lists, accepts adjacency, and rejects duplicates and nested overlaps. New or rescheduled blocks must start in the future. The reason is optional, trimmed, limited to 500 characters and serialized as null when blank.

Completed and ongoing records have no edit or removal actions. The client checks the clock periodically and again at Save. It validates the original protected records against the complete draft, including records removed before they started. The server evaluates its own clock and can still reject an edit made near that boundary.

## API, session and recovery

Each save refreshes the existing CSRF token for the authenticated owner before sending the PUT. If that bootstrap fails, the editor retains the draft for another attempt.

The version-aware wrapper in `lib/api-client.ts` returns parsed data with the same fetch response’s headers. Existing body-only callers, cookie forwarding, CSRF header attachment and Problem Details handling continue through that path. `lib/availability.ts` pairs the returned complete aggregate with the exact quoted strong ETag on GET and PUT. A missing or malformed ETag is an integration error.

The query key includes the owner ID. The first edit pins the base snapshot, including its token. A clean editor reads the latest query result directly. A dirty editor retains its own base and shows a notice when a newer ETag arrives. Save sends both arrays in their draft order, returns persisted child GUIDs, omits IDs for new children and sends the original ETag in `If-Match`. The body has no business ID or version field.

The mutation cancels outstanding reads before the PUT and before installing the server response. The cache and next edit use the committed rows, identifiers and ETag together. Session cleanup cancels queries and clears the cache. A late save checks the owner before writing the cache.

Indexed validation paths resolve against the submitted arrays even though the grid displays weekdays Monday-first. Failed saves preserve edits. A 412 requires an explicit reload. A failed reload preserves the conflict and draft. A 403 explains the business restriction. Unknown child IDs, missing preconditions, missing response versions and uncertain network/server outcomes require a fresh read before another save. Mutations have retries disabled.

## Verification

The component suite drives the interface through React Testing Library and the shared HTTP client with simulated HTTP responses. The mandatory split-shift test asserts the complete PUT, local times, quoted original If-Match, same-origin credentials and CSRF header. Separate tests cover stale drafts, 412 recovery, failed reload, duplicate clicks, older GET cancellation, blocked-period editing and protected precision. The timezone and validation suites use deterministic IANA fixtures and timestamps. The proxy integration suite runs a real Next.js rewrite against a test upstream. The backend integration suite exercises ASP.NET Core and isolated SQL Server databases.

On the T-25 checkout at `413f7266`, all 40 focused tests and all 183 frontend tests passed. The complete backend run passed 163 infrastructure and 236 API tests. ESLint and the Webpack production build passed. The standard Turbopack build failed while processing globals.css because its Node worker exited before connecting.

After separate authorization, SQL Server verified a unique copy-only backup and applied migration `20261207165658_AddWorkingPeriodMidnightBoundary` to the development BookFlowDb. Migration history and the non-null bit column with default false were verified. Before and after migration there were 10 businesses, 1 service, 0 appointments and no schedule rows. Business and service checksums also matched.

A subsequently created disposable owner exercised the production Next.js proxy and the real API in two independent HTTP sessions. Both sessions read the same strong ETag. Split shifts, an exclusive midnight, a full day and a multi-day block persisted on fresh GET. A stale PUT returned 412, an omitted precondition returned 428, a fresh edit preserved the block ID, and an overlap returned 400 without changing the committed version. The test restored the disposable owner's empty schedule. These HTTP checks do not exercise browser rendering or navigation.

The visible in-app browser also exercised the existing disposable owner's UTC schedule. Monday's 09:00–12:00 and 13:00–17:00 shifts, Tuesday's midnight ending and Wednesday's full day survived a refresh. An overlap disabled Save. A future multi-day block survived creation, editing and removal across refreshes. A stale second tab retained its Friday draft, displayed the conflict alert, reloaded the winning version on confirmation, and saved a new change. The walkthrough ended with the original seven closed days and empty blocked-period list restored.

At 1280×900, 768×1024, 390×844 and 320×640 the document width contained the split shifts and conflict alert without horizontal scrolling. The narrow-screen dialog, sidebar, discard prompt and internal-navigation prompt were exercised. Historical and ongoing fixtures were covered by the component and backend tests. The visible disposable tenant contained no historical fixtures.

The final browser recheck confirmed that Escape returned keyboard focus to Add blocked period. An authenticated Monday-hours save survived a refresh, and a second save and refresh restored the original closed day.
