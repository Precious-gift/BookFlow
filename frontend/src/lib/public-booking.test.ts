import { describe, expect, it } from 'vitest';
import { availabilityQuery, businessToday, durationLabel, labelSlots, monthRange, shiftMonth } from './public-booking';

describe('business calendar and UTC presentation', () => {
  it('uses the civil day at the business, including the opposite side of UTC midnight', () => {
    const instant = new Date('2028-03-01T00:30Z');
    expect(businessToday('America/New_York', instant)).toBe('2028-02-29');
    expect(businessToday('Asia/Kathmandu', instant)).toBe('2028-03-01');
    expect(businessToday('Invalid/Timezone', instant)).toBeNull();
    expect(businessToday('', instant)).toBeNull();
  });
  it('requests only the visible month and excludes elapsed dates and overflow tiles', () => {
    expect(monthRange('2027-12', '2027-12-31')).toEqual({ startDate: '2027-12-31', endDate: '2027-12-31' });
    expect(shiftMonth('2027-12', 1)).toBe('2028-01');
    expect(shiftMonth('2028-01', -1)).toBe('2027-12');
    for (let m = 1; m <= 12; m++) {
      const month = '2028-' + String(m).padStart(2, '0');
      const { startDate, endDate } = monthRange(month, '2027-12-31');
      expect(startDate).toBe(month + '-01');
      expect(endDate.slice(0, 7)).toBe(month);
      expect(Number(endDate.slice(-2))).toBeLessThanOrEqual(31);
    }
    expect(monthRange('2028-02', '2028-01-20').endDate).toBe('2028-02-29');
  });
  it('isolates queries by slug, service and both bounds', () => {
    const key = (slug: string, id: string, first: string, last: string) => availabilityQuery(slug, id, first, last).queryKey;
    const variants = [key('a','x','1','2'), key('b','x','1','2'), key('a','y','1','2'), key('a','x','0','2'), key('a','x','1','3')];
    expect(new Set(variants.map(x => JSON.stringify(x))).size).toBe(5);
  });
  it('formats authoritative overnight, spring-forward and fractional offset bounds', () => {
    const slot = { startTimeUtc: '2027-03-14T06:30:00Z', endTimeUtc: '2027-03-14T07:30:00Z' };
    expect(labelSlots([slot], 'America/New_York')[0]).toMatchObject({ start: '01:30 AM GMT-5', end: '03:30 AM GMT-4' });
    expect(labelSlots([slot], 'Asia/Kathmandu')[0]).toMatchObject({ start: '12:15 PM', end: '01:15 PM' });
    expect(labelSlots([{ ...slot, startTimeUtc: '2027-03-13T23:30:00Z' }], 'UTC')[0].end).toContain('next day');
  });
  it('formats duration consistently', () => {
    expect([30, 60, 90, 120].map(durationLabel)).toEqual(['30 min', '1 hour', '1 hour 30 min', '2 hours']);
  });
});
