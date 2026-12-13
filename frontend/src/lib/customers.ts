import { apiClient } from '@/lib/api-client';
import { bootstrapCsrf } from '@/lib/csrf';
import { decodeAppointmentPage } from '@/lib/appointments';
import type { AppointmentStatus } from '@/components/ui/status-badge';

export interface Customer { id: string; name: string; normalizedPhone: string; isPhoneValid: boolean; email: string | null }
export interface CustomerPage { items: Customer[]; totalCount: number; page: number; pageSize: number }
export interface CustomerDossier extends Customer {
  notes: string | null;
  appointmentHistory: { id: string; startTimeUtc: string; status: AppointmentStatus; serviceNameSnapshot: string; servicePriceSnapshot: number | string }[];
}
export interface CustomerReplacement { name: string; phone: string; phoneRegion?: string; email: string | null; notes: string | null }
export type ContactChanges = Partial<Pick<CustomerReplacement, 'name' | 'phone' | 'email' | 'phoneRegion'>>;
export const customerDetailsKey = (tenant: string, id: string) => ['customer-details', tenant, id] as const;
const decodeDossier = (text: string) => decodeAppointmentPage(text) as unknown as CustomerDossier;
export class CustomerCsrfError extends Error {}
export function fetchCustomer(id: string, signal: AbortSignal) {
  return apiClient<CustomerDossier>(`/api/v1/customers/${encodeURIComponent(id)}`, { signal, cache: 'no-store', parseJson: decodeDossier });
}
// Always use the latest server dossier; never mix the other editor's draft into a replacement.
export function customerReplacement(latest: CustomerDossier, changes: { notes: string | null } | ContactChanges): CustomerReplacement {
  const payload: CustomerReplacement = { name: latest.name, phone: latest.normalizedPhone, email: latest.email, notes: latest.notes, ...changes };
  // A region can reinterpret a stored fallback identity. Unchanged phone MUST omit it.
  if (payload.phone === latest.normalizedPhone) delete payload.phoneRegion;
  return payload;
}
export async function updateCustomer(id: string, body: CustomerReplacement) {
  if (!await bootstrapCsrf()) throw new CustomerCsrfError('Unable to prepare a secure update. Please try again.');
  return apiClient<CustomerDossier>(`/api/v1/customers/${encodeURIComponent(id)}`, { method: 'PUT', body, parseJson: decodeDossier });
}
export const customerDirectoryKey = (tenant: string, search: string, page: number, pageSize: number) =>
  ['/api/v1/customers', tenant, search, page, pageSize] as const;

export function fetchCustomers(search: string, page: number, pageSize: number, signal: AbortSignal) {
  const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
  if (search) params.set('search', search);
  return apiClient<CustomerPage>(`/api/v1/customers?${params}`, { signal, cache: 'no-store' });
}

export function formatCustomerPhone(customer: Customer) {
  const phone = customer.normalizedPhone;
  if (!customer.isPhoneValid) return phone;
  if (/^\+1\d{10}$/.test(phone)) return phone.replace(/^(\+1)(\d{3})(\d{3})(\d{4})$/, '$1 ($2) $3-$4');
  // Group for readability without inferring a country or changing the stored value.
  return /^\+\d+$/.test(phone) ? '+' + phone.slice(1).replace(/\B(?=(\d{3})+(?!\d))/g, ' ') : phone;
}
