import { z } from 'zod';
import type { AvailabilityUpdate, UnavailablePeriod } from '../availability';
import { periodStatus, utcKey } from '../availability-time';

const time = z.string().regex(/^(?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?$/, 'Enter a valid local time.');
const utc = z.iso.datetime({ offset: false }).refine(v => /^\d{4}-.{5}T\d\d:\d\d:\d\d(?:\.\d{1,7})?Z$/.test(v), 'Enter a UTC timestamp.');
const working = z.object({
  id: z.string().optional(), dayOfWeek: z.number().int().min(0).max(6),
  startTime: time, endTime: time, endsAtMidnight: z.boolean(),
});
const unavailable = z.object({
  id: z.string().optional(), startDateTime: utc, endDateTime: utc,
  reason: z.string().trim().max(500, 'Keep the reason to 500 characters or fewer.').nullable(),
});
export type ScheduleErrors = Record<string, string>;

export function rowErrors(errors: ScheduleErrors, path: string) {
  return Object.entries(errors).filter(([key]) => key === path || key.startsWith(path + '.')).map(([, value]) => value);
}

type Interval = { start: string; end: string; path: string };

function checkOverlap(intervals: Interval[], errors: ScheduleErrors) {
  let furthest: Interval | undefined;
  for (const next of intervals.sort((a, b) => a.start.localeCompare(b.start))) {
    if (furthest && next.start < furthest.end) errors[next.path] = 'This period overlaps another period.';
    if (!furthest || next.end > furthest.end) furthest = next;
  }
}

function checkShape(schema: z.ZodType, row: unknown, path: string, errors: ScheduleErrors) {
  const result = schema.safeParse(row);
  for (const issue of result.error?.issues ?? []) errors[[path, ...issue.path].join('.')] = issue.message;
  return result.success;
}

export function validateBlocks(rows: UnavailablePeriod[], originals: UnavailablePeriod[], now: string) {
  const errors: ScheduleErrors = {};
  const intervals: Interval[] = [];
  const ids = new Set<string>();
  const protectedRows = new Map(originals.filter(p => periodStatus(p, now) !== 'Upcoming').map(p => [p.id, p]));
  rows.forEach((row, index) => {
    const path = `unavailablePeriods[${index}]`;
    if (row.id && ids.has(row.id)) errors[path + '.id'] = 'This period ID appears twice.';
    if (row.id) ids.add(row.id);
    if (!checkShape(unavailable, row, path, errors)) return;
    const start = utcKey(row.startDateTime), end = utcKey(row.endDateTime);
    const original = protectedRows.get(row.id);
    if (original) {
      if (row.startDateTime !== original.startDateTime || row.endDateTime !== original.endDateTime || row.reason !== original.reason)
        errors[path] = 'This period has already started. Review or discard your changes.';
    } else if (start <= utcKey(now)) errors[path + '.startDateTime'] = 'Choose a start in the future.';
    if (end <= start) errors[path + '.endDateTime'] = 'End must be later than start.';
    else intervals.push({ start, end, path });
  });
  for (const id of protectedRows.keys()) {
    if (id && !ids.has(id)) errors.unavailablePeriods = 'A removed period has already started. Discard your changes to restore it.';
  }
  checkOverlap(intervals, errors);
  return errors;
}

export function validateAvailability(data: AvailabilityUpdate, original: AvailabilityUpdate, now: string) {
  const errors = validateBlocks(data.unavailablePeriods, original.unavailablePeriods, now);
  const days = new Map<number, Interval[]>();
  data.workingPeriods.forEach((row, index) => {
    const path = `workingPeriods[${index}]`;
    if (!checkShape(working, row, path, errors)) return;
    const start = row.startTime.padEnd(9, '.').padEnd(16, '0');
    const end = row.endTime.padEnd(9, '.').padEnd(16, '0');
    if (row.endsAtMidnight && end !== '00:00:00.0000000') errors[path + '.endTime'] = 'End of day must be midnight.';
    const effectiveEnd = row.endsAtMidnight ? '24:00:00' : end;
    if (start >= effectiveEnd) errors[path + '.endTime'] = 'End must follow start. Split overnight hours across two days.';
    else {
      const intervals = days.get(row.dayOfWeek) ?? [];
      intervals.push({ start, end: effectiveEnd, path });
      days.set(row.dayOfWeek, intervals);
    }
  });
  for (const intervals of days.values()) checkOverlap(intervals, errors);
  return errors;
}
