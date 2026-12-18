'use client';

import { useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { apiClientWithHeaders, ApiClientError } from '@/lib/api-client';
import { bootstrapCsrf } from '@/lib/csrf';
import { clearAuthenticatedClientState } from '@/lib/auth';
import { Modal } from '@/components/ui/modal';
import { useAdminIdentity } from './admin-session';

interface BusinessDetails { id: string; name: string; slug: string; isActive: boolean; timeZoneId: string; owner: { id: string; email: string } | null; metrics: { totalCustomers: number; totalAppointments: number } }
type Snapshot = { data: BusinessDetails; etag: string };
const strongTag = (tag: string | null): tag is string => !!tag && /^"[\x21\x23-\x7e\x80-\xff]*"$/.test(tag);
async function readSnapshot(id: string, options: Parameters<typeof apiClientWithHeaders>[1]): Promise<Snapshot> {
  const result = await apiClientWithHeaders<BusinessDetails>(`/api/v1/admin/businesses/${encodeURIComponent(id)}${options?.method === 'PUT' ? '/status' : ''}`, options);
  const etag = result.headers.get('ETag');
  if (result.data.id.toLowerCase() !== id.toLowerCase() || !strongTag(etag)) throw new Error('Invalid business response');
  return { data: result.data, etag };
}
const card = 'min-w-0 rounded-xl border border-border bg-surface p-5';
export function BusinessDetailsCard({ business }: { business: BusinessDetails }) {
  return <section className={card}><h2 className="text-lg font-semibold">Business profile</h2><dl className="mt-4 grid gap-4 sm:grid-cols-2">{[['Business ID', business.id], ['Name', business.name], ['Slug', business.slug], ['Time zone', business.timeZoneId]].map(([label, value]) => <div key={label} className="min-w-0"><dt className="text-sm text-text-secondary">{label}</dt><dd className="break-all font-medium">{value}</dd></div>)}</dl></section>;
}
export function OwnerInfoCard({ owner }: { owner: BusinessDetails['owner'] }) {
  return <section className={card}><h2 className="text-lg font-semibold">Owner information</h2>{owner ? <dl className="mt-4 grid gap-4"><div><dt className="text-sm text-text-secondary">Email</dt><dd className="break-all">{owner.email}</dd></div><div><dt className="text-sm text-text-secondary">Owner ID</dt><dd className="break-all">{owner.id}</dd></div></dl> : <p className="mt-4">Owner information is not available.</p>}</section>;
}
export function StatusToggleModal({ active, open, loading, error, onClose, onConfirm }: { active: boolean; open: boolean; loading: boolean; error: string | null; onClose: () => void; onConfirm: () => void }) {
  const action = active ? 'Deactivate' : 'Activate';
  return <Modal isOpen={open} onClose={onClose} title={`${action} business?`} confirmLabel={`${action} Business`} confirmVariant={active ? 'destructive' : 'primary'} loading={loading} error={error} onConfirm={onConfirm}>
    {active ? <p>Public booking pages and endpoints will return 404, and new public bookings will be unavailable. The owner can view historical records but cannot make changes. Existing appointments and customer records remain; appointments are not cancelled and notifications are not sent.</p> : <p>Public booking and owner changes will be available again, subject to the usual booking and account rules. Existing records are preserved.</p>}
  </Modal>;
}
export function AdminBusinessDetails({ id }: { id: string }) {
  const identity = useAdminIdentity(); const router = useRouter(); const cache = useQueryClient();
  const key = ['admin-business-details', identity.id, id] as const;
  const query = useQuery({ queryKey: key, queryFn: ({ signal }) => readSnapshot(id, { signal, cache: 'no-store' }), retry: false, staleTime: 0 });
  const [open, setOpen] = useState(false); const [saving, setSaving] = useState(false); const lock = useRef(false);
  const [conflict, setConflict] = useState(false); const [error, setError] = useState<string | null>(null); const [success, setSuccess] = useState(''); const [mutationDenied, setMutationDenied] = useState(false);
  const denied = mutationDenied || (query.error instanceof ApiClientError && [401, 403].includes(query.error.status));
  useEffect(() => { if (denied) void clearAuthenticatedClientState(cache).then(() => router.replace('/login?adminDenied=1')); }, [denied, cache, router]);
  async function confirm() {
    if (lock.current || !query.data || conflict) return;
    lock.current = true; setSaving(true); setError(null);
    try {
      if (!await bootstrapCsrf()) throw new Error('CSRF unavailable');
      const result = await readSnapshot(id, { method: 'PUT', body: { isActive: !query.data.data.isActive }, headers: { 'If-Match': query.data.etag } });
      cache.setQueryData(key, result); setOpen(false); setSuccess(`Business ${result.data.isActive ? 'activated' : 'deactivated'} successfully.`);
      await Promise.all([cache.invalidateQueries({ queryKey: ['/api/v1/admin/businesses', identity.id] }), cache.invalidateQueries({ queryKey: ['/api/v1/admin/metrics', identity.id] })]);
    } catch (e) {
      if (e instanceof ApiClientError && [401, 403].includes(e.status)) setMutationDenied(true);
      else if (e instanceof ApiClientError && e.status === 412) { setOpen(false); setConflict(true); setSuccess(''); }
      else setError('Unable to update the business. Please try again.');
    } finally { lock.current = false; setSaving(false); }
  }
  if (denied) return <p role="status">Checking your session…</p>;
  return <div className="space-y-6"><Link href="/admin/businesses" className="text-sm text-primary underline">← Back to Businesses</Link>
    {query.isLoading ? <div role="status" aria-label="Loading business details" className={`${card} space-y-4`}><span className="sr-only">Loading business details…</span>{[0,1,2].map(i => <div key={i} className="h-10 animate-pulse rounded bg-slate-200" />)}</div> : query.isError || !query.data ? <div role="alert" className={card}>{query.error instanceof ApiClientError && query.error.status === 404 ? 'Business not found.' : <>Unable to load business details. <button className="min-h-11 text-primary underline" onClick={() => void query.refetch()}>Try again</button></>}</div> : <>
      <header className="flex flex-wrap items-start justify-between gap-4"><div className="min-w-0"><h1 className="break-all text-2xl font-semibold">{query.data.data.name}</h1><span className={`mt-2 inline-flex rounded-full px-3 py-1 text-xs font-semibold ${query.data.data.isActive ? 'bg-green-100 text-green-800' : 'bg-slate-200 text-slate-700'}`}>{query.data.data.isActive ? 'Active' : 'Inactive'}</span></div><button disabled={conflict || saving} onClick={() => { setError(null); setSuccess(''); setOpen(true); }} className="min-h-11 rounded-lg bg-primary px-4 font-semibold text-white disabled:opacity-50">{query.data.data.isActive ? 'Deactivate Business' : 'Activate Business'}</button></header>
      {success && <p role="status">{success}</p>}
      {conflict && <div role="alert" className={card}>Business details changed. Refresh the details and confirm your action again. <button disabled={query.isFetching} className="min-h-11 text-primary underline" onClick={async () => { const result = await query.refetch(); if (result.isSuccess) setConflict(false); }}>Refresh details</button></div>}
      <div className="grid gap-4 lg:grid-cols-2"><BusinessDetailsCard business={query.data.data} /><OwnerInfoCard owner={query.data.data.owner} /></div>
      <section className={card}><h2 className="text-lg font-semibold">Usage metrics</h2><dl className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2"><div><dt className="text-sm text-text-secondary">Total customers</dt><dd className="text-2xl font-semibold">{query.data.data.metrics.totalCustomers.toLocaleString()}</dd></div><div><dt className="text-sm text-text-secondary">Total appointments</dt><dd className="text-2xl font-semibold">{query.data.data.metrics.totalAppointments.toLocaleString()}</dd></div></dl></section>
      <StatusToggleModal active={query.data.data.isActive} open={open} loading={saving} error={error} onClose={() => setOpen(false)} onConfirm={() => void confirm()} />
    </>}
  </div>;
}
