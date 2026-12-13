import { apiClient, apiClientWithHeaders } from '@/lib/api-client';
import type { AppointmentStatus } from '@/components/ui/status-badge';
import { bootstrapCsrf } from '@/lib/csrf';

export interface Appointment {
  id: string; status: AppointmentStatus; startTimeUtc: string; endTimeUtc: string;
  serviceNameSnapshot: string; servicePriceSnapshot: number | string;
  customer: { name: string; normalizedPhone: string };
}
export interface AppointmentPage { items: Appointment[]; totalCount: number; page: number; pageSize: number }
export interface Filters { startDate: string; endDate: string; statuses: AppointmentStatus[] }

export interface AppointmentDetails extends Appointment {
  referenceCode: string;
  serviceDurationSnapshot: number;
  customer: Appointment['customer'] & { id: string; isPhoneValid: boolean; email: string | null };
}
export interface VersionedAppointment { data: AppointmentDetails; etag: string | null }
export class AppointmentCsrfError extends Error {}
export const appointmentDetailsKey = (tenant: string, id: string) => ['appointment-details', tenant, id] as const;
export const isAppointmentEtag = (etag: string | null): etag is string => !!etag && /^"0x[0-9A-F]{16}"$/.test(etag);
// The same decimal field appears in both directory and individual representations.
export const decodeDetails = (text: string) => decodeAppointmentPage(text) as unknown as AppointmentDetails;
export async function fetchAppointmentDetails(id: string, signal: AbortSignal): Promise<VersionedAppointment> {
  const result = await apiClientWithHeaders<AppointmentDetails>(`/api/v1/appointments/${encodeURIComponent(id)}`, { signal, cache: 'no-store', parseJson: decodeDetails });
  if (result.data.id !== id) throw new Error('Unexpected appointment response. Please refresh.');
  return { data: result.data, etag: result.headers.get('ETag') };
}
export async function updateAppointmentStatus(id: string, status: AppointmentStatus, etag: string): Promise<VersionedAppointment> {
  // Antiforgery tokens are bound to the current authenticated identity.
  if (!await bootstrapCsrf()) throw new AppointmentCsrfError('Unable to prepare a secure update. Please try again.');
  const result = await apiClientWithHeaders<AppointmentDetails>(`/api/v1/appointments/${encodeURIComponent(id)}/status`, {
    method: 'PUT', body: { status }, headers: { 'If-Match': etag }, parseJson: decodeDetails,
  });
  if (result.data.id !== id) throw new Error('Unexpected appointment response. Please refresh.');
  return { data: result.data, etag: result.headers.get('ETag') };
}

export function localDate(instant: Date | string, timeZone: string): string {
  const parts = new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).formatToParts(new Date(instant));
  const get = (key: string) => parts.find(p => p.type === key)?.value;
  return `${get('year')}-${get('month')}-${get('day')}`;
}
export function currentMonth(timeZone: string, now = new Date()): [string, string] {
  const date = localDate(now, timeZone);
  const [year, month] = date.split('-').map(Number);
  const last = new Date(Date.UTC(year, month, 0)).getUTCDate();
  return [`${date.slice(0, 7)}-01`, `${date.slice(0, 7)}-${last}`];
}
export function validRange(start: string, end: string): boolean {
  const parse = (value: string) => {
    if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return NaN;
    const date = new Date(`${value}T00:00:00Z`);
    return Number.isFinite(date.valueOf()) && date.toISOString().slice(0, 10) === value ? date.valueOf() : NaN;
  };
  const days = (parse(end) - parse(start)) / 86400000;
  return days >= 0 && days < 366;
}
export function appointmentUrl(filters: Filters, page: number, pageSize: number) {
  const params = new URLSearchParams({ startDate: filters.startDate, endDate: filters.endDate, page: String(page), pageSize: String(pageSize) });
  filters.statuses.forEach(status => params.append('status', status));
  return `/api/v1/appointments?${params}`;
}
export function fetchAppointmentPage(filters: Filters, page: number, pageSize: number, signal: AbortSignal) {
  return apiClient<AppointmentPage>(appointmentUrl(filters, page, pageSize), { signal, parseJson: decodeAppointmentPage });
}
// Preserve decimal(18,2) digits before JSON.parse converts numeric literals to doubles.
export function decodeAppointmentPage(text: string): AppointmentPage {
  const tokens = /"servicePriceSnapshot"(\s*:\s*)(\d+(?:\.\d+)?)|"(?:\\.|[^"\\])*"/g;
  return JSON.parse(text.replace(tokens, (token, separator, amount) => amount === undefined ? token : '"servicePriceSnapshot"' + separator + '"' + amount + '"'));
}
export async function fetchCalendar(filters: Filters, signal: AbortSignal): Promise<AppointmentPage> {
  const first = await fetchAppointmentPage(filters, 1, 100, signal);
  const items = [...first.items];
  for (let page = 2; items.length < first.totalCount; page++) {
    const next = await fetchAppointmentPage(filters, page, 100, signal);
    if (next.totalCount !== first.totalCount || !next.items.length || next.page !== page || items.length + next.items.length > first.totalCount) throw new Error('The schedule changed while loading. Please retry.');
    items.push(...next.items);
  }
  if (items.length !== first.totalCount || new Set(items.map(item => item.id)).size !== items.length) throw new Error('The schedule changed while loading. Please retry.');
  return { ...first, items };
}
