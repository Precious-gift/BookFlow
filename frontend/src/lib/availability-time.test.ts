import { describe, expect, it } from 'vitest';
import { businessLocalToUtc, localMinute, periodStatus } from './availability-time';

describe('business timezone conversion', () => {
  it.each([
    ['Africa/Lagos', '2030-12-20T09:00', '2030-12-20T08:00:00.000Z'],
    ['Asia/Kathmandu', '2030-01-02T00:15', '2030-01-01T18:30:00.000Z'],
    ['America/New_York', '2030-07-01T22:00', '2030-07-02T02:00:00.000Z'],
    ['America/New_York', '2030-01-01T22:00', '2030-01-02T03:00:00.000Z'],
  ])('round trips %s %s through strict UTC', (zone, local, utc) => {
    expect(businessLocalToUtc(local, zone)).toBe(utc);
    expect(localMinute(utc, zone)).toBe(local);
  });
  it.each([
    ['2026-03-08T02:30', /does not exist/], ['2026-11-01T01:30', /occurs twice/],
    ['2026-02-30T12:00', /valid date/],
  ] as const)('rejects %s', (input, error) => expect(() => businessLocalToUtc(input, 'America/New_York')).toThrow(error));
  it('distinguishes a single tick at the status boundary', () => {
    const period = { startDateTime: '2030-01-01T00:00:00.0000001Z', endDateTime: '2030-01-01T00:00:00.0000002Z' };
    expect(periodStatus(period, '2030-01-01T00:00:00Z')).toBe('Upcoming');
    expect(periodStatus(period, period.startDateTime)).toBe('Ongoing');
    expect(periodStatus(period, period.endDateTime)).toBe('Completed');
  });
});
