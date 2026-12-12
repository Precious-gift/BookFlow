# 03 Concurrency and Integrity

## Overview

This document outlines the two distinct concurrency protocols required to safely manage BookFlow's dynamic scheduling engine. These protocols are approved at the design level but remain subject to verification through rigorous integration testing.

See [02 Data Model](./02-data-model.md) for entity schemas and relationships.

---

## 1. Booking Concurrency (Double-Booking Prevention)

Appointments do not exist as physical "slots" in the database until they are booked. Thus, optimistic row-versioning on an appointment slot is impossible.

### Strategy: SQL Server Serializable Transactions

To guarantee that two customers cannot book the exact same dynamic time slot simultaneously, booking creation requires a **Serializable** isolation level transaction.

1. **Transaction Boundary:** T-32 begins before authoritative business/service/schedule reads and commits after customer matching, reference generation and the `Appointment` insert. Each attempt owns a fresh context and Serializable transaction. Customer matching saves on that context but never owns the commit.
2. **Overlap Predicate:** The application executes a query checking for existing appointments that overlap the requested time bounds and are *not* cancelled:
   `NewStart < ExistingEnd AND NewEnd > ExistingStart AND Status IN ('Pending', 'Confirmed', 'Completed')`
3. **Insertion:** If 0 overlapping records are found, the new `Appointment` is inserted.

### Error Handling and Retries

Under `Serializable` isolation, concurrent overlapping requests will cause SQL Server to issue range locks. If conflicts occur, SQL Server will select a victim and throw a deadlock exception (Error 1205).
- The application must catch transient deadlock exceptions and execute a bounded retry strategy.
- T-32 first resolves the active slug using `Businesses WITH (UPDLOCK, HOLDLOCK)`. This database lock coordinates booking writers across services and the existing parent-first schedule mutation protocol. Serializable service and period reads retain protection until commit. The business-wide overlap predicate uses persisted UTC bounds, excludes Cancelled and permits touching endpoints. The existing `(BusinessId, ReferenceCode)` appointment index can support tenant range protection; no chronological index or migration is introduced. Broader locks remain possible depending on SQL Server's plan. This deliberately serializes booking writes within one business.
- SQL 1205, including wrapped provider failures, and violations specifically naming `IX_Appointments_BusinessId_ReferenceCode` share a maximum of three replays (four attempts total). Each replay reruns all reads, matching and saves. Deadlock backoff is 50/100/200 ms by replay ordinal plus 0–50 ms cryptographic jitter. Exhaustion uses generic 500 Problem Details. Other SQL errors and ambiguous commit failures are not replayed. Cancellation interrupts backoff and database operations. Provider retry-on-failure is rejected to prevent nested retries.
- Rescheduling an appointment uses the exact same transactional boundary and overlap query for the new target time slot.

### Required Integration Tests (Implementation Verification)

This strategy cannot be considered complete until the following integration tests pass against a real SQL Server instance:
- **Concurrent Overlapping Bookings:** Fire numerous simultaneous requests for the exact same slot. Exactly one must succeed.
- **Concurrent Non-Overlapping Bookings:** Fire simultaneous requests for adjacent slots; all must succeed without infinite blocking.
- **Deadlock Recovery:** Force a deadlock to verify bounded retries recover gracefully.
- **Rescheduling Integrity:** Verify rescheduling atomically locks the new slot and releases the old.

---

## 2. Schedule Mutation Concurrency

Changes to a business's `WorkingPeriod` or `UnavailablePeriod` redefine the absolute availability of the business. If concurrent requests modify the schedule, they must not validate against stale data and bypass overlap checks.

### Strategy: Parent Business RowVersion Updates

A `RowVersion` on an individual child period cannot prevent the insertion of overlapping periods. Therefore, we utilize the parent `Business.RowVersion` (a genuine SQL Server `rowversion` column).

1. **Atomic Relationship:** Every mutation (insert, update, or delete) to a `WorkingPeriod` or `UnavailablePeriod` must conditionally update the parent `Business` row within the same transaction.
2. **Protocol Requirement:**
   - PUT opens one explicit transaction through EF Core's execution strategy. It loads the tenant's Business, sets the original RowVersion to the decoded If-Match value and marks only the loaded Name scalar modified. Rewriting its existing value issues a real UPDATE without a schema change or profile-value change.
   - SQL Server checks both Id and original RowVersion and returns the generated token through `OUTPUT INSERTED.[RowVersion]`. Zero matched rows raise an EF concurrency exception at this save boundary, mapped to HTTP 412.
   - The successful parent update holds the write lock while the service reconciles the tenant's children by ID, validates the resulting collections using the T-22 and T-23 validators, saves children and reads the response. Commit precedes the HTTP response. A failure at any stage rolls back both saves, including the persisted parent version.
3. **GET consistency.** A repeatable-read transaction first reads the parent token, retaining its shared lock through both ordered child projections. Every aggregate writer acquires its exclusive parent lock first. This protocol works without a database snapshot-isolation prerequisite.
4. **Retry boundary.** Production uses the SQL Server provider without retry-on-failure enabled. The replacement uses `ExecuteInTransactionAsync` so a retrying strategy can replay the entire unit with cleared tracking state, the original client token and the original UTC instant. Commit verification compares the candidate generated token against the persisted tenant row. If another commit has already superseded the candidate, its earlier outcome cannot be identified from the current row. A client that loses its response must reload and reconcile.

### Required Integration Tests (Implementation Verification)

- **Simultaneous Insertions:** Fire concurrent overlapping `WorkingPeriod` inserts. Exactly one must succeed.
- **Simultaneous Deletions & Updates:** Fire concurrent requests attempting to modify and delete the same periods.
- **No Partial Commits:** Verify that a caught concurrency exception leaves absolutely zero orphaned or partial child records in the database.

*Note: No alternative code path or schedule mutation entry point is permitted to bypass this protocol.*
