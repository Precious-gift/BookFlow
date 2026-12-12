# Public service and time selection (T-29)

## Route and selection

The App Router page at `/b/[slug]` resolves promised params inside Suspense. The server layout supplies booking metadata and the footer. The root QueryProvider supplies TanStack Query. A slug-keyed client session owns the step, service ID, visible month, civil date and exact slot interval. A new slug or reload starts at Step 1. Guests, Owners and Administrators enter the same public route.

CUS-01 places the business name, optional bio and logo above the progress indicator. HTTP(S) logos load in the browser with no referrer. Missing or failed logos use existing business initials. Native radios enforce one service. Prices use the stored decimal, symbol and code. The catalog decoder preserves cents before JavaScript numeric conversion. Cards and summaries share the hours/minutes format.

CUS-02 shows the selected service, calendar, times and summary. Going back retains the service and the selection for revalidation. Changing the service clears its dependent fields. Changing month or day clears the previous interval. Only the available days in a successful response can be selected. Slot identity includes both original UTC bounds including fractional seconds. Review requires a valid selection and focuses the summary. **Selected slots are not reserved appointments.** Appointment creation must independently revalidate availability.

## Public reads

The shared API client sends same-origin GETs through the existing Next.js rewrite. Each query passes its cancellation signal. Keys begin with `['public-booking', slug]`. The suffix is `['profile']`, `['services']`, or `['availability', serviceId, startDate, endDate]`. The catalog waits for a successful profile. Availability waits for Step 2, the current catalog service and a valid business-local range. All queries retry transient failures once and skip automatic retries for HTTP 400 and 404. These reads require no CSRF token. The pre-existing root provider independently bootstraps CSRF on mount.

Availability has zero stale time and refetches on entry, returning to the tab, reconnect and range/service changes. Its memory cache is scoped by all query arguments. Revalidation temporarily disables selection and review. The latest successful response removes stale dates and slots and announces the change. A missing catalog service returns the user to Step 1. A serviceId validation error refreshes the catalog. An availability 404 refreshes both resources. Date validation and network errors offer retry. A profile or catalog 404 gives the same unavailable-business page. Successful empty results explain whether the catalog or month is empty.

The existing timezone utility calculates today in the business IANA zone. The calendar uses fixed-width civil date keys and UTC-based Gregorian calendar arithmetic. The current range begins today. Future months begin on day one. Every range ends on the visible month's last date, including leap day. Padding cells never enlarge requests. The previous-month control stops at the current month. Selecting a date reads the already-fetched slots for that day.

Only returned intervals appear. A one-shot timer updates at the next known start cutoff or local midnight. Interactions and window return also update the clock. This filters elapsed starts without polling the server. Formatting uses both supplied bounds in business time and labels overnight ends. Duplicate start labels gain UTC offsets. Offset changes within an interval are identified at both ends. Unusable or inconsistent timezones prevent selection.

## Visual and accessibility decisions

Both approved PNGs and their HTML were inspected. The implementation retains the branded header, numbered progress indicator, stacked service cards, blue selections, Monday-first seven-column calendar, time chips and bottom summary. Only API-backed branding and service details appear. All zero-slot days have neutral unavailable semantics. The narrow layout stacks panels and actions and uses shorter calendar markings. Dates have full accessible names, selected and disabled states. Keyboard users can tab between dates and use native radio keys for services and times. Step changes focus the new heading.

The user approved the exports' five-step indicator where the foundation diagram shows four. The user also approved “Review selection” as the temporary Step 2 action. Later steps are labels only. The checked-in phase plan, MVTS, contracts, design foundation and ticket supplied the requirements. Live Trello comments were inaccessible.

## Live verification, December 10, 2026

A dedicated Kestrel and production Next.js process used an isolated SQL LocalDB database created from the EF model schema. Juniper Studio used Asia/Kathmandu, NPR, a 30-minute consultation, a 90-minute session, an inactive service, split shifts, a block and a pending appointment. Juniper Annex had an empty catalog.

The visible in-app browser opened the public URL without login. It showed only the active services. The server logged the public profile, catalog and service-specific availability GETs. The consultation requested `/api/v1/public/b/juniper-t29/services/00000000-0000-4000-8000-000000000029/availability?startDate=2026-12-10&endDate=2026-12-31`. December 11 had twelve consultation choices and four extended-session choices. The consultation response included:

```json
{"startTimeUtc":"2026-12-11T05:00:00Z","endTimeUtc":"2026-12-11T05:30:00Z"}
```

The selected summary showed 10:45 AM–11:15 AM in Kathmandu. Keyboard selection, replacement, summary focus, past and unavailable dates, month navigation, service changes and back navigation were exercised. Blocking that exact time in the fixture and re-entering Step 2 removed the chip, announced the withdrawal and disabled review. A fully blocked January, an empty catalog, an unknown business and a stopped API each produced distinct feedback. Restarting Kestrel and pressing Try again restored availability. No appointment POST was issued.

Both steps were exercised at 1280×900, 768×1024, 390×844 and 320×640. In each case the document scroll width matched its client width. Browser screenshots were inspected during the checks. DST folds and gaps were verified with deterministic tests. T-28 currently emits only the later ambiguous start, so the double-occurrence UI case uses a synthetic two-slot response.

## Change inventory

### Regression record

| Check | Result |
| --- | --- |
| Starting checkout | main at 413f7266, T-20 through T-28 changes present, 183 frontend tests passed |
| Focused T-29 | 18 passed, including selectingServiceSetsActiveStateAndEnablesProgressionToDateTimeStep |
| Complete frontend | 201 passed across 22 files with two workers |
| Focused backend public API and tenant isolation | 48 passed |
| Complete backend, Release | 177 Infrastructure and 265 API passed, both before and after implementation |
| Release backend build | Zero warnings and errors |
| ESLint, TypeScript and Git whitespace checks | Passed |
| Production frontend | Known Turbopack CSS worker panic reproduced. Webpack fallback passed. |
| Fixture cleanup | Both loopback servers stopped. SQL Server returned NULL for the disposable database ID after removal. |

Concurrent verification runs hit the five-second Vitest timeout. The focused and full reruns passed with reduced worker counts and the original assertions and timeouts.

## T-31 customer information intake

CUS-03 extends the existing slug-keyed, in-memory booking session. `CustomerInfoForm` renders exactly three customer information fields: Full Name, Phone Number and Email. It uses the existing `InputField` and `Button` primitives and the `customerInfoSchema` Zod schema. Names are required after whitespace checking and limited to the backend's 100 characters. Email is optional, accepts an empty value, validates nonempty values and respects the backend's 256-character bound. Phone is required and its raw input is retained without JavaScript normalization or truncation. T-30's explicit extension rejection is mirrored in intake validation.

Approved phone decision: a country/region selector is integrated inside the Phone Number control. It stores an explicit ISO 3166-1 alpha-2 region in memory; the selector starts blank and does not infer a region. The raw phone text remains unchanged, so an explicit international calling code such as `+1` or `+234` is preserved. The frontend does not modify backend normalization, endpoints or the booking API contract. The Step 4 handoff keeps the phone and selected region available for the future payload. Limitation: the current booking API contract has no phone-region property, so carrying it to normalization is a future contract responsibility.

Approved CUS-04 boundary: valid CUS-03 submission advances the five-step indicator to a temporary Step 4 handoff. It shows a minimal summary of captured customer details and offers edit/back navigation. This is a documented temporary deviation from the CUS-04 reference; it is not the full review screen and does not submit a booking. T-33 replaces it. Booking selections and entered details remain in memory while navigating backward and forward and reset when the slug-keyed session changes. No customer information is written to browser persistence.

### T-31 verification — December 12, 2026

| Check | Result |
| --- | --- |
| Focused T-31 and booking-flow tests | 18 passed across 2 files |
| Complete frontend regression | 206 passed across 23 files (single worker) |
| ESLint | Passed |
| TypeScript (`npx tsc --noEmit`) | Passed |
| Production frontend build | Passed with the established Webpack fallback |
| `git diff --check` | Passed; Git emitted only existing LF/CRLF working-copy notices |
| Visible in-app browser | Completed Steps 1–3 with an in-memory GET-only public API fixture; validated blank required fields and malformed email, valid progression to the temporary Step 4 handoff, and backward/forward state retention |
| Responsive widths | 1280, 768, 390 and 320 CSS px; `scrollWidth` matched `clientWidth` at each width; reset the viewport after checking |

The browser fixture used a fictional business and service, returned only public profile/catalog/availability reads, and had no booking write route. No appointment was created and no database or migration was used. The live API integration remains outside this frontend-only verification. The country selector and phone details were checked in memory; the future booking API must carry the selected ISO region to T-30 normalization. At 320px the five-stage indicator wraps its labels over multiple lines but remains within the viewport; the form and actions stack cleanly. The Step 4 screen remains a temporary handoff for T-33 to replace.

The original CUS-01/CUS-02 visual and freshness behavior remains governed by the T-29 record above.

### Files

- Updated the existing public route's page, layout and booking-flow-client. Added its scoped booking.css.
- Added booking-brand.tsx, calendar.tsx, time-slots.tsx and booking-flow.test.tsx under frontend/src/components/public-booking.
- Added frontend/src/lib/public-booking.ts and public-booking.test.ts. Extended api-client.ts with an optional exact JSON decoder for the catalog.
- Updated the Phase 5 implementation record and screen inventory. Backend source, schema migrations and later booking features are outside T-29.


### T-33 work in progress

The review step displays the session selection and customer information and offers edit navigation. Submission sends the original selected UTC start, service ID, customer fields and selected phone region through the same-origin API client after CSRF token bootstrap. A synchronous lock prevents repeated clicks and mutation retries are disabled. Conflict clears the slot, invalidates availability and returns to date selection; validation, unavailable resources and rate limits are surfaced. Network and server errors leave the outcome uncertain and disable another submission in the session: without server-side idempotency, a lost response can follow a committed booking. The successful API response is retained in slug-scoped component memory for the minimal Step 5 handoff; T-34 must consume that response for its final confirmation screen. No customer or receipt data is persisted in browser storage.

T-33 verification evidence and remaining limitations are recorded below.

### T-34 CUS-05 confirmation presentation

`BookingConfirmationStep` consumes the exact six fields returned by booking creation: `referenceCode`, `status`, `startTimeUtc`, `endTimeUtc`, `serviceNameSnapshot`, and `servicePriceSnapshot`. It does not derive service name/price from the earlier catalog or derive appointment bounds from the selected slot. UTC instants are formatted in the public profile's `timeZoneId`; the snapshot amount uses its `currencySymbol` and `currencyCode`. The status badge uses the API status and amber pending tokens. A reference hero, read-only appointment summary, and the required owner-confirmation sentence follow the CUS-05 export structure. The complete 201 body remains in slug-keyed React memory only.

**Approved T-34 deviation:** Business contact information is temporarily omitted because neither `/api/v1/public/b/{slug}` nor the §2.4 `201 Created` receipt exposes it. The private authenticated profile's address/phone/email are not used. A separate corrective ticket is required to decide and implement a public contact contract and then display only those public fields. T-34 makes no backend or contract changes and exposes no private contact data.

The receipt screen has no buttons, links, or other self-service actions. The existing success transition replaces Step 4 in-place, and the flow has no back control on Step 5. On refresh or direct route access, the in-memory receipt is absent and the page starts at Step 1; this cannot recreate or resubmit a booking. If Step 5 is entered without receipt data, a neutral “Confirmation unavailable” message renders instead of success. T-33's uncertain submission lock and no-retry behavior are preserved.

T-34 focused component and flow tests verify server reference/status/snapshots, date/time across DST in business timezones, currency formatting, required message, zero controls, missing-state behavior, and one-shot submission protection. Focused component/flow tests passed 24/24. Full frontend regression passed 219/219 across 25 files using `--maxWorkers=1`; ESLint and `npx tsc --noEmit` passed; `npm run build -- --webpack` passed; `git diff --check` passed (existing LF/CRLF notices only). The full run includes a Next proxy integration test that may update its already-modified `tsconfig.json` include to add `.next/dev/dev/types/**/*.ts`; no receipt/customer data is written to storage.


#### T-34 live browser verification — December 12, 2026

Reused the production frontend build and same-origin `/api` proxy with the real API at `localhost:5079` and an isolated SQL Server database named `BookFlow_T34_Verification_20261212`. That database was fully migrated through `20261211200651_CustomerPhoneBinaryCollation`; the development database was not connected or migrated. A disposable `T34 Demo Studio` public business used Africa/Lagos, NGN/₦, a one-hour ₦12,500 `Verification Consultation`, and 09:00–17:00 working periods. Two successful browser submissions were made only in this isolated database: the primary end-to-end check returned `WNED0` for Saturday, December 12, 2026 13:15–14:15 Lagos time; after refresh was verified, a second request restored the browser to CUS-05 and returned `8WO97` for Sunday, December 13 09:00–10:00. SQL inspection after the first journey found exactly one Pending appointment with the matching reference, service snapshots, price, duration and UTC bounds. Refresh returned to Step 1 and issued no second POST (database remained at one appointment at that point). The second explicit submission was deliberate; no booking was automatically retried.

The visible CUS-05 browser screen showed the actual response reference, amber `Status: Pending`, snapshot service name/price, API appointment bounds formatted as Saturday December 12, 2026 and 1:15–2:15 PM (GMT+1), Africa/Lagos, and the exact reassuring message. The hero, progress, status and read-only summary follow the approved request-received reference's card hierarchy and styling; no contact block is shown per the approved deviation. The accessible tree on the completed screen contained zero buttons or links, including no cancel, reschedule, calendar export, print, download, or booking-again controls. Browser screenshots and the accessible tree were inspected at the available in-app panel size (approximately 578 CSS px wide). The in-app browser surface did not expose a viewport override, so successful-screen checks at exactly 1280, 768, 390 and 320 CSS px remain unverified; prior fixed-width checks showed only the missing-profile state and are not counted as CUS-05 responsive evidence.

No frontend implementation changes were required. Therefore the previously completed 24/24 focused, 219/219 full frontend, ESLint, TypeScript and production build results remain applicable. The final diff check is repeated after this documentation update. The isolated API/frontend processes and `BookFlow_T34_Verification_20261212` database are removed after verification; no backend regression was run.

### T-33 live verification — December 12, 2026

The approved CUS-04 export was inspected. The review now groups appointment details and customer information, includes an appointment-summary sidebar and pending-status explanation, and stacks these sections on narrow viewports. Only fields available from the public API are shown. An ambiguous network or server outcome remains locked for the session because the API has no idempotency key; customers are advised to contact the business before trying again. T-34 must use the complete `BookingReceipt` held by the slug-keyed session and implement the final CUS-05 screen.

A visible in-app browser used the production Next.js same-origin rewrite and real API backed by a separately named LocalDB database migrated through `20261211200651_CustomerPhoneBinaryCollation`. A disposable service was selected, customer details entered and the review/customer edit shortcut checked. After a selected 08:00 Lagos slot was blocked in the isolated database, confirmation returned to Step 2 with the conflict message; the date remained selected, the slot was cleared and refreshed availability removed the blocked interval. Customer details were preserved. The 09:00 replacement produced a Step 5 reference and the database showed one Pending appointment at 08:00–09:00 UTC, one linked customer, and the service name, 60-minute duration and 12500.00 price snapshots. The initial seed encoded the currency symbol incorrectly. A fresh migrated fixture with the correct symbol was then checked in the visible browser: the review showed ₦12,500.00 NGN, and the service and date/time edit shortcuts preserved the selection and customer details.

At viewport widths 1280, 768, 390 and 320, the review document scroll width equaled its client width; screenshots at 390 and 320 showed the stacked layout. The viewport was reset. The isolated database and its API/frontend processes were removed after verification. No development database migration was applied.

Final frontend verification: focused booking-flow and review tests passed 24/24; the complete suite passed 217/217 across 24 files with `--maxWorkers=1`. The earlier default-worker timeout did not recur in the reduced-worker runs. ESLint, TypeScript and the Webpack production build passed. The final diff check passed with existing Git line-ending notices. Test coverage exercises payload and CSRF, loading/duplicate locking, receipt handoff, 409 recovery, validation, unavailable resources, rate limits, expired selection and uncertain network/server outcomes. Browser checks used the visible in-app browser.
