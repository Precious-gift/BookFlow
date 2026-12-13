# 04 API Contracts

**Status:** Draft — Phase 6.3.5 (Includes Admin API), awaiting full API design completion.

## Overview

This document defines the API contracts for the ASP.NET Core backend. It serves as the design foundation before implementation. 

*Note: The unauthenticated public booking API is defined in Section 2. The authenticated owner API contracts, including API-wide CSRF/antiforgery mitigation and strong ETag concurrency rules, are defined in Section 3. Admin management contracts are defined in Section 7.*

## 1. Common API Standards and Error Policy

### Routing and Formats
- **Versioning:** All endpoints are prefixed with `/api/v1/`.
- **Public vs. Protected:** Public guest endpoints are explicitly isolated under `/api/v1/public/b/{slug}`. Authenticated endpoints will reside elsewhere.
- **Casing:** All JSON request and response payloads use `camelCase`.

### Temporal Representation
- **Absolute Instants:** (e.g., Appointment start/end, Unavailable bounds) use strict ISO 8601 UTC strings: `"2024-11-20T14:30:00Z"`.
- **Local Daily Shifts:** (e.g., Working periods) use local clock strings: `"09:00"`, `"17:30"`.
- **Date Ranges:** Use `"YYYY-MM-DD"`.

*See [02 Data Model](./02-data-model.md) for authoritative temporal and timezone rules.*

### HTTP Status Boundaries
- `200 OK` / `201 Created`: Successful operations.
- `400 Bad Request`: Field-level validation (e.g., missing name, exceeding max length), invalid date formats, past dates, reversed ranges, or business-rule violations (e.g., attempting to book an explicitly `Inactive` service).
- `401 Unauthorized`: The request is unauthenticated or the session is invalid.
- `403 Forbidden`: The request is authenticated, but the user lacks permission (e.g., attempting to perform owner mutations on an inactive business, or an Owner accessing Admin endpoints).
- `404 Not Found`: Resource does not exist, cross-tenant leakage prevention (e.g., owner requesting another business's resource), or an orphaned principal (valid Owner session but missing Business record).
- `409 Conflict`: Concurrency conflicts or genuine availability violations (e.g., slot taken).
- `413 Payload Too Large`: Request body exceeds the permitted limit (e.g., > 1 MB).
- `415 Unsupported Media Type`: Request content-type is not `application/json`.
- `429 Too Many Requests`: Client exceeded rate-limiting thresholds.
- `500 Internal Server Error`: Unexpected server failure.

### Standard Problem Details
All validation and conflict errors use RFC 7807 Problem Details (ASP.NET Core default).

**Example Validation Error (400):**
```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "customerName": ["Name is required."],
    "customerPhone": ["A valid phone number is required."]
  }
}
```
*(Implementation note: The backend must ensure `errors` keys are serialized as `camelCase` to align with the frontend. This framework behavior must be verified during implementation.)*

### Generic Error and Logging Policy
- **JSON Payload Limit:** All endpoints enforcing a request body enforce a strict `1 MB` JSON payload limit to prevent memory exhaustion (resulting in `413 Payload Too Large`).
- **500 Internal Server Error:** Unexpected exceptions MUST return a generic Problem Details title. They MUST NEVER expose SQL details, stack traces, or internal exception messages to the client.
- **Logging Safety:** Request and response bodies are NOT logged by default. Passwords, auth cookies, antiforgery tokens, customer personal data (PII), and internal secrets are explicitly excluded or redacted. The system prefers operational metadata, status codes, duration, and correlation identifiers for troubleshooting.

**Example Concurrency Conflict (409):**
```json
{
  "type": "urn:bookflow:booking:conflict",
  "title": "Time slot unavailable",
  "status": 409,
  "detail": "The requested time slot is no longer available. Please select another time."
}
```

## 2. Unauthenticated Public Booking API

These endpoints serve the public guest booking flow (`/b/[slug]`). Booking is strictly accountless. Server-side validation must ensure that if the business `IsActive` flag is false, all endpoints in this section return `404 Not Found`.

### 2.1 Retrieve Public Business Profile
Loads branding and timezone data (FR-12). Does not expose `OwnerId` or database concurrency tokens.

**`GET /api/v1/public/b/{slug}`**

**Response (200 OK):**
```json
{
  "name": "Acme Services",
  "slug": "acme-services",
  "timeZoneId": "America/New_York",
  "currencyCode": "USD",
  "currencySymbol": "$",
  "bio": "Professional services...",
  "logoUrl": null
}
```

### 2.2 List Active Services
Populates service selection (FR-13, FR-08). Strictly filters for `IsActive = true`.

**`GET /api/v1/public/b/{slug}/services`**

**Response (200 OK):**
```json
[
  {
    "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
    "name": "Standard Consultation",
    "durationMinutes": 60,
    "price": 100.00
  }
]
```

### 2.3 Retrieve Available Booking Slots
Calculates bookable time slots (FR-11, FR-14).

**`GET /api/v1/public/b/{slug}/services/{serviceId}/availability`**

**Query Parameters:**
- `startDate` (Mandatory, `YYYY-MM-DD`, inclusive)
- `endDate` (Mandatory, `YYYY-MM-DD`, inclusive)

**Validation and Timezone Rules:**
- **Range Boundaries:** The maximum range is 31 calendar dates, inclusive of both bounds. Reversed ranges (`endDate` before `startDate`), ranges exceeding the limit, malformed dates, and past dates are rejected with `400 Bad Request`.
- **Empty States:** The response's `days` array must include every calendar date in the requested inclusive range. A valid date with no available slots returns `200 OK` with an empty array (`"slots": []`).
- **Inactive Resources:** Returns `404 Not Found` for invalid business/service relationships. Returns `400 Bad Request` if the service is inactive.
- **Daylight Saving (DST):** Uses `Business.TimeZoneId`. Local times falling into a spring-forward invalid gap are omitted. Ambiguous fall-back times are resolved using the standard (post-transition) offset. *Note: Timezone conversion behavior must be explicitly verified on the intended deployment platform (e.g., Linux container vs. Windows host) during implementation.*

**Response (200 OK):**
```json
{
  "timeZoneId": "America/New_York",
  "days": [
    {
      "date": "2024-11-01",
      "slots": [
        { "startTimeUtc": "2024-11-01T13:00:00Z", "endTimeUtc": "2024-11-01T14:00:00Z" }
      ]
    },
    {
      "date": "2024-11-02",
      "slots": [] 
    }
  ]
}
```

### 2.4 Submit Guest Booking Request
Authoritatively creates a Pending appointment (FR-15, FR-16, FR-17, FR-18).

**`POST /api/v1/public/b/{slug}/bookings`**

**Request Payload:**
```json
{
  "serviceId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
  "startTimeUtc": "2024-11-01T13:00:00Z",
  "customerName": "Jane Doe",
  "customerPhone": "+15550100",
  "customerPhoneRegion": "US",
  "customerEmail": "jane@example.com"
}
```

**Response (201 Created):**
```json
{
  "referenceCode": "XK92M",
  "status": "Pending",
  "startTimeUtc": "2024-11-01T13:00:00Z",
  "endTimeUtc": "2024-11-01T14:00:00Z",
  "serviceNameSnapshot": "Standard Consultation",
  "servicePriceSnapshot": 100.00
}
```

**Authoritative Booking Validation & Concurrency Rules:**
- **Phone Region (T-32 approved amendment, 2026-12-12):** Optional `customerPhoneRegion` accepts an ISO 3166-1 alpha-2 region, case-insensitively; uppercase is passed explicitly to T-30 normalization. Omission/null supplies no region. No region is inferred from business, server, timezone or currency. T-31's selected region can be sent without changing existing international-number clients. Invalid region values return field-level 400; the approved invalid-number fallback and extension rejection remain unchanged.
- **Input boundary:** Required nonempty service GUID, customer name (100 characters maximum), phone compatible with T-30 normalization, and strict UTC `startTimeUtc` with seconds and uppercase `Z` (optional 1–7 fractional digits). Email is optional, valid when nonblank and at most 256 characters. Unknown properties, including client tenant IDs, status, snapshots and end time, return 400.
- **Reference codes:** Five cryptographically random uppercase ASCII letters/digits, unique per business under the existing database index. Collisions and SQL deadlocks share at most three full-transaction retries after the initial attempt. Exhaustion returns the existing generic 500 Problem Details, not a slot conflict. Ambiguous commit failures are not blindly retried.
- **Rate Limiting:** Uses the configurable built-in `BookingCreation` policy, default 10 requests/minute/client IP. Only configured trusted proxies can supply forwarded client IPs. Limit exceeded returns `429 Too Many Requests`. Existing global CSRF and origin checks apply to anonymous booking creation.
- **Overlap Prevention:** A previous availability response is merely advisory. This endpoint MUST authoritatively validate that the requested slot fits entirely within valid working periods and does not overlap any unavailable periods or existing appointments.
- **Transaction Guarantee:** This validation must occur within the approved `Serializable` database transaction. If the slot is no longer bookable, the transaction fails and returns a consistent `409 Conflict`. *See [03 Concurrency and Integrity](./03-concurrency-and-integrity.md).* Note: This design requires real SQL Server integration testing during implementation.
- **Cross-Tenant Security:** Validates that `serviceId` belongs to `slug`. 
- **Inactive Resources:** Returns `404 Not Found` for invalid business/service relationships. Returns `400 Bad Request` if the service is explicitly inactive; inactive services must never be bookable.
- **Phone Normalization:** The provided phone number is processed using the approved two-tier strategy: valid numbers are normalized to E.164, and invalid numbers use the deterministic fallback and validity flag. Customer matching relies strictly on the `(BusinessId, NormalizedPhone, IsPhoneValid)` constraint. *See [02 Data Model](./02-data-model.md#customer-matching-and-phone-normalization).*
- **MVP Exclusions:** Name and Phone are required; Email is optional. Customer accounts, payments, and deposits are strictly excluded. The status is forcefully assigned to `Pending`.

## 3. Authentication & Owner Configuration API

The following endpoints are protected and require the Owner authorization role, except where noted as Public. All mutating operations (POST, PUT, DELETE) must be server-side rejected if the business `IsActive` flag is false, except for account security operations as specified.

### 3.1 Cross-Cutting Security Design
- **Authentication Proxy:** Next.js proxies `/api/*` requests to the ASP.NET Core API. The API authoritatively issues `SameSite=Lax` (or `Strict`), `Secure`, `HttpOnly` cookies. The proxy is responsible for forwarding browser `Cookie` headers to the API and forwarding API `Set-Cookie` headers back to the browser. *Implementation Verification:* Cookie paths, forwarding behavior, and domains across the proxy boundary remain unverified and must be explicitly tested.
- **CSRF/Antiforgery:** Because of cookie authentication, the API utilizes ASP.NET Core's antiforgery mechanism via a global `AutoValidateAntiforgeryTokenAttribute`. This attribute applies to all unsafe browser requests (POST, PUT, DELETE, PATCH) within its configured MVC filter scope. It relies on a two-part synchronizer token: an `HttpOnly` cookie token and a JavaScript-readable request token exposed as `XSRF-TOKEN`. The Next.js frontend reads `XSRF-TOKEN` and echoes it in an `X-XSRF-TOKEN` header on mutating requests. Coverage explicitly includes login, registration, public booking, logout, and password changes; no exceptions are justified because the `/csrf` endpoint allows anonymous token bootstrapping.
- **Origin/Referer Validation:** Unsafe requests are subject to strict full-origin matching (Scheme + Hostname + Effective Port). If both `Origin` and `Referer` are absent or mismatched against an explicit allowlist, the request is rejected with `403 Forbidden`. Trusted forwarded headers (e.g., `X-Forwarded-Host`) must be explicitly configured and must never be derived from arbitrary client-supplied input.
- **Tenant Isolation:** Protected endpoints derive the `OwnerId` and `BusinessId` strictly from the authenticated `ClaimsPrincipal`. They never accept `businessId` in URLs or payloads. If the associated Business record no longer exists, the API returns `404 Not Found`.
- **Authoritative Activation State:** For mutating operations, the business `IsActive` state must be dynamically evaluated against the authoritative SQL Server database, not trusted from a cached principal or client input. *Documented Limitation:* An owner mutation passing this check immediately before an admin deactivation commits may finish afterward.

### 3.2 Authentication & Account
- **`GET /api/v1/auth/csrf` (Public):** An anonymous endpoint dedicated to bootstrapping the CSRF token lifecycle. It explicitly sets the framework-managed `HttpOnly` antiforgery cookie token and exposes the request token through the JavaScript-readable `XSRF-TOKEN` cookie (it does not return raw token values in the response body). Clients must call this before any unsafe operation on a fresh application mount.
- **`POST /api/v1/auth/register` (Public):** Requires `email` (max 256 characters), `password`, `businessName` (max 100 characters; proposed constraint requiring schema alignment) (FR-01). Dedicated strictly to Owner registration; it must not accept client-controlled roles or administrator privileges. Registration must guarantee that no orphaned `ApplicationUser` record remains without its corresponding `Business`; the implementation mechanism required to enforce this guarantee remains subject to verification. **Rate Limited** (returns `429`).
- **`POST /api/v1/auth/login` (Public):** Shared authentication endpoint for both Owners and Admins (FR-02, FR-33). Validates credentials and sets Auth/CSRF cookies. Server-side role membership determines authorization; clients cannot grant themselves privileges. **Rate Limited** (returns `429`).
- **`POST /api/v1/auth/logout`:** Clears the browser cookie and invalidates the current server-side Identity session (FR-03). *Exempt from inactive-business mutation blocks.*
- **`GET /api/v1/auth/me`:** Returns authenticated user profile, including role. The frontend may use the returned role for navigation, but routing is not authorization.
  - Owner Response: `{ "id": "...", "email": "...", "role": "Owner", "businessId": "..." }`
  - Admin Response: `{ "id": "...", "email": "...", "role": "Admin", "businessId": null }`
- **`POST /api/v1/auth/change-password`:** Updates password (FR-32). Authenticated password changes remain supported. *Exempt from inactive-business mutation blocks.* *Scope Decision: Unauthenticated email-based forgotten-password reset is explicitly excluded from the MVP.*

**Session Policy & Revocation:**
- The proposed session policy is a 14-day sliding expiration. This defines idle expiration, not absolute lifetime.
- Changing a password updates the Identity security stamp. The configured validation interval for the security stamp dictates how quickly secondary active sessions are revoked.

### 3.3 Business Profile (FR-04, FR-31)
- **`GET /api/v1/business-profile`:** Returns the authenticated Owner's business profile. The response includes `name`, `slug`, `timeZoneId`, `currencyCode`, `currencySymbol`, `bio`, `logoUrl`, `category`, `address`, `phone`, and business contact `email`. The four contact fields are nullable and return `null` when they have not been configured. The business contact `email` is independent of the Owner's `ApplicationUser.Email` authentication address.
- **`PUT /api/v1/business-profile`:** Updates the profile. The original T-17 fields remain required where applicable; the four contact fields are optional and nullable.
  - `name`: Max 100 characters *(Proposed constraint; requires schema alignment)*.
  - `slug`: Max 100 characters. Permitted characters: lowercase ASCII letters (`a-z`), digits (`0-9`), and hyphens (`-`). A single hyphen may separate alphanumeric segments. Leading, trailing, and consecutive hyphens are prohibited. Must be globally unique (`409 Conflict` if taken) *(Proposed constraint; requires schema alignment)*.
  - `bio`: Optional, Max 2000 characters.
  - `category`: Optional, nullable, Max 100 characters. Surrounding whitespace is trimmed; an empty or whitespace-only value clears the field.
  - `address`: Optional, nullable, Max 500 characters. Surrounding whitespace is trimmed; an empty or whitespace-only value clears the field.
  - `phone`: Optional, nullable, Max 32 characters. The implementation accepts international formatting with an optional leading `+`, digits, whitespace, and common separators (`.`, `-`, `(`, `)`). A supplied value must contain 7–15 digits; country-specific formats and verification are not required. An empty or whitespace-only value clears the field.
  - `email`: Optional, nullable, Max 256 characters. A supplied value must be a valid business contact email address. Surrounding whitespace is trimmed; an empty or whitespace-only value clears the field. Updating it never changes the Owner's authentication email, username, password, or Identity confirmation state.
  - `currencyCode` and `currencySymbol` must be updated atomically together.
  - `timeZoneId`: Must be a valid IANA time zone identifier (validated by the application layer). Modifying it alters future availability calculations but does not shift existing UTC `Appointment` bounds.
  - **Compatibility semantics for newly added contact fields:** an omitted `category`, `address`, `phone`, or `email` property preserves its existing value, which keeps older T-17 clients safe. Explicit `null`, an empty string, or a whitespace-only value clears the field. A valid supplied value updates it. Invalid supplied values return `400 Bad Request` and no profile fields are changed.
  - **Example response (200 OK):**
    ```json
    {
      "name": "Urban Edge Barbershop",
      "slug": "urban-edge-barbershop",
      "timeZoneId": "Africa/Lagos",
      "currencyCode": "NGN",
      "currencySymbol": "₦",
      "bio": "Professional grooming services.",
      "logoUrl": null,
      "category": "Barbershop",
      "address": "123 Example Street",
      "phone": "+2348012345678",
      "email": "contact@example.com"
    }
    ```
  - **Example request (PUT):** Uses the same property names as the response. `category`, `address`, `phone`, and `email` may be omitted for backward compatibility or supplied as `null` to clear them.
  - **Status codes:** `200 OK` for a successful read/update, `400 Bad Request` for validation or prohibited client-supplied tenant properties, `401 Unauthorized` when unauthenticated, `403 Forbidden` for non-Owner or inactive-business mutations, `404 Not Found` when the authenticated Owner's business cannot be resolved, and `409 Conflict` for a duplicate slug.

### 3.4 Service Management (FR-05, FR-06, FR-07, FR-08)
- **`GET /api/v1/services`:** Returns all active and inactive services.
- **`POST /api/v1/services`:** Creates a new service.
  - `price`: Must be >= 0. Free services are permitted.
  - `durationMinutes`: Must be between 5 and 1440, inclusive.
  - *Validation:* Invalid values return `400 Bad Request` using the existing RFC 7807 Problem Details convention. API validation and database constraints must be aligned during implementation.
- **`PUT /api/v1/services/{id}`:** Fully updates a service, including `isActive`. Hard deletion (`DELETE`) is prohibited. Inactive services are hidden from public booking but preserve historical appointment integrity.
  - Applies the same `price` and `durationMinutes` constraints as creation.

### 3.5 Schedule Mutation (FR-09, FR-10)
Schedule mutation uses a single aggregate endpoint to guarantee atomic locking of the entire schedule against the `Business.RowVersion`.

#### Working period boundaries

In the aggregate contract, `startTime` and `endTime` are local clock values in the business timezone. With `endsAtMidnight` omitted or false, `startTime` must precede `endTime` on the same weekday. With `endsAtMidnight: true`, `endTime` must be exactly midnight and denotes the exclusive end of that weekday. A flagged period starting at midnight covers the full local day. The wire clock values always fit in `TimeOnly`.

A Monday 22:00 to Tuesday 02:00 schedule uses these two periods in the aggregate payload.

```json
{
  "workingPeriods": [
    { "dayOfWeek": 1, "startTime": "22:00:00", "endTime": "00:00:00", "endsAtMidnight": true },
    { "dayOfWeek": 2, "startTime": "00:00:00", "endTime": "02:00:00", "endsAtMidnight": false }
  ]
}
```

Intervals include the start and exclude the effective end, so adjacent periods are valid. A contradictory flag, invalid ordering, duplicate or overlap fails the aggregate update with HTTP 400 Validation Problem Details. Errors identify the input position, for example `workingPeriods[0].endTime` for a nonzero flagged end.

#### Unavailable periods

Supply both bounds as ISO 8601 UTC timestamps with a trailing `Z`, for example `2026-12-15T09:00:00Z`. Fractional seconds through seven digits preserve SQL precision. The API checks the input strings before conversion. Missing offsets and numeric offsets (including `+00:00`) return HTTP 400. The application validator accepts non-default `DateTimeKind.Utc` values and rejects local and unspecified kinds.

Validate each business's complete proposed set of blocked intervals, including preserved rows. A period may span multiple dates. Require start before end, allow adjacency, and reject duplicates and overlaps. Normalize the optional reason by trimming it and treating blanks as null. Enforce the 500-character limit on the normalized value. Return HTTP 400 Validation Problem Details with original input positions for submitted rows, for example `unavailablePeriods[2].reason`.

#### Aggregate operations

- **`GET /api/v1/availability`**
  - Returns HTTP 200 with `workingPeriods` and `unavailablePeriods` arrays, including every completed, ongoing and future block for the authenticated business. Each child includes its GUID `id`. Working periods are ordered by weekday, start time, then ID. Blocks are ordered by UTC start, then ID.
  - **Headers:** Returns an opaque, strong ETag compatible with HTTP concurrency (e.g., `ETag: "0x00000000000007D1"`). The ETag is treated as an opaque strong validator.

- **`PUT /api/v1/availability`**
  - **Headers:** Requires the exact strong ETag in `If-Match`. The client must return the strong ETag unchanged. Missing precondition header returns `428 Precondition Required`.
  - A single quoted lowercase `0x` prefix followed by 16 uppercase hexadecimal digits represents the eight SQL Server rowversion bytes. Malformed, weak, wildcard and multiple validators return HTTP 400 Problem Details.
  - Successful PUT returns HTTP 200 with the saved aggregate in GET format and its new ETag. Identical and empty replacements advance the parent version. Allowed cross-origin browser clients can read the ETag header.
  - **Aggregate Replacement Semantics:**
    - Explicitly omitted collection properties leave that collection unchanged.
    - An explicitly empty collection (`[]`) clears editable records in that collection. Historical unavailable periods are preserved.
    - Submitting `null` for a collection returns `400 Bad Request`.
    - Existing editable IDs belonging to the tenant are updated. Omitted editable IDs within a submitted collection are deleted.
    - Omit the child ID to create a new row. Supply weekday and both local clock bounds on each working period. Supply both UTC bounds on each block. The optional reason defaults to null. Null entries and unrecognized object properties return 400.
    - Compare submitted unavailable periods with stored tenant rows. Preserve omitted historical rows and reject attempts to change or remove historical records. Structural validation alone cannot enforce this rule.
    - T-24 approved policy uses one UTC instant per replacement, including retries. Completed blocks have `endDateTime <= referenceUtc`. Ongoing blocks have `startDateTime <= referenceUtc < endDateTime`. Both retain their stored IDs and values. A client may omit them or echo them unchanged. A changed protected row returns 400. New blocks and edited future blocks must start strictly after the reference instant.
    - Duplicate IDs return `400 Bad Request`.
    - Unknown or cross-business IDs return `404 Not Found`, without exposing another business's data.
    - Any validation or concurrency failure leaves working periods and unavailable periods unchanged.
  - **Atomic Concurrency Guarantee:** All child mutations and the conditional parent `Business.RowVersion` update must execute in one atomic database transaction. Concurrency detection depends on a correctly configured EF Core concurrency token and a concurrency-aware conditional update checking the original SQL Server rowversion. A stale token rolls back all child changes. (Do not assume arbitrary SQL automatically triggers EF Core concurrency exceptions).
  - **Conflict Response:** A stale precondition returns `412 Precondition Failed`.
  - The owner UI must keep the original ETag while editing. On 412, preserve the user's draft, reload the committed aggregate and let the owner reconcile the changes before submitting with the refreshed ETag. A profile edit can also invalidate an availability ETag.
  - *Implementation Verification:* Real SQL Server integration tests must cover concurrent schedule mutations to verify rollback and ensure no partial commits occur.

## 4. Owner Appointment Management API

These endpoints are protected and require the Owner authorization role. They strictly isolate data to the authenticated owner's `BusinessId`. All mutating operations (e.g., status changes, rescheduling) must be server-side rejected if the business `IsActive` flag is false.

### 4.1 List Appointments
Retrieves a paginated list of appointments for the owner's business. Private CRM notes are explicitly excluded from the list response to minimize sensitive data exposure.

**`GET /api/v1/appointments`**

**Headers:** Returns a quoted strong SHA-256 ETag computed over normalized date, status and pagination filters and the exact UTF-8 response body. Equivalent filters (including reordered or repeated statuses) normalize identically. A short read-only SQL Server Serializable transaction produces the business timezone, filtered count and page from one consistent database view. The ETag is a list representation validator, not an appointment mutation token; this endpoint defines no conditional request behavior.

**Query Parameters:**
- `startDate` (Optional, `YYYY-MM-DD`): Inclusive start of the local calendar range.
- `endDate` (Optional, `YYYY-MM-DD`): Inclusive end of the local calendar range.
  - *Validation:* If both dates are omitted, the API defaults to the current calendar month according to the business's `TimeZoneId`. A maximum range of 366 calendar days, inclusive, applies when both `startDate` and `endDate` are supplied. Supplying only one date, submitting reversed ranges, or requesting a range exceeding the 366-day maximum returns `400 Bad Request`. The range calculation must be strictly consistent with the business-local calendar semantics.
- `status` (Optional, repeated): Filters by appointment status (e.g., `?status=Pending&status=Confirmed`).
- `page` (Optional, integer): 1-indexed page number. Defaults to `1`.
- `pageSize` (Optional, integer): Items per page. Defaults to `50`. Maximum `100`.
- *Pagination Validation:* Values `< 1` for `page` or `pageSize` return `400 Bad Request`. `pageSize > 100` returns `400 Bad Request` rather than silently clamping.

**Ordering:** Deterministically ordered by `StartTime` ascending, followed by `Id` ascending as a unique tie-breaker.

`servicePriceSnapshot` is the appointment's historical decimal price as a JSON number, independent of the current service catalog price. Format it with the business currency.

**Temporal filtering:** Select appointments by their start time, using the inclusive business-local calendar dates. Convert the start of `startDate` and the start of the day after `endDate` to UTC and use a half-open interval `[start, end)`. Calendar boundaries use the persisted IANA timezone, including its offset transitions. A nonexistent local midnight advances to the first valid local time; an ambiguous midnight uses its earlier UTC occurrence.

**Response (200 OK):**
```json
{
  "items": [
    {
      "id": "app-uuid",
      "referenceCode": "XK92M",
      "status": "Pending",
      "startTimeUtc": "2024-11-01T13:00:00Z",
      "endTimeUtc": "2024-11-01T14:00:00Z",
      "serviceNameSnapshot": "Standard Consultation",
      "servicePriceSnapshot": 50.00,
      "customer": {
        "id": "cust-uuid",
        "name": "Jane Doe",
        "normalizedPhone": "+15550100",
        "isPhoneValid": true
      }
    }
  ],
  "totalCount": 1,
  "page": 1,
  "pageSize": 50
}
```

### 4.2 Get Appointment Details
**`GET /api/v1/appointments/{id}`**

Returns the full appointment details. Must return `404 Not Found` if the appointment belongs to another business. Private CRM notes are explicitly excluded from this payload.

**Headers:** Returns a strong ETag (e.g., `ETag: "0x00000000000007D1"`) required for concurrent mutations.

**Response (200 OK):**
```json
{
  "id": "app-uuid",
  "referenceCode": "XK92M",
  "status": "Pending",
  "startTimeUtc": "2024-11-01T13:00:00Z",
  "endTimeUtc": "2024-11-01T14:00:00Z",
  "serviceNameSnapshot": "Standard Consultation",
  "servicePriceSnapshot": 100.00,
  "serviceDurationSnapshot": 60,
  "customer": {
    "id": "cust-uuid",
    "name": "Jane Doe",
    "normalizedPhone": "+15550100",
    "isPhoneValid": true,
    "email": "jane@example.com"
  }
}
```

### 4.3 Update Appointment Status
**`PUT /api/v1/appointments/{id}/status`**

Transitions the appointment status.

**Headers:** Requires the exact strong ETag in `If-Match`.

**Request Payload:**
```json
{
  "status": "Confirmed"
}
```

**Validation Rules:**
- **Lifecycle Constraints:**
  - `Pending` ➔ `Confirmed` or `Cancelled`.
  - `Confirmed` ➔ `Completed` or `Cancelled`.
  - `Cancelled` and `Completed` are terminal states.
- Returns `400 Bad Request` for unsupported transitions.
- **Idempotency:** Repeating a request for the appointment's current status is explicitly idempotent. It will return `200 OK` (success) without altering the database record.
- **Concurrency Strategy:** Uses a genuine SQL Server `rowversion` concurrency token for the database write, automatically exposing a strong ETag on representations.
  - Missing `If-Match`: Returns `428 Precondition Required`.
  - Stale ETag: Returns `412 Precondition Failed`.

### 4.4 Reschedule Appointment
**`PUT /api/v1/appointments/{id}/reschedule`**

Updates the start time of an existing appointment.

**Headers:** Requires the exact strong ETag in `If-Match`. Missing `If-Match` returns `428 Precondition Required`. Stale ETag returns `412 Precondition Failed`.

**Request Payload:**
```json
{
  "startTimeUtc": "2024-11-02T15:00:00Z"
}
```

**Validation and Integrity Rules:**
- **Status Constraints:** Only `Pending` and `Confirmed` appointments can be rescheduled. Returns `400 Bad Request` otherwise.
- **Duration Snapshot:** The new `endTimeUtc` is calculated using the original `ServiceDurationSnapshot` stored on the appointment. It strictly does *not* use the service's current duration.
- **Temporal & Overlap Validation:** The new `startTimeUtc` is interpreted against the business's `TimeZoneId`. The requested slot is validated against working periods, unavailable periods, and overlap rules.
- **Self-Exclusion:** The appointment being rescheduled must be excluded from its own overlap query.
- Returns `409 Conflict` if the requested slot is unavailable.
- Preserves the appointment identity, customer relationship, and all financial/duration snapshots.
- **Concurrency Strategy:** Enforces optimistic concurrency using the `rowversion` token for the atomic write.
- *Unresolved / Integration Requirement:* The exact transaction boundaries and SQL Server concurrency scenarios for competing reschedules must be empirically tested during implementation; this design document cannot claim empirical verification without executed tests.

### 4.5 Owner Rescheduling Availability (T-40 approved correction)
**`GET /api/v1/appointments/{id}/reschedule-availability`**

Owner authorization and authenticated tenant resolution apply. Required `startDate` and `endDate` are inclusive business-local `YYYY-MM-DD` dates, using the public availability date validation (current/future dates, ordered range, at most 31 dates). The response reuses §2.3's `{ timeZoneId, days: [{ date, slots: [{ startTimeUtc, endTimeUtc }] }] }` structure, includes empty dates, and sends `Cache-Control: no-store`.

- Uses the appointment's `ServiceDurationSnapshot`, never the current catalog duration; inactive services remain eligible under T-39's approved historical-appointment rule.
- Only Pending and Confirmed appointments are eligible (400 otherwise); past source appointments may move to eligible future slots.
- Excludes only this appointment from the business-wide non-Cancelled appointment overlap query. Working periods, unavailable periods, timezone/DST, alignment and midnight rules reuse the existing availability calculator.
- Returns 401 for anonymous, 403 for non-Owner or inactive business, and indistinguishable 404 responses for missing/foreign appointments. Client-supplied tenant identifiers are prohibited. Validation failures return 400 Problem Details.
- Reads its inputs in a Serializable transaction. Results are advisory: the existing reschedule PUT retains all authoritative transaction, availability and exact individual If-Match enforcement. No mutation is performed, no appointment ETag is returned, and no CSRF header is required for this GET.

This owner-only correction was explicitly approved for T-40 on December 12, 2026. The public availability endpoint and contract are unchanged.

## 5. Owner CRM API

These endpoints are protected (Owner role) and enforce strict tenant isolation. CRM notes are private and restricted to the authenticated owner. Mutating operations (e.g., updating profiles) must be server-side rejected if the business `IsActive` flag is false.

### 5.1 List Customers
**`GET /api/v1/customers`**

**Query Parameters:**
- `search` (Optional, string; T-42 approved amendment): Trim surrounding whitespace; omitted/empty is unfiltered. Maximum 256 characters after trimming; longer values return `400 Bad Request`.
  - Match any of customer name, email or stored normalized phone using literal substring matching. Name/email use `Latin1_General_100_CI_AS` (case-insensitive, accent-sensitive); null email does not match. SQL wildcard characters such as `%`, `_`, `[` and backslash are literal text.
  - Phone also supports formatting-tolerant substring matching when input contains at least one ASCII digit and only digits, `+`, ASCII spaces, parentheses, hyphens or periods. Remove these formatting characters from input and stored phone for comparison only. No country-code inference, stored-value changes, phone normalization or customer-identity matching changes.
  - Tenant restriction, search, filtered count, deterministic ordering and pagination execute in SQL. `totalCount` is the filtered tenant total; response structure and notes exclusion remain unchanged.
- `page` (Optional, integer): Defaults to `1`.
- `pageSize` (Optional, integer): Defaults to `50`. Maximum `100`.
  - *Validation:* Values `< 1` for `page` or `pageSize`, or `pageSize > 100`, return `400 Bad Request`.

**Ordering:** Deterministically ordered by `Name` ascending, followed by `Id` ascending as a tie-breaker.

**Response (200 OK):**
```json
{
  "items": [
    {
      "id": "cust-uuid",
      "name": "Jane Doe",
      "normalizedPhone": "+15550100",
      "isPhoneValid": true,
      "email": "jane@example.com"
    }
  ],
  "totalCount": 1,
  "page": 1,
  "pageSize": 50
}
```
*(Note: Private CRM notes are excluded from the list response to minimize payloads, but are available in the details endpoint.)*

### 5.2 Get Customer Details
**`GET /api/v1/customers/{id}`**

Returns the customer's CRM profile and appointment history.

**T-43 approved clarification (2026-12-13):** Owner-only and authenticated-tenant scoped; unknown or cross-tenant IDs return 404. Inactive owners retain read access. History includes every lifecycle status, ordered by `startTimeUtc DESC, Id ASC`, using stored service snapshots. Nullable `email` and private `notes` are returned explicitly as null when absent. Notes remain excluded from the customer directory.

**Response (200 OK):**
```json
{
  "id": "cust-uuid",
  "name": "Jane Doe",
  "normalizedPhone": "+15550100",
  "isPhoneValid": true,
  "email": "jane@example.com",
  "notes": "Prefers morning appointments.",
  "appointmentHistory": [
    {
      "id": "app-uuid",
      "startTimeUtc": "2024-10-01T10:00:00Z",
      "status": "Completed",
      "serviceNameSnapshot": "Standard Consultation",
      "servicePriceSnapshot": 100.00
    }
  ]
}
```

### 5.3 Update Customer CRM Profile
**`PUT /api/v1/customers/{id}`**

Allows the owner to update CRM data.

**Request Payload:**
```json
{
  "name": "Jane Doe",
  "phone": "+15550100",
  "phoneRegion": "US",
  "email": null,
  "notes": null
}
```

**Validation and Normalization Rules:**
- **Replacement Semantics:** This is a complete replacement of the editable CRM profile. Required fields must be present and non-null. Optional fields (`email`, `notes`) are cleared when omitted from the payload or explicitly set to `null`.
- `name` is enforced at a maximum of 100 characters.
- `notes` is optional and enforced at a maximum of 2,000 characters.
- **Phone Processing:** Valid phone inputs are strictly normalized to E.164. Invalid inputs use the deterministic fallback, setting `IsPhoneValid = False`.
- **Phone Region (T-43 approved amendment, 2026-12-13):** Optional `phoneRegion` uses the same case-insensitive ISO 3166-1 alpha-2 validation as T-32's `customerPhoneRegion`. Omission/null supplies no region; no default is inferred. T-30 extension rejection and fallback rules apply. Invalid region values return field-level 400.
- **Uniqueness Protection:** Evaluates the `UNIQUE (BusinessId, NormalizedPhone, IsPhoneValid)` constraint. If the update results in a collision, the API returns `409 Conflict`. The system must never silently merge customer records or reassign history.
- **Response (T-43 approved amendment, 2026-12-13):** 200 OK with the complete §5.2 dossier after persistence, including the ordered history and explicit nullable fields.
- **Concurrency (T-43 approved decision):** No new ETag or If-Match requirement. The existing unique index protects concurrent phone identity writes; a rejected update leaves the complete profile unchanged. Customer identity, tenant and appointment associations/snapshots are preserved.
- **Input/security boundary:** `name` and `phone` are required and nonblank. Email, when supplied, must be valid and at most 256 characters. Unknown payload members (including tenant identifiers) return 400. Owner authorization, authenticated tenant resolution, activation enforcement for writes, and existing CSRF protection apply.

## 6. Dashboard Metrics API

Returns key performance indicators for the owner portal (FR-30). Tenant-scoped.

**`GET /api/v1/dashboard/metrics`**

**Response (200 OK):**
```json
{
  "todayAppointments": 5,
  "upcomingAppointments": 12,
  "totalCustomers": 150,
  "completedAppointments": 340
}
```

**Metric Definitions & Proposed Interpretations:**
- `todayAppointments`: Appointments starting on the current calendar date in the business's local time zone, excluding `Cancelled` statuses.
- `upcomingAppointments`: Future appointments with `Pending` or `Confirmed` status. "Future" is determined by comparing the appointment start time against the current UTC instant.
- `totalCustomers`: Count of all customer records belonging to the business.
- `completedAppointments`: All-time count of appointments in the `Completed` status.
- *Rationale / Approval Required:* These specific criteria are proposed interpretations of the general FR-30 requirement ("executive dashboard metrics"). They must be approved by product stakeholders as they represent business logic decisions rather than explicit MVTS rules.
- The endpoint safely returns `0` where appropriate and does not expose raw PII.

## 7. Administrator Management API

These endpoints are protected and require the `Admin` authorization role. They provide platform-level oversight and control (FR-34, FR-35, FR-36, FR-37, FR-38).

### 7.1 Cross-Cutting Administrator Rules
- **Authorization:** Server-side enforcement of the `Admin` role is mandatory. Standard `Owner` role endpoints cannot be used to gain admin access, and admin authentication must be strictly isolated.
- **Account Provisioning and Recovery:** The MVP explicitly excludes public endpoints for creating, deleting, demoting, or recovering Admin accounts. The initial Admin is provisioned securely during application startup via protected configuration. Admin password recovery is a controlled, operator-authorized procedure.
- **Tenant Scope:** Administrator endpoints have a platform-wide scope, overriding the strict tenant isolation of the Owner API to allow oversight. An Admin viewing another business is a platform operation, whereas an Owner viewing another business is a cross-tenant violation returning `404 Not Found`.

### 7.2 Retrieve Platform Metrics
Retrieves aggregate platform usage information (FR-34, FR-38).

**`GET /api/v1/admin/metrics`**

**Headers:** Requires `Admin` authorization.

**Response (200 OK):**
```json
{
  "totalRegisteredBusinesses": 120,
  "activeBusinesses": 115,
  "totalCustomers": 4500,
  "totalAppointments": 12500
}
```
**Definition & Audit Implications:**
- `activeBusinesses`: Count of businesses where `IsActive` is true.

### 7.3 List Businesses
Searches, filters, and paginates registered businesses (FR-35).

**`GET /api/v1/admin/businesses`**

**Headers:** Requires `Admin` authorization. Returns a strong ETag.

**Query Parameters:**
- `searchTerm` (Optional, string): Searches business name or slug.
- `status` (Optional, string): Filters by business status (e.g., `Active`, `Inactive`).
- `page` (Optional, integer): Defaults to `1`.
- `pageSize` (Optional, integer): Defaults to `50`. Maximum `100`.
  - *Validation:* Values `< 1` for `page` or `pageSize`, or `pageSize > 100`, return `400 Bad Request`.

**Ordering:** Deterministically ordered by `Name` ascending, followed by `Id` ascending as a tie-breaker.

**Response (200 OK):**
```json
{
  "items": [
    {
      "id": "biz-uuid",
      "name": "Acme Services",
      "slug": "acme-services",
      "isActive": true,
      "ownerEmail": "owner@acme.com"
    }
  ],
  "totalCount": 120,
  "page": 1,
  "pageSize": 50
}
```

### 7.4 Get Business Details
Retrieves detailed profile, owner info, and usage metrics for a specific business (FR-36).

**`GET /api/v1/admin/businesses/{id}`**

**Headers:** Requires `Admin` authorization. Returns a strong ETag.

**Response (200 OK):**
```json
{
  "id": "biz-uuid",
  "name": "Acme Services",
  "slug": "acme-services",
  "isActive": true,
  "timeZoneId": "America/New_York",
  "owner": {
    "id": "owner-uuid",
    "email": "owner@acme.com"
  },
  "metrics": {
    "totalCustomers": 150,
    "totalAppointments": 340
  }
}
```
**Validation:**
- Returns `404 Not Found` if the business ID does not exist.

### 7.5 Update Business Status
Activates or deactivates a business account (FR-37).

**`PUT /api/v1/admin/businesses/{id}/status`**

**Headers:** Requires `Admin` authorization, CSRF token via `X-XSRF-TOKEN`, and `If-Match` with exact strong ETag.

**Request Payload:**
```json
{
  "isActive": false
}
```

**Validation and Integrity Rules:**
- **Authorization:** Requires `Admin` role.
- **Not Found:** Returns `404 Not Found` for invalid business IDs.
- **Idempotency:** Repeating a request for the business's current status is explicitly idempotent. It returns `200 OK` without altering the database.
- **Business State & Impact:**
  - *Approved MVP Product Decision:* Deactivation impacts the platform as follows (clarifying FR-37):
    - **Public Booking:** A deactivated business's public booking page and public booking endpoints return `404 Not Found`. New public bookings are prohibited.
    - **Data Preservation:** Existing appointments, customer records, and appointment history are preserved. Deactivation does not automatically cancel appointments or send notifications.
    - **Owner Access:** Owners of deactivated businesses retain read-only access to historical business records upon authentication. Mutating owner operations (e.g., service changes, availability changes, appointment updates/rescheduling, and CRM updates) are denied while the business is inactive.
    - **Admin Access:** Administrator access to business details and activation controls remains fully available.
    - **Enforcement:** Enforcement must be server-side; hiding frontend controls is insufficient.
- **Concurrency:** Requires strong ETag matching using `rowversion`. Missing `If-Match` returns `428 Precondition Required`. Stale ETag returns `412 Precondition Failed`.

## 8. Deferred and Excluded Endpoints
- **Public Receipt Lookup:** A `GET /bookings/{referenceCode}` endpoint is explicitly excluded. The MVP relies on the `201 Created` response to render the in-app confirmation screen. Exposing an accountless lookup introduces PII enumeration risks that outweigh the UX benefit.
