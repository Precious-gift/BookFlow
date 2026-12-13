'use client';

import { useEffect, useState } from 'react';
import { useQuery } from '@tanstack/react-query';
import { customerDirectoryKey, fetchCustomers, type Customer } from '@/lib/customers';
import { CustomerTable } from '@/components/customers/customer-table';
import { CustomerCard } from '@/components/customers/customer-card';
import { CRMSearchBar } from '@/components/customers/crm-search-bar';
import { CustomerProfileDrawer } from '@/components/customers/customer-profile-drawer';

export function CustomerDirectory({ tenant }: { tenant: string }) {
  const [input, setInput] = useState('');
  const [filters, setFilters] = useState({ search: '', page: 1 });
  const [selected, setSelected] = useState<Customer | null>(null);
  // The modal owns dismissal/unsaved-change protection before another customer can open.
  const selectCustomer = (customer: Customer) => { if (!selected) setSelected(customer); };
  const pageSize = 50;
  const effectiveInput = input.trim();
  useEffect(() => {
    const timer = setTimeout(() => setFilters(current => current.search === effectiveInput ? current : { search: effectiveInput, page: 1 }), 300);
    return () => clearTimeout(timer);
  }, [effectiveInput]);
  const { search, page } = filters;
  const query = useQuery({ queryKey: customerDirectoryKey(tenant, search, page, pageSize),
    queryFn: ({ signal }) => fetchCustomers(search, page, pageSize, signal) });
  const data = query.data;
  const pendingSearch = effectiveInput !== search;
  const pages = data ? Math.max(1, Math.ceil(data.totalCount / pageSize)) : 1;
  return <div className="space-y-6">
    <div className="rounded-xl border border-border bg-primary-subtle p-4 text-sm text-text-secondary"><strong className="text-text-primary">Automatically added customers.</strong> Customers appear here when they book through your public booking page.</div>
    <div><p className="text-xs text-text-secondary">Portal / Customers</p><h1 className="mt-2 text-2xl font-semibold">Customers</h1><p className="mt-1 text-sm text-text-secondary">Browse the customer directory for your business.</p></div>
    <CRMSearchBar value={input} onChange={setInput} />
    {pendingSearch && <p role="status" className="text-sm text-text-secondary">Waiting for search…</p>}
    {query.isLoading ? <p role="status" aria-busy="true">Loading customers…</p> : query.isError ? <div role="alert" className="rounded-lg border border-border bg-surface p-6"><p>Unable to load customers.</p><button type="button" onClick={() => query.refetch()} className="mt-3 min-h-11 rounded-lg border border-border px-4">Try again</button></div> : data ? <>
      {data.totalCount === 0 ? <div className="rounded-xl border border-border bg-surface p-6 text-center"><h2 className="text-lg font-semibold">{search ? 'No matching customers' : 'No customers yet'}</h2><p className="mt-2 text-sm text-text-secondary">{search ? 'Try another name, phone number or email.' : 'Customers will appear here after their first booking.'}</p>{search && <button type="button" onClick={() => setInput('')} className="mt-3 min-h-11 rounded-lg border border-border px-4 text-primary">Clear search</button>}</div> : <>
        <div className="hidden overflow-hidden rounded-xl border border-border bg-surface shadow-xs lg:block"><CustomerTable items={data.items} onSelect={selectCustomer} /></div>
        <ul aria-label="Customers" className="grid gap-3 lg:hidden">{data.items.map(customer => <CustomerCard key={customer.id} customer={customer} onSelect={selectCustomer} />)}</ul>
        {!data.items.length && <p role="status">This page is empty. Return to the previous page.</p>}
        <nav aria-label="Customer pagination" className="flex flex-wrap items-center justify-between gap-3 text-sm">
          <p aria-live="polite">Showing {data.items.length ? (page - 1) * pageSize + 1 : 0}–{Math.min((page - 1) * pageSize + data.items.length, data.totalCount)} of {data.totalCount} {search ? 'matching customers' : 'customers'}</p>
          <div className="flex flex-wrap items-center gap-2"><button type="button" disabled={page <= 1 || pendingSearch || query.isFetching} onClick={() => setFilters(current => ({ ...current, page: current.page - 1 }))} className="min-h-11 rounded-lg border border-border px-3 disabled:opacity-50">Previous</button><span>Page {page} of {pages}</span><button type="button" disabled={page >= pages || pendingSearch || query.isFetching} onClick={() => setFilters(current => ({ ...current, page: current.page + 1 }))} className="min-h-11 rounded-lg border border-border px-3 disabled:opacity-50">Next</button></div>
        </nav>
      </>}
    </> : null}
    {selected && <CustomerProfileDrawer key={selected.id} id={selected.id} tenant={tenant} onClose={() => setSelected(null)} />}
  </div>;
}
