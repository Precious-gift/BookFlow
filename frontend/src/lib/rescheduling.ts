import { apiClient, apiClientWithHeaders } from './api-client';
import { bootstrapCsrf } from './csrf';
import { AppointmentCsrfError, decodeDetails, type AppointmentDetails, type VersionedAppointment } from './appointments';
import type { Availability } from './public-booking';

export const rescheduleAvailabilityKey = (tenant: string, id?: string) => ['reschedule-availability', tenant, ...(id ? [id] : [])] as const;
export function fetchRescheduleAvailability(id: string, startDate: string, endDate: string, signal?: AbortSignal) {
  return apiClient<Availability>(`/api/v1/appointments/${encodeURIComponent(id)}/reschedule-availability`, {
    params: { startDate, endDate }, signal, cache: 'no-store',
  });
}
export async function rescheduleAppointment(id: string, startTimeUtc: string, etag: string): Promise<VersionedAppointment> {
  if (!await bootstrapCsrf()) throw new AppointmentCsrfError('Unable to prepare a secure update. Please try again.');
  const result = await apiClientWithHeaders<AppointmentDetails>(`/api/v1/appointments/${encodeURIComponent(id)}/reschedule`, {
    method: 'PUT', body: { startTimeUtc }, headers: { 'If-Match': etag },
    parseJson: decodeDetails,
  });
  if (result.data.id !== id) throw new Error('Unexpected appointment response. Please refresh.');
  return { data: result.data, etag: result.headers.get('ETag') };
}
