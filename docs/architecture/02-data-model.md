# 02 Data Model

## Overview

This document outlines the approved relational database design for BookFlow, establishing the entities, relationships, tenant isolation strategies, and historical snapshot rules.

## Entity Diagram

```mermaid
erDiagram
    ApplicationUser ||--|| Business : "owns"
    Business ||--o{ Service : "offers"
    Business ||--o{ Customer : "manages CRM"
    Business ||--o{ Appointment : "hosts"
    Business ||--o{ WorkingPeriod : "schedules"
    Business ||--o{ UnavailablePeriod : "blocks"

    Customer ||--o{ Appointment : "books"
    Service ||--o{ Appointment : "is requested for"

    ApplicationUser {
        string Id PK "IdentityUser"
        string Email
    }

    Business {
        guid Id PK
        string OwnerId FK "UNIQUE"
        string Slug UK
        bool IsActive
        string TimeZoneId
        string CurrencyCode
        string CurrencySymbol
        byte[] RowVersion "Concurrency"
    }

    Service {
        guid Id PK
        guid BusinessId FK "Composite UK"
        string Name
        int DurationMinutes
        decimal Price
        bool IsActive
    }

    Customer {
        guid Id PK
        guid BusinessId FK "Composite UK"
        string Name
        string NormalizedPhone
        bool IsPhoneValid
        string Email "Optional"
        string Notes "Optional"
    }

    Appointment {
        guid Id PK
        guid BusinessId FK
        guid CustomerId FK
        guid ServiceId FK
        string ReferenceCode UK_Composite
        datetime StartTime "UTC"
        datetime EndTime "UTC"
        string Status
        string ServiceNameSnapshot
        decimal ServicePriceSnapshot
        int ServiceDurationSnapshot
        byte[] RowVersion "Concurrency"
    }

    WorkingPeriod {
        guid Id PK
        guid BusinessId FK
        int DayOfWeek
        time StartTime
        time EndTime
        bool EndsAtMidnight
    }

    UnavailablePeriod {
        guid Id PK
        guid BusinessId FK
        datetime StartDateTime "UTC"
        datetime EndDateTime "UTC"
        string Reason "Optional"
    }
```

## Entity Responsibilities and Ownership

- **ApplicationUser:** Managed by ASP.NET Core Identity in `BookFlow.Infrastructure.Identity`. Extends `IdentityUser` and handles authentication and roles (`Owner`, `Admin`). Domain business entities reference ownership through `Business.OwnerId` to preserve zero external package dependencies in the Domain layer.
- **Business:** The core tenant entity. Enforces a **strict 1:1 ownership** via a `UNIQUE` constraint on `OwnerId`. The `IsActive` flag controls the platform-level activation state, distinct from `Service.IsActive`. This governs public discoverability and owner mutation access.
- **Service:** Business offerings containing duration and price.
- **Customer:** A tenant-scoped CRM record created during guest booking.
- **Appointment:** A historical and active booking record capturing the exact temporal and financial state of a service at the time of booking.
- **WorkingPeriod:** Represents daily recurring shifts.
- **UnavailablePeriod:** Represents specific absolute blocked time ranges.

## Tenant Isolation and Composite Foreign Keys

To strictly guarantee that an `Appointment` does not reference a `Customer` or `Service` belonging to a different `Business`, the database employs **Composite Foreign Keys**:
1. `Service` and `Customer` contain a `UNIQUE (Id, BusinessId)` constraint.
2. `Appointment` references these tables using the composite keys: `(ServiceId, BusinessId)` and `(CustomerId, BusinessId)`.
This mechanically guarantees cross-tenant integrity at the SQL Server level.

## Temporal Rules and Time Zones

- **UTC Storage:** All absolute instants in time (`Appointment.StartTime`, `Appointment.EndTime`, and `UnavailablePeriod` bounds) are stored strictly in UTC.
- **Business Time Zones:** `Business.TimeZoneId` stores an explicit IANA time-zone identifier (e.g., `America/New_York`). This guarantees accurate resolution of local daylight-saving time shifts when generating dynamic schedules.
- **Working Periods:** Support split shifts (multiple periods per day). **Overnight shifts within a single record are prohibited.** An overnight shift must be modeled as two separate records split at midnight. `WorkingPeriod.StartTime` and `EndTime` are stored as local clock times (`TIME` type) interpreted against `Business.TimeZoneId`; they are not UTC values.

### Recurring working period validation (T-22)

The application uses .NET weekday numbering, Sunday (0) through Saturday (6). Every interval includes its start and excludes its effective end. With `EndsAtMidnight = false`, the end is the stored local time and `StartTime < EndTime` is required. Two shifts can meet at an endpoint or have a gap. Overlapping and identical intervals within one business and weekday are invalid. Input order has no scheduling significance. An omitted weekday has no working hours. An empty list is valid and clears working hours when explicitly submitted under the aggregate replacement contract.

**Exclusive midnight.** CLR `TimeOnly` and SQL Server `time(7)` can store the start of a day (`00:00`). Their range ends one tick before the following midnight. To end a shift exactly there, store `EndTime = 00:00` with `EndsAtMidnight = true`. Any nonzero stored end, even one tick, is invalid with this flag. A flagged period starting at `00:00` covers the full local day. The same two clock values with the flag cleared have zero duration and are invalid.

Validation and future availability calculations use the interval from `StartTime.Ticks` to `GetEffectiveEndTicks()`. The latter returns `TimeSpan.TicksPerDay` for a flagged row and `EndTime.Ticks` otherwise. A Monday shift from 22:00 until Tuesday 02:00 uses a flagged Monday period ending at midnight and an ordinary Tuesday period from 00:00 to 02:00. The same split works from Saturday (6) into Sunday (0). The first period covers time only within its own weekday.

**Migration and writes.** The required SQL `bit` defaults to zero for existing rows and inserts that omit it. Existing clock values keep their meaning. The future aggregate write must validate the entire proposed schedule before saving. The migration adds no row checks, so it can preserve all legacy rows without requiring their contents to satisfy a new constraint. Before downgrading, preserve or explicitly resolve any flagged rows. Dropping the flag retains their clock values but loses their exclusive-midnight meaning.

### Absolute unavailable periods (T-23)

An unavailable period blocks one business for the half-open UTC interval `[StartDateTime, EndDateTime)`. Both bounds are required, non-default UTC `DateTime` values, and the start must precede the end. A single interval can cross midnight, months or years. Adjacent intervals are valid. Overlaps and duplicate bounds within the same business are invalid. The future availability calculation subtracts these blocked intervals from otherwise bookable time.

SQL Server stores each bound in `datetime2(7)`, with one .NET tick of precision. The EF mapping accepts UTC writes and restores `DateTimeKind.Utc` when reading trusted UTC clock values. It preserves the ticks in both directions. The nullable reason maps to `nvarchar(500)`. The application trims surrounding whitespace, treats blank reasons as null and checks the normalized length. The write service must apply that normalization before saving.

Structural validation is independent of the current time, so a stored period remains valid after it ends. Historical immutability requires comparing proposed changes with stored rows at the aggregate write boundary.

T-24 protects completed and ongoing blocks from the moment their start is reached. The aggregate preserves those rows in place, including on an empty-array replacement. See [schedule mutation](./04-api-contracts.md#35-schedule-mutation-fr-09-fr-10) for the approved edit policy and [schedule concurrency](./03-concurrency-and-integrity.md#2-schedule-mutation-concurrency) for the parent locking protocol. T-24 uses the existing SQL Server rowversion and the T-22 midnight-boundary column.

## Customer Matching and Phone Normalization

Customers book without an account. Identity matching relies strictly on the phone number.
- **Valid E.164 Normalization:** Incoming valid phone numbers are formatted to strict E.164 and stored in `NormalizedPhone`. The `IsPhoneValid` category flag is set to `True`.
- **Invalid Fallback:** Unresolvable inputs are stripped of all non-alphanumeric characters and stored in the same column, with `IsPhoneValid = False`.
- **Tenant-Scoped Uniqueness:** `UNIQUE (BusinessId, NormalizedPhone, IsPhoneValid)`. This prevents valid numbers from ever colliding with or silently merging into uncertain invalid inputs.
- **Corrections:** If an owner updates an invalid phone number to a valid one that already belongs to another CRM record, the database constraint cleanly rejects the update, requiring explicit manual CRM deduplication rather than silent data corruption.
- **Optional Email:** Email is strictly optional at booking but can be updated later via the CRM by the owner.

## Customer CRM Data

In addition to identity matching, the `Customer` entity stores CRM data:
- **Name:** Captured during booking. Enforced as `NVARCHAR(100)` at the database and API boundary. While the UI displays this as "Full Name", the canonical data model uses `Name`.
- **Notes:** Optional internal CRM notes managed by the owner, enforced as nullable `NVARCHAR(2000)`. These notes are strictly private CRM data accessible only to the authenticated owner of the tenant business and must never be exposed via public booking endpoints.

## Appointment Lifecycle and History Preservation

- **Statuses:** `Pending`, `Confirmed`, `Completed`, `Cancelled`.
- **Transitions:** `Pending` ➔ `Confirmed` or `Cancelled`. `Confirmed` ➔ `Completed` or `Cancelled`.
- **Reference Codes:** Short random alphanumeric strings generated with a bounded retry loop, enforced by `UNIQUE (BusinessId, ReferenceCode)`.
- **Snapshots:** The service name, price, and duration are snapshotted onto the `Appointment` at booking time to preserve historical accuracy even if the service is later modified.
- **Deletions (RESTRICT):** To preserve CRM and appointment history, foreign-key deletion behavior from `Appointment` to `Service` and `Customer` is set to **RESTRICT**. Services are removed via `IsActive = false` (deactivation), which blocks new bookings while preserving all existing historical records.

## Currency Consistency

To comply with FR-31 while ensuring financial consistency, `Business` stores both `CurrencyCode` (e.g., `USD`) and `CurrencySymbol` (e.g., `$`). These must be updated together atomically; they cannot fall out of sync.

## See Also
- [03 Concurrency and Integrity](./03-concurrency-and-integrity.md)
