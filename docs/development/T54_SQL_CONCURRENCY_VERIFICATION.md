# T-54 SQL Server verification

Verified 2026-12-18. **Verdict: PASS.** The two remaining K-9 assertion gaps are closed. The schedule race independently checks the winning submitted day/time/midnight flag and future interval/reason, preserves historical records, confirms the winning ETag, and rejects the losing payload. Rollback now uses a separately constructed SQL DbContext to verify the original schedule, parent RowVersion, child counts, and zero orphaned child records.

## Traceability and observed results

| Gate | SQL-backed tests in `BookFlow.Api.Tests.Integration` | Expected and observed |
| --- | --- | --- |
| K-8 | `BookingCreationTests.TenSimultaneousHttpRequests_OneCreatedNineConflicts_NoOrphans`, `ConcurrentAdjacentSlotsBothCommit` | Ten distinct SQL connections held at the booking lock boundary: 1 HTTP 201, 9 HTTP 409; one appointment, one customer and matching customer ID. Adjacent requests: 2 HTTP 201 and 2 appointments. |
| K-8 | `ActualSqlServerDeadlock_BookingIsVictimAndWholeTransactionRecovers`, `SimulatedWrappedSql1205_ReplaysWholeTransactionWithFreshContexts`, `CollisionAndDeadlocksShareThreeRetryBudget` | A real SQL Server 1205 victim recovers with the entire transaction replayed. Separately injected wrapped failures verify fresh contexts, the four-attempt limit and no partial customer or appointment on exhaustion. |
| K-9 | `AvailabilityEndpointTests.ConcurrentPutsWithSameETag_CommitOnlyTheWinner`, `PersistenceFailureAfterSql_RollsBackParentAndAllChildren`, `Replacements_AdvanceVersionAndStalePutLeavesCommittedDataIntact` | Both PUTs reach the parent UPDATE with the same original rowversion; 1 HTTP 200 and 1 HTTP 412. The winner's submitted schedule fields are independently checked, historical records remain intact, the losing payload is absent, and the winner ETag matches persistence. Injected failures after parent or child SQL leave the original schedule and RowVersion intact; an independent context confirms expected child counts and zero orphan WorkingPeriod/UnavailablePeriod records. |
| K-10 | `AppointmentDetailsTests.ConcurrentWritesReachSqlWithSameOriginalTokenAndOnlyOneCommits`, `StaleTokenFailsBeforeSameStatusOrTransitionValidation`; `AppointmentReschedulingTests` filtered cases | Competing status changes yield 1 HTTP 200 and 1 HTTP 412 with the winning persisted status and ETag. Stale reschedules, self-exclusion, overlap rejection, same/different appointment races, public booking competition, midnight, real SQL deadlock recovery and injected rollback/retry exhaustion pass. Rejected rows are checked for preservation by the applicable tests. |
| K-11 | `PublicAvailabilityEndpointTests.SqlAvailabilityHonorsTimezoneTransitionBoundaries`, `SqlAvailabilityHonorsSplitShiftsAndMidnightCoverage`, `ValidAvailabilityRequest_ReturnsAccurateUtcSlots` | Live endpoints backed by SQL match exact UTC bounds for New York's 2031 spring gap and later fall occurrence, Kathmandu's +05:45 offset, split shifts, a local-midnight crossing and persisted blockers. Each tested end is one elapsed hour after its start. Policies are recorded in [PUBLIC_AVAILABILITY.md](PUBLIC_AVAILABILITY.md). |

## Environment and sanitized execution log

Windows .NET 8 and SQL Server LocalDB `(localdb)\MSSQLLocalDB`; `WebApplicationFactory` uses migrated, GUID-named `BookFlow_Test_Auth_*` databases. No EF InMemory provider is used as SQL evidence. The shared fixture deletes its database; a read-only `master` query confirmed the five observed focused-run database names no longer existed. This check does not claim an inventory of databases belonging to other runs. `BookFlowDb` was not used.

The ticket's `tests/BookFlow.IntegrationTests` directory does not exist; the existing integration project was reused. Sanitized console results:

```text
dotnet test tests/BookFlow.Api.Tests/BookFlow.Api.Tests.csproj --filter Category=Concurrency --logger 'console;verbosity=normal' --verbosity minimal
Total: 36, passed: 36, failed: 0, skipped: 0

dotnet test tests/BookFlow.Api.Tests/BookFlow.Api.Tests.csproj --no-build --no-restore --filter Category=Concurrency --logger 'console;verbosity=minimal' --verbosity quiet
Total: 36, passed: 36, failed: 0, skipped: 0

dotnet test backend/BookFlow.sln --no-restore -m:1 --logger 'console;verbosity=minimal' --verbosity minimal
Infrastructure: 189 passed, 0 failed, 0 skipped
API:            536 passed, 0 failed, 0 skipped
```

The first sandboxed full-regression attempt was interrupted after infrastructure tests could not create the automatic LocalDB instance (SQL Network Interfaces error 50); the one completed full regression ran in the authorized Windows environment. No product defect was established and no production code was changed. This run verifies the local working tree, which also contains pre-existing unrelated changes. The tests use deterministic interception at SQL command boundaries, and the 1205 exhaustion injections are not represented as real server deadlocks.

Focused K-9 rerun: 3 passed, 0 failed, 0 skipped. No production code changed, so the prior 725-test backend regression was not repeated per T-54 instructions.
