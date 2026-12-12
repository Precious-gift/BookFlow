# Public availability (T-28)

## Calculation decisions

API contract §2.3 defines inclusive business-local dates, at most 31 dates, one day entry per date, UTC slot bounds, omission of nonexistent local starts and the post-transition occurrence of an ambiguous start. FR-11 and T-28 require the persisted duration and schedule, and business-wide appointment conflicts.

The following rules were approved for T-28 on 2026-12-09.

- Each configured shift offers starts at its local start and every 15 local minutes thereafter. Retain the shift's sub-minute precision. Each adjacent shift has its own anchor.
- A block removes every overlapping candidate. It does not start a new grid. For 09:00–12:00, a 60-minute service and a 09:30–10:15 block, the available starts are 10:15, 10:30, 10:45 and 11:00.
- Touching working periods provide continuous coverage, including across midnight and the last requested date. A real gap, even one tick, breaks coverage. Group an appointment by the business-local date of its start.
- Duration is elapsed time. Add the persisted service duration to the UTC start, including across clock changes.
- Capture the current instant once. Today is its calendar date in the business timezone. A start exactly at that instant is eligible. Earlier starts are omitted.

## HTTP contract

`GET /api/v1/public/b/{slug}/services/{serviceId}/availability` accepts a service GUID and two required query parameters, `startDate` and `endDate`. Both use invariant `yyyy-MM-dd`. Authentication and CSRF tokens are unnecessary. The controller inherits the public no-store policy.

| Condition, in evaluation order | Result |
| --- | --- |
| Unknown, malformed or inactive business slug | 404 Problem Details |
| Missing service or service owned by another business | 404 Problem Details |
| Service belonging to this business is inactive | 400 Validation Problem Details, field `serviceId` |
| Date missing, malformed, impossible, past, reversed, or range exceeds 31 inclusive dates | 400 Validation Problem Details, field `startDate` or `endDate` |
| Valid date range | 200, including when every day is empty |

The resource-first precedence for a GUID route preserves the section 2 inactive-business boundary even for a malformed date. A non-GUID path does not match the route. The inclusive count is `end.DayNumber - start.DayNumber + 1`. Local dates do not depend on the requester or server timezone. The response contains only the stored IANA identifier, ascending calendar dates, and each date's distinct slots ordered by UTC start.

## Worked example

For a 60-minute service in Africa/Lagos, on Sunday 2030-06-16, the business opens 09:00–12:00 and 13:00–15:00. All times in this table are local.

| Calendar entry | Interval | Effect on the 15-minute grid |
| --- | --- | --- |
| Unavailable | 09:30–10:15 | First eligible morning start becomes 10:15 |
| Pending appointment | 11:15–12:00 | The 10:15 start can end exactly at 11:15 |
| Confirmed appointment for another service | 13:00–13:30 | Afternoon starts can resume at 13:30 |
| Completed appointment for another service | 14:30–15:00 | Last eligible afternoon start is 13:30 |
| Cancelled appointment | 13:30–14:30 | The 13:30 start remains available |

Example request (illustrative identifiers):

```http
GET /api/v1/public/b/lagos-studio/services/3fa85f64-5717-4562-b3fc-2c963f66afa6/availability?startDate=2030-06-16&endDate=2030-06-17
```

The expected and SQL Server HTTP integration responses agree on both intervals. Monday is closed.

```json
{
  "timeZoneId": "Africa/Lagos",
  "days": [
    {
      "date": "2030-06-16",
      "slots": [
        { "startTimeUtc": "2030-06-16T09:15:00Z", "endTimeUtc": "2030-06-16T10:15:00Z" },
        { "startTimeUtc": "2030-06-16T12:30:00Z", "endTimeUtc": "2030-06-16T13:30:00Z" }
      ]
    },
    { "date": "2030-06-17", "slots": [] }
  ]
}
```

## Data access and consistency

The anonymous controller delegates to `IAvailabilityCalculationService`. The Infrastructure implementation captures one `TimeProvider` instant and uses the T-27 active slug lookup. The next query resolves the service by both business ID and service ID. Only after establishing ownership does it examine activation and the authoritative duration. The Application calculator needs no DbContext, HTTP context or system clock.

Five asynchronous projections read the active business, service, weekly shifts, intersecting unavailable periods and intersecting appointments. They run in a read-only SQL Server `Serializable` transaction. Reading the parent first cooperates with the T-24 parent-write protocol. Serializable isolation also covers service changes and insertions into the queried appointment range. SQL Server may take broader locks depending on indexes and its execution plan. The service commits before calculating candidates and propagates request cancellation.

Both blocker queries filter by business and use `start < horizonEnd && end > horizonStart`. The horizon allows the full range of .NET timezone offsets and one service duration beyond the final local date. This includes long-running blockers starting before the range and short after-midnight blockers affecting last-day starts. Appointments use stored UTC start and end, irrespective of current service duration or historical snapshot. Pending, Confirmed and Completed occupy time across all services in the business. Cancelled appointments are excluded. The projections omit customer details, reasons, identifiers of blocking records, and concurrency tokens.

## Calculation and timezone handling

Weekly shifts use Sunday = 0 through Saturday = 6. A flagged midnight end uses `GetEffectiveEndTicks()`. Midnight-to-midnight with the flag covers the entire local day. The engine intersects each local shift with each applicable constant-offset UTC interval. Spring-forward gaps therefore have no UTC mapping. On a fall-back, both occurrences can supply actual working coverage, and only the later occurrence can supply an ambiguous start. A repeated partial hour can map to disjoint intervals.

The engine uses the installed `TimeZoneInfo` rules. It probes the bounded UTC horizon at six-hour intervals and locates each offset change by binary search down to one tick. This relies on successive IANA transitions being separated by more than six hours and handles fractional offsets and non-hour changes. An unresolvable persisted timezone follows the API's generic 500 handling.

Working coverage and blockers are sorted and merged separately. Every interval is half-open. A scan of the ordered UTC starts checks complete containment in working coverage and excludes overlaps, including one-tick overlaps. Touching blocker boundaries are valid. Each end is exactly the configured duration after its start. The read neither stores slots nor changes the schedule rowversion.

Availability is advisory. A returned slot is not a reservation. Appointment creation must revalidate persisted availability and enforce concurrency-safe booking.

## Verification fixtures

The deterministic calculation tests use the actual runtime timezone database. In the table, ranges of starts include both listed endpoints in 15-minute steps. Each end equals its start plus the listed duration.

| Local shift and timezone | Duration | Expected starts in UTC |
| --- | --- | --- |
| New York, 2027-03-14, 00:00–05:00 | 60 min | 05:00–08:00Z |
| New York, 2027-11-07, 00:00–04:00 | 60 min | 04:00–04:45Z and 06:00–08:00Z |
| New York, 2027-03-14, 01:30–03:30 | 60 min | 06:30Z only, ending 07:30Z |
| New York, full day on 2027-03-14 / 2027-11-07 | 60 min | 89 / 93 eligible starts, with the earlier repeated starts omitted in November |
| New York, 2027-03-14, 02:35–04:20 / 00:45–02:25 | 30 min | 07:05–07:50Z / 05:45–06:30Z |
| New York, 2027-11-07, 01:15–01:45 / 00:45–01:15 | 30 / 45 min | 06:15Z only / empty |
| Lord Howe, 2027-10-03, 01:30–03:30 | 30 min | 15:00–16:00Z on October 2 |
| Kathmandu, 2027-10-03, 09:00–10:00 | 60 min | 03:15Z only, ending 04:15Z |

Other calculator tests cover adjacency across a month and year boundary, current-instant equality, sub-minute precision and 32 seeded schedules checked against an independent overlap oracle. HTTP tests exercise the production controller, serializer, EF provider and SQL Server LocalDB with disposable databases. They inspect JSON field allowlists, error media types, resource precedence, date boundaries, persisted blockers and unchanged parent rowversion. The authenticated reader regression checks actual Owner and Admin cookies, including an Owner whose own business is inactive.

### Acceptance tests

| Requirement | Passing test |
| --- | --- |
| Unknown slug | `UnknownBusinessSlug_Returns404` |
| Deactivated business | `DeactivatedBusiness_Returns404ForAvailability` |
| Unknown service | `UnknownServiceId_Returns404` |
| Other-business service, active or inactive | `ServiceBelongingToAnotherBusiness_Returns404` |
| Owned inactive service | `InactiveServiceBelongingToRequestedBusiness_Returns400` |
| Exact serialized response, privacy and all four appointment statuses | `ValidAvailabilityRequest_ReturnsAccurateUtcSlots` |
| Range errors, valid bounds and empty days | `InvalidDateRangeReturnsFieldError`, `ValidCalendarRangesIncludeEveryEmptyDate`, `NoBookableTimeReturnsEmptySlots` |
| Fixed local today and cutoff | `TodayUsesBusinessZoneAndCurrentInstant` |
| Read overlapping a T-24 schedule replacement | `ConcurrentScheduleReplacementReturnsOneCommittedSchedule` |
| Real IANA gap, fold and elapsed duration | `SpringForward_OmitsNonexistentLocalSlotStarts`, `FallBack_HandlesRepeatedLocalTimesAccordingToApprovedPolicy`, `SlotCrossingDstTransition_PreservesApprovedServiceDuration` |
| Full days and partial gap/fold coverage | `FullLocalDayUsesActualDstCoverage`, `BoundaryInsideSpringGapPreservesValidCoverageAndGrid`, `RepeatedHourPartialShiftDoesNotBridgeUncoveredTime` |
| Fractional offset and non-hour change | `Kathmandu_FractionalOffsetExactFit`, `LordHowe_HalfHourGapKeepsElapsedBounds` |

### Change inventory

| Area | Added | Extended |
| --- | --- | --- |
| API | | `PublicBookingController.cs`, `Program.cs` |
| Application | `IAvailabilityCalculationService.cs`, `AvailabilityDateRange.cs`, `AvailabilityUtcInterval.cs`, `PublicAvailabilityResponse.cs`, `AvailabilityCalculator.cs` | |
| Infrastructure | `AvailabilityCalculationService.cs`, `PublicBusinessQuery.cs` | `PublicBookingService.cs` |
| Tests | `AvailabilityCalculatorTests.cs`, `PublicAvailabilityEndpointTests.cs` | `PublicBookingEndpointTests.cs` |
| Documentation | `docs/development/PUBLIC_AVAILABILITY.md` | Phase 5 of `DEMONSTRABLE_IMPLEMENTATION_PHASES_v1.0.md` |

### Execution results, 2026-12-10

| Verification | Result |
| --- | --- |
| Pre-T-28 backend baseline at `main@413f7266` with existing working-tree changes | 163 Infrastructure and 243 API tests passed (406 total) |
| Focused pure calculator, interval and timezone tests | 14 passed on Windows and the same 14 passed in the official Linux .NET 8 SDK container |
| Focused public HTTP integration tests on Windows SQL Server LocalDB | 22 T-28 tests and 7 T-27 tests passed (29 total) |
| Full backend regression, Release | 177 Infrastructure and 265 API tests passed (442 total), zero failures or skips |
| Solution build | Release, zero warnings and zero errors, .NET SDK 9.0.320 targeting net8.0 with EF Core 8.0.11 |
| Frontend baseline | 183 tests passed across 20 files |
| Direct Kestrel | The disposable Lagos fixture returned the worked JSON above. Profile and catalog succeeded. Unknown, deactivated, mismatched, inactive-service and reversed-date cases returned their expected status codes. |
| Same-origin Next.js | An isolated copy of the existing frontend with its actual rewrite forwarded the request to the live Kestrel fixture. The JSON matched byte for byte. |

The SQL Server concurrency test interleaved a public read and an actual T-24 replacement. The first response contained the original morning slot and the next read contained the replacement afternoon slot. No mocked controller, database or timezone supplied these results. The HTTP integration fixture controls the clock.

T-03 furnished the persisted appointment bounds and composite tenant keys. T-20 furnished authoritative service duration and activation. T-22 through T-24 furnished local shifts, UTC blocks and the transactional owner schedule. T-27 supplied the public slug and anonymous controller conventions. The ticket manifest, implementation phases, MVTS FR-11/FR-14 and API §2.3 were available locally. The live Trello comments were inaccessible during this run.

The smoke fixture required SQLCMD quoted identifiers for the existing filtered indexes and full SQL datetime literals. Both setup issues were corrected before the successful run. The smoke database and its processes were removed. Existing migrations were exercised only by disposable test fixtures. T-28 adds no schema change or frontend feature.
