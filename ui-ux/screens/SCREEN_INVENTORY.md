# BookFlow Screen Inventory

**Status:** Requirements inventory; not a claim that every listed screen has been exported from Stitch.  
**Visual reference exported in this package:** Public Landing Page — desktop.

| ID | Screen / area | Actor | Required content / purpose | Responsive requirements | Evidence status |
|---|---|---|---|---|---|
| PUB-01 | Public Landing Page | Visitor | Marketing, product value, features, how it works, auth entry points | Desktop/tablet/mobile | Desktop screenshot exported |
| AUTH-01 | Business Owner Registration | Owner | Account creation and validation | Responsive form | Design reference must be matched from Stitch |
| AUTH-02 | Business Owner Sign In | Owner | Authentication and error feedback | Responsive form | Design reference must be matched from Stitch |
| OWN-01 | Owner Dashboard | Owner | KPIs, today's agenda, quick actions | Adapt KPI grid and agenda | Design reference must be matched from Stitch |
| OWN-02 | Appointments | Owner | Calendar/agenda, appointment status actions | Table/calendar adaptation | Design reference must be matched from Stitch |
| OWN-03 | Services | Owner | Service CRUD, duration, informational price, active toggle | Responsive cards/table | Design reference must be matched from Stitch |
| OWN-04 | Availability / Working Hours | Owner | Weekly hours and blocked periods | Wrapping split-shift controls, stacked periods and a native dialog | [Implementation and verification](../../docs/development/OWNER_AVAILABILITY.md) |
| OWN-05 | Customers / CRM | Owner | Customer directory, details, appointment history, internal notes | Responsive list/details | Design reference must be matched from Stitch |
| OWN-06 | Business Profile Overview | Owner | Profile information, logo, public link summary | Responsive layout | Planned in foundation |
| OWN-07 | Edit Business Profile | Owner | Edit profile fields, validation, save/discard states | Responsive form | Planned in foundation |
| OWN-08 | Public Booking Link / Settings | Owner | Public URL, copy action, preview link | Responsive layout | Planned in foundation |
| OWN-09 | Account & Security | Owner | Email, password change, logout | Responsive form | Planned in foundation |
| CUS-01 | Public Booking — Service Selection | Customer | Active services, durations, prices | Responsive service cards | Implemented in T-29 against the service-selection export |
| CUS-02 | Public Booking — Date & Time | Customer | Calendar and available slots | Mobile adaptation, no overflow | Implemented in T-29 against the date/time export |
| CUS-03 | Public Booking — Customer Details | Customer | Full Name required (100 max), Phone required with ISO region selector, Email optional (256 max) | Responsive single-column form | Implemented in T-31 against the CUS-03 HTML export; region selector is integrated within Phone Number |
| CUS-04 | Public Booking — Review | Customer | Appointment summary and edit shortcuts | Responsive summary | Required by foundation |
| CUS-05 | Public Booking — Request Received | Customer | Server reference code, snapshot summary, Pending status, owner-confirmation wording | Responsive read-only confirmation | Live API/proxy/database journey verified against the request-received export; exact 1280/768/390/320 confirmation viewport checks remain outstanding; approved contact omission requires a separate corrective ticket |
| ADM-01 | Admin Dashboard | Platform Administrator | Aggregate KPIs and recent platform activity | Responsive KPI grid | Planned in foundation |
| ADM-02 | Businesses Directory | Platform Administrator | Search/filter/list of registered businesses | Table/cards responsive behavior | Planned in foundation |
| ADM-03 | Business Details | Platform Administrator | Business profile, owner information, usage counts | Responsive details | Planned in foundation |
| ADM-04 | Platform Usage | Platform Administrator | Basic platform volume/registration trends | Responsive charts/metrics | Planned in foundation |
| ADM-05 | Admin Account & Security | Platform Administrator | Credentials/session logout | Responsive form | Planned in foundation |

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
