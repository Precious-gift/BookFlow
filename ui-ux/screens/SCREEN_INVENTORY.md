# BookFlow Screen Inventory

**Status:** Requirements inventory; not a claim that every listed screen has been exported from Stitch.  
**Visual reference exported in this package:** Public Landing Page — desktop.

| ID | Screen / area | Actor | Required content / purpose | Responsive requirements | Evidence status |
|---|---|---|---|---|---|
| PUB-01 | Public Landing Page | Visitor | Marketing, product value, features, how it works, auth entry points | Desktop/tablet/mobile | Desktop screenshot exported |
| AUTH-01 | Business Owner Registration | Owner | Account creation and validation | Responsive form | Design reference must be matched from Stitch |
| AUTH-02 | Business Owner Sign In | Owner | Authentication and error feedback | Responsive form | Design reference must be matched from Stitch |
| OWN-01 | Owner Dashboard | Owner | KPIs, today's agenda, quick actions | Live KPI grid, business-local agenda and quick actions | Revenue, trends and staff elements omitted; verification pending |
| OWN-02 | Appointments | Owner | Calendar/agenda, appointment status actions | Table/calendar adaptation | T-36/T-38 use `exports/bookflow_appointments_schedule` as the accepted local reference; original Stitch approval unverified. Calendar / Agenda plus responsive details drawer, native cancellation confirmation, authoritative status actions and explicit conflict refresh. Frozen foundation tokens take precedence. See `docs/development/OWNER_APPOINTMENTS_UI.md` and `docs/development/OWNER_APPOINTMENT_DETAILS.md`. T-40 adds the owner-only reschedule modal with historical duration, business-local date/UTC slot pickers, activation/eligibility preflight and explicit conflict recovery; real API success/409/412 and 1280/768/390/320px layouts verified. See `docs/development/OWNER_APPOINTMENT_RESCHEDULING.md`. |
| OWN-03 | Services | Owner | Service CRUD, duration, informational price, active toggle | Responsive cards/table | Design reference must be matched from Stitch |
| OWN-04 | Availability / Working Hours | Owner | Weekly hours and blocked periods | Wrapping split-shift controls, stacked periods and a native dialog | [Implementation and verification](../../docs/development/OWNER_AVAILABILITY.md) |
| OWN-05 | Customers / CRM | Owner | T-42 directory plus T-44 contact dossier, complete snapshot history, Completed-only total visits, explicit-save private notes and contact editing | Desktop table ≥1024px; cards below 1024px; modal dossier full width on mobile, max 42rem desktop; nested contact dialog scrolls | T-44 replaces temporary handoff; tenant-scoped GET/PUT, full-replacement protection, unchanged phone identity/no inferred region, retained 409 inputs and cache synchronization. Visible real API/isolated SQL verification at 1280/768/390/320px; export verification/frequency claims omitted. See OWNER_CUSTOMER_DIRECTORY.md for results and concurrency/accessibility limits. |
| OWN-06 | Business Profile Overview | Owner | Profile information, logo, public link summary | Responsive layout | Planned in foundation |
| OWN-07 | Edit Business Profile | Owner | Edit profile fields, validation, save/discard states | Responsive form | Planned in foundation |
| OWN-08 | Public Booking Link / Settings | Owner | Public URL, copy action, preview link | Responsive layout | Planned in foundation |
| OWN-09 | Account & Security | Owner | Email, password change, logout | Responsive form | Planned in foundation |
| CUS-01 | Public Booking — Service Selection | Customer | Active services, durations, prices | Responsive service cards | Implemented in T-29 against the service-selection export |
| CUS-02 | Public Booking — Date & Time | Customer | Calendar and available slots | Mobile adaptation, no overflow | Implemented in T-29 against the date/time export |
| CUS-03 | Public Booking — Customer Details | Customer | Full Name required (100 max), Phone required with ISO region selector, Email optional (256 max) | Responsive single-column form | Implemented in T-31 against the CUS-03 HTML export; region selector is integrated within Phone Number |
| CUS-04 | Public Booking — Review | Customer | Appointment summary and edit shortcuts | Responsive summary | Required by foundation |
| CUS-05 | Public Booking — Request Received | Customer | Server reference code, snapshot summary, Pending status, owner-confirmation wording | Responsive read-only confirmation | Live API/proxy/database journey verified against the request-received export; exact 1280/768/390/320 confirmation viewport checks remain outstanding; approved contact omission requires a separate corrective ticket |
| ADM-01 | Admin Dashboard | Platform Administrator | Four aggregate KPIs and an aggregate-only activity summary | Responsive KPI grid | T-48 implemented; review pending |
| ADM-02 | Businesses Directory | Platform Administrator | Search/filter/list of registered businesses | Table/cards responsive behavior | T-50 implemented; review and full regression result pending |
| ADM-03 | Business Details | Platform Administrator | Business profile, owner information, usage counts and activation confirmation | Responsive details | T-53 live verification completed with noted limitations in development record |
| ADM-04 | Platform Usage | Platform Administrator | Four aggregate KPIs and an aggregate-only activity summary | Responsive KPI grid | T-48 implemented; review pending |
| ADM-05 | Admin Account & Security | Platform Administrator | Read-only account and session logout | Responsive account screen | Implemented (T-51; verification in progress) |

## State inventory

States to implement when relevant:
- Loading, empty, error, and recovery
- Form validation errors and disabled fields
- Saving/submitting and success feedback
- Confirmation dialogs for consequential actions
- Appointment statuses: Pending, Confirmed, Completed, Cancelled
- Responsive navigation open/closed
- Protected-route unauthenticated/unauthorized states

## Export status

Only `exports/public-landing-page-desktop.png` is included as a verified, named screen export in this package. Other source images available in the working session were not automatically assigned to screen names because their identities could not be established with sufficient confidence. Export them from Stitch and map them to this inventory during the next handoff pass.

CUS-04 review/submission and the read-only CUS-05 confirmation are implemented. CUS-05 was verified through one successful live same-origin proxy/API/isolated SQL journey (reference WNED0), with a second explicit journey used to restore the confirmation after testing refresh. Its 201 response reference/status/snapshots, Lagos local date/time, NGN price and required owner-confirmation message were visible; the completed accessibility tree contained zero buttons or links. Refresh returned to Step 1 without an additional POST. Successful-screen responsive verification at exactly 1280/768/390/320 CSS px remains outstanding because the in-app browser did not provide a viewport override. Approved deviation: business contact is omitted because public contracts do not expose it; a separate corrective ticket is required to establish a public contract and presentation. See the public booking development record for details.

T-33 live verification: review, successful booking response, persisted Pending appointment/customer/service snapshots and real 409 recovery were exercised through the real same-origin proxy and isolated migrated LocalDB. T-34 additionally completed live successful booking and confirmation in a separate isolated SQL database; the database was removed after verification. See the public booking development record for evidence and remaining responsive limitation.
