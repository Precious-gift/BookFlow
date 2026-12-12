import { describe, expect, it } from 'vitest';
import { validateAvailability, validateBlocks } from './availability';

const now = '2030-01-01T00:00:00Z';
const empty = { workingPeriods: [], unavailablePeriods: [] };
const shift = (startTime: string, endTime: string, endsAtMidnight = false, dayOfWeek = 1) => ({ dayOfWeek, startTime, endTime, endsAtMidnight });
const check = (...workingPeriods: ReturnType<typeof shift>[]) => validateAvailability({ ...empty, workingPeriods }, empty, now);
const block = (a: string, b: string) => ({ startDateTime: '2031-01-' + a + 'Z', endDateTime: '2031-01-' + b + 'Z', reason: null });
const future = block('01T00:00:00', '03T00:00:00');

describe('weekly working periods', () => {
  it.each([
    shift('', '12:00:00'), shift('09:00:00', '24:00:00'), shift('09:00:00', '09:00:00'),
    shift('22:00:00', '02:00:00'), shift('09:00:00', '00:00:00.0000001', true),
    shift('09:00:00', '17:00:00', false, 7),
  ])('rejects invalid period %#', row => expect(Object.keys(check(row))).not.toHaveLength(0));
  it('finds nested, unsorted, and duplicate overlaps without sorting the draft', () => {
    const rows = [shift('13:00:00', '14:00:00'), shift('09:00:00', '17:00:00'), shift('13:00:00', '14:00:00')];
    expect(Object.keys(check(...rows))).toHaveLength(2);
    expect(rows[0].startTime).toBe('13:00:00');
  });
  it('accepts adjacent ticks, midnight endings and full days on separate weekdays', () => {
    expect(check(shift('00:00:00', '12:00:00.0000001'), shift('12:00:00.0000001', '00:00:00', true), shift('00:00:00', '00:00:00', true, 0))).toEqual({});
  });
});
describe('blocked period validation', () => {
  it('accepts adjacent multi-day periods', () => expect(validateBlocks([future, block('03T00:00:00', '04T00:00:00')], [], now)).toEqual({}));
  it.each([
    [{ ...future, endDateTime: future.startDateTime }], [{ ...future, reason: 'a'.repeat(501) }],
    [{ ...future, startDateTime: now }], [{ ...future, endDateTime: '2031-01-03T00:00:00+01:00' }],
    [future, future], [{ ...future, id: 'a' }, { ...block('03T00:00:00', '04T00:00:00'), id: 'a' }],
  ])('rejects invalid proposed collection %#', (...rows) => expect(Object.keys(validateBlocks(rows, [], now)).length).toBeGreaterThan(0));
  it('protects edits and removals when a period crosses its start boundary', () => {
    const row = { ...future, id: 'period' };
    expect(validateBlocks([row], [row], row.startDateTime)).toEqual({});
    expect(validateBlocks([], [row], row.startDateTime)).toHaveProperty('unavailablePeriods');
    expect(Object.values(validateBlocks([{ ...row, reason: 'edited' }], [row], row.startDateTime))[0]).toMatch(/already started/);
  });
});
