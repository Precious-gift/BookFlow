import { queryOptions } from '@tanstack/react-query';
import { api, ApiClientError } from './api-client';
import type { BusinessProfile } from './business-profile';
import { localMinute } from './availability-time';

export type PublicProfile = Pick<BusinessProfile, 'name' | 'slug' | 'currencyCode' | 'currencySymbol' | 'logoUrl' | 'bio' | 'timeZoneId'>;
export type PublicService = { id: string; name: string; durationMinutes: number; price: number | string };
export type BookingReceipt = { referenceCode: string; status: string; startTimeUtc: string; endTimeUtc: string; serviceNameSnapshot: string; servicePriceSnapshot: number };
export type Slot = { startTimeUtc: string; endTimeUtc: string };
export type AvailabilityDay = { date: string; slots: Slot[] };
export type Availability = { timeZoneId: string; days: AvailabilityDay[] };

const base = (slug: string) => '/api/v1/public/b/' + encodeURIComponent(slug);
const readPolicy = {
  refetchOnWindowFocus: true,
  refetchOnMount: 'always' as const,
  retry: (count: number, error: Error) =>
    !(error instanceof ApiClientError && [400, 404].includes(error.status)) && count < 1,
};

export const profileQuery = (slug: string) => queryOptions({
  ...readPolicy, queryKey: ['public-booking', slug, 'profile'],
  queryFn: ({ signal }) => api.get<PublicProfile>(base(slug), { signal }),
});

// Capture the API's decimal(18,2) lexeme before JSON.parse converts it to a
// double. Consuming whole JSON strings also skips any quoted text inside names.
function decodeCatalog(text: string): PublicService[] {
  const tokens = /"price"(\s*:\s*)(\d+(?:\.\d+)?)|"(?:\\.|[^"\\])*"/g;
  const exact = text.replace(tokens, (token, separator, amount) =>
    amount === undefined ? token : '"price"' + separator + '"' + amount + '"');
  return JSON.parse(exact);
}

export const catalogQuery = (slug: string) => queryOptions({
  ...readPolicy, queryKey: ['public-booking', slug, 'services'],
  queryFn: ({ signal }) => api.get<PublicService[]>(base(slug) + '/services', {
    signal, parseJson: decodeCatalog,
  }),
});
export const availabilityQuery = (slug: string, id: string, startDate: string, endDate: string) => queryOptions({
  ...readPolicy, staleTime: 0, queryKey: ['public-booking', slug, 'availability', id, startDate, endDate],
  queryFn: ({ signal }) => api.get<Availability>(base(slug) + '/services/' + encodeURIComponent(id) + '/availability',
    { signal, params: { startDate, endDate }, cache: 'no-store' }),
});

export function businessToday(zone: string, now: Date) {
  try {
    return zone ? localMinute(now.toISOString(), zone).slice(0, 10) : null;
  } catch {
    return null;
  }
}

// UTC is only the coordinate system for Gregorian calendar arithmetic here.
export function civilDate(key: string) {
  return new Date(key + 'T00:00:00Z');
}
export function shiftMonth(month: string, offset: number) {
  const date = civilDate(month + '-01');
  date.setUTCMonth(date.getUTCMonth() + offset);
  return date.toISOString().slice(0, 7);
}
export function monthRange(month: string, today: string) {
  const first = month + '-01';
  const last = civilDate(first);
  last.setUTCMonth(last.getUTCMonth() + 1, 0);
  return { startDate: first < today ? today : first, endDate: last.toISOString().slice(0, 10) };
}
export function dateLabel(key: string) {
  return civilDate(key).toLocaleDateString('en-US', { dateStyle: 'full', timeZone: 'UTC' });
}
export function durationLabel(minutes: number) {
  const hours = Math.floor(minutes / 60);
  return [hours && (hours + (hours === 1 ? ' hour' : ' hours')), minutes % 60 && (minutes % 60 + ' min')].filter(Boolean).join(' ');
}
export const slotKey = (slot: Slot) => slot.startTimeUtc + '/' + slot.endTimeUtc;

export function labelSlots(slots: Slot[], zone: string) {
  const format = new Intl.DateTimeFormat('en-US', { timeZone: zone, hour: '2-digit', minute: '2-digit', hour12: true });
  const offset = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'shortOffset' });
  const clock = (utc: string) => format.format(Date.parse(utc));
  const zoneOffset = (utc: string) => offset.formatToParts(Date.parse(utc)).find(p => p.type === 'timeZoneName')?.value;
  const seen = new Set<string>();
  const repeated = new Set<string>();
  for (const slot of slots) {
    const label = clock(slot.startTimeUtc);
    if (seen.has(label)) repeated.add(label);
    seen.add(label);
  }
  return slots.map(slot => {
    const start = clock(slot.startTimeUtc);
    const end = clock(slot.endTimeUtc);
    const startOffset = zoneOffset(slot.startTimeUtc);
    const endOffset = zoneOffset(slot.endTimeUtc);
    const showOffset = repeated.has(start) || startOffset !== endOffset;
    const nextDay = localMinute(slot.startTimeUtc, zone).slice(0, 10) !== localMinute(slot.endTimeUtc, zone).slice(0, 10);
    const period = start.endsWith('AM') ? 'Morning' : 'Afternoon & evening';
    return { slot, period, start: start + (showOffset ? ' ' + startOffset : ''),
      end: end + (showOffset ? ' ' + endOffset : '') + (nextDay ? ' (next day)' : '') };
  });
}
