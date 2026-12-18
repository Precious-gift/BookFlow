'use client';

import { useEffect, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useRouter } from 'next/navigation';
import Link from 'next/link';
import { apiClientWithHeaders, ApiClientError } from '@/lib/api-client';
import { clearAuthenticatedClientState } from '@/lib/auth';
import { useAdminIdentity } from './admin-session';

export interface AdminBusiness { id: string; name: string; slug: string; isActive: boolean; ownerEmail: string | null }
interface DirectoryResponse { items: AdminBusiness[]; totalCount: number; page: number; pageSize: number }
type Status = '' | 'Active' | 'Inactive';

export function BusinessFilterBar({ search, status, onSearch, onStatus }: { search: string; status: Status; onSearch: (value: string) => void; onStatus: (value: Status) => void }) {
  return <div className="grid gap-4 rounded-xl border border-border bg-surface p-4 sm:grid-cols-[1fr_12rem]">
    <label className="text-sm font-medium">Search by name or slug<input value={search} maxLength={256} onChange={event => onSearch(event.target.value)} placeholder="Search businesses" className="mt-1 block min-h-11 w-full rounded-lg border border-border bg-background px-3" /></label>
    <label className="text-sm font-medium">Status<select value={status} onChange={event => onStatus(event.target.value as Status)} className="mt-1 block min-h-11 w-full rounded-lg border border-border bg-background px-3"><option value="">All</option><option value="Active">Active</option><option value="Inactive">Inactive</option></select></label>
  </div>;
}

function StatusBadge({ active }: { active: boolean }) {
  return <span className={`inline-flex rounded-full px-2.5 py-1 text-xs font-semibold ${active ? 'bg-green-100 text-green-800' : 'bg-slate-200 text-slate-700'}`}>{active ? 'Active' : 'Inactive'}</span>;
}
function DetailsHandoff({ id }: { id: string }) { return <Link className="text-sm text-primary underline" href={`/admin/businesses/${encodeURIComponent(id)}`}>View details</Link>; }

export function AdminBusinessesTable({ items }: { items: AdminBusiness[] }) {
  return <>
    <div className="hidden overflow-x-auto rounded-xl border border-border bg-surface md:block"><table className="w-full text-left text-sm"><thead className="bg-background text-text-secondary"><tr>{['Name', 'Slug', 'Status', 'Owner Email', 'Action'].map(label => <th key={label} scope="col" className="px-4 py-3 font-semibold">{label}</th>)}</tr></thead><tbody>{items.map(item => <tr key={item.id} className="border-t border-border"><td className="px-4 py-4 font-semibold">{item.name}</td><td className="break-all px-4 py-4">{item.slug}</td><td className="px-4 py-4"><StatusBadge active={item.isActive} /></td><td className="break-all px-4 py-4">{item.ownerEmail ?? 'Not available'}</td><td className="px-4 py-4"><DetailsHandoff id={item.id} /></td></tr>)}</tbody></table></div>
    <ul aria-label="Businesses" className="grid gap-3 md:hidden">{items.map(item => <li key={item.id} className="min-w-0 rounded-xl border border-border bg-surface p-4"><div className="flex flex-wrap items-start justify-between gap-2"><h2 className="break-all font-semibold">{item.name}</h2><StatusBadge active={item.isActive} /></div><dl className="mt-3 space-y-2 text-sm"><div><dt className="text-text-secondary">Slug</dt><dd className="break-all">{item.slug}</dd></div><div><dt className="text-text-secondary">Owner Email</dt><dd className="break-all">{item.ownerEmail ?? 'Not available'}</dd></div></dl><div className="mt-3"><DetailsHandoff id={item.id} /></div></li>)}</ul>
  </>;
}

export function AdminBusinessesDirectory() {
  const identity = useAdminIdentity();
  const router = useRouter();
  const cache = useQueryClient();
  const [input, setInput] = useState('');
  const [filters, setFilters] = useState<{ search: string; status: Status; page: number }>({ search: '', status: '', page: 1 });
  const normalized = input.trim();
  useEffect(() => {
    const timer = setTimeout(() => setFilters(current => current.search === normalized ? current : { ...current, search: normalized, page: 1 }), 300);
    return () => clearTimeout(timer);
  }, [normalized]);
  const { search, status, page } = filters;
  const pendingSearch = normalized !== search;
  const query = useQuery({ queryKey: ['/api/v1/admin/businesses', identity.id, search, status, page, 50],
    queryFn: ({ signal }) => apiClientWithHeaders<DirectoryResponse>('/api/v1/admin/businesses', { signal, cache: 'no-store', params: { searchTerm: search || undefined, status: status || undefined, page, pageSize: 50 } }),
    retry: false, staleTime: 0 });
  const denied = query.error instanceof ApiClientError && [401, 403].includes(query.error.status);
  useEffect(() => { if (denied) void clearAuthenticatedClientState(cache).then(() => router.replace('/login?adminDenied=1')); }, [denied, cache, router]);
  if (denied) return <p role="status">Checking your session…</p>;
  const data = query.data?.data;
  const pages = data ? Math.max(1, Math.ceil(data.totalCount / 50)) : 1;
  return <div className="space-y-6"><header><h1 className="text-2xl font-semibold">Businesses</h1><p className="mt-1 text-sm text-text-secondary">View registered businesses on the BookFlow platform.</p></header>
    <BusinessFilterBar search={input} status={status} onSearch={setInput} onStatus={value => setFilters(current => ({ ...current, status: value, page: 1 }))} />
    {pendingSearch && <p role="status" className="text-sm text-text-secondary">Waiting for search…</p>}
    {query.isLoading ? <div role="status" aria-label="Loading businesses" className="space-y-3 rounded-xl border border-border bg-surface p-5"><span className="sr-only">Loading businesses…</span>{[0, 1, 2].map(i => <div key={i} className="h-10 animate-pulse rounded bg-slate-200" />)}</div> : query.isError ? <div role="alert" className="rounded-xl border border-border bg-surface p-6">Unable to load businesses. <button type="button" className="min-h-11 text-primary underline" onClick={() => void query.refetch()}>Try again</button></div> : data && <>
      {data.totalCount === 0 ? <div className="rounded-xl border border-border bg-surface p-6 text-center"><h2 className="font-semibold">{search || status ? 'No matching businesses' : 'No businesses yet'}</h2><p className="mt-2 text-sm text-text-secondary">{search || status ? 'Try a different search or status.' : 'Registered businesses will appear here.'}</p></div> : <><AdminBusinessesTable items={data.items} />{!data.items.length && <p role="status">This page is empty. Return to the previous page.</p>}
        <nav aria-label="Business pagination" className="flex flex-wrap items-center justify-between gap-3 text-sm"><p aria-live="polite">Showing {data.items.length ? (page - 1) * 50 + 1 : 0}–{data.items.length ? (page - 1) * 50 + data.items.length : 0} of {data.totalCount} businesses</p><div className="flex items-center gap-2"><button type="button" disabled={page <= 1 || pendingSearch || query.isFetching} onClick={() => setFilters(current => ({ ...current, page: current.page - 1 }))} className="min-h-11 rounded-lg border border-border px-3 disabled:opacity-50">Previous</button><span>Page {page} of {pages}</span><button type="button" disabled={page >= pages || pendingSearch || query.isFetching} onClick={() => setFilters(current => ({ ...current, page: current.page + 1 }))} className="min-h-11 rounded-lg border border-border px-3 disabled:opacity-50">Next</button></div></nav></>}
    </>}
  </div>;
}
