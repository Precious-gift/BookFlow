import { apiClientWithHeaders } from './api-client';
import { bootstrapCsrf } from './csrf';

export interface WorkingPeriod {
  id?: string;
  dayOfWeek: number;
  startTime: string;
  endTime: string;
  endsAtMidnight: boolean;
}

export interface UnavailablePeriod {
  id?: string;
  startDateTime: string;
  endDateTime: string;
  reason: string | null;
}

export interface AvailabilityUpdate {
  workingPeriods: WorkingPeriod[];
  unavailablePeriods: UnavailablePeriod[];
}

export interface AvailabilityResponse {
  workingPeriods: Required<WorkingPeriod>[];
  unavailablePeriods: Required<UnavailablePeriod>[];
}

export interface AvailabilitySnapshot {
  data: AvailabilityResponse;
  etag: string;
}

const path = '/api/v1/availability';
export const availabilityKey = (ownerId: string) => [path, ownerId] as const;

async function snapshot(request: ReturnType<typeof apiClientWithHeaders<AvailabilityResponse>>): Promise<AvailabilitySnapshot> {
  const { data, headers } = await request;
  const etag = headers.get('etag');
  if (!etag || !/^"0x[0-9A-F]{16}"$/.test(etag)) {
    throw new Error('The server did not supply a valid schedule version. Reload the latest schedule.');
  }
  if (!Array.isArray(data?.workingPeriods) || !Array.isArray(data?.unavailablePeriods)) {
    throw new Error('The server returned an incomplete schedule. Reload the latest schedule.');
  }
  return { data, etag };
}

export function fetchAvailability(signal?: AbortSignal) {
  return snapshot(apiClientWithHeaders<AvailabilityResponse>(path, { signal, cache: 'no-store' }));
}

export class AvailabilityCsrfError extends Error {}

export async function saveAvailability(body: AvailabilityUpdate, etag: string) {
  // A client-side login can leave the anonymous bootstrap cookie in place.
  // Bind the existing antiforgery token to the current session before writing.
  if (!(await bootstrapCsrf())) {
    throw new AvailabilityCsrfError('Could not prepare a secure save. Your changes are still here. Try again.');
  }
  return snapshot(apiClientWithHeaders<AvailabilityResponse>(path, { method: 'PUT', body, headers: { 'If-Match': etag } }));
}
