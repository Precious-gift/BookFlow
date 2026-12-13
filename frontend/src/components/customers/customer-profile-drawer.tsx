'use client';

import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiClientError, apiClient } from '@/lib/api-client';
import type { BusinessProfile } from '@/lib/business-profile';
import { CustomerCsrfError, customerDetailsKey, customerReplacement, fetchCustomer, updateCustomer, type CustomerDossier, type ContactChanges } from '@/lib/customers';
import { Button } from '@/components/ui/button';
import { CustomerPhone } from './customer-phone';
import { AppointmentHistoryTimeline } from './appointment-history-timeline';
import { InternalNotesEditor } from './internal-notes-editor';
import { CustomerContactEditModal } from './customer-contact-edit-modal';

export function CustomerProfileDrawer({ id, tenant, onClose }: { id: string; tenant: string; onClose: () => void }) {
  const cache = useQueryClient();
  const key = customerDetailsKey(tenant, id);
  const dialog = useRef<HTMLDialogElement>(null);
  const locked = useRef(false);
  const [draft, setDraft] = useState<{ value: string; baseline: string } | null>(null);
  const [editing, setEditing] = useState(false);
  const [blocked, setBlocked] = useState(false);
  const [feedback, setFeedback] = useState<{ error: boolean; message: string } | null>(null);
  const query = useQuery({ queryKey: key, queryFn: ({ signal }) => fetchCustomer(id, signal), retry: false,
    refetchOnMount: 'always', refetchOnWindowFocus: false, refetchOnReconnect: false });
  const profile = useQuery({ queryKey: ['/api/v1/business-profile', tenant], queryFn: ({ signal }) => apiClient<BusinessProfile>('/api/v1/business-profile', { signal }), retry: false });
  const customer = query.data;
  const notes = draft?.value ?? customer?.notes ?? '';
  const dirty = draft !== null && draft.value !== draft.baseline;
  useEffect(() => {
    const trigger = document.activeElement as HTMLElement | null;
    const previousOverflow = document.body.style.overflow;
    const element = dialog.current!; element.showModal(); document.body.style.overflow = 'hidden';
    return () => { element.close(); document.body.style.overflow = previousOverflow; if (trigger?.isConnected) trigger.focus(); };
  }, []);
  useEffect(() => {
    const prevent = (event: BeforeUnloadEvent) => { if (dirty || locked.current) { event.preventDefault(); event.returnValue = ''; } };
    window.addEventListener('beforeunload', prevent);
    return () => window.removeEventListener('beforeunload', prevent);
  }, [dirty]);
  const close = () => {
    if (locked.current || editing) return;
    if (!dirty || window.confirm('Discard unsaved notes?')) onClose();
  };
  const mutation = useMutation({ retry: false,
    mutationFn: async (changes: { notes: string | null } | ContactChanges) => {
      // Cancel older reads so they cannot overwrite the successful PUT response.
      await cache.cancelQueries({ queryKey: key });
      const latest = cache.getQueryData<CustomerDossier>(key);
      if (!latest) throw new CustomerCsrfError('Reload this customer before saving.');
      return updateCustomer(id, customerReplacement(latest, changes));
    },
    onSuccess: (result, changes) => {
      cache.setQueryData(key, result);
      if ('notes' in changes) setDraft(null);
      else setEditing(false);
      setFeedback({ error: false, message: 'notes' in changes ? 'Notes saved.' : 'Contact information saved.' });
      void cache.invalidateQueries({ queryKey: ['/api/v1/customers', tenant] });
      if (!('notes' in changes)) void cache.invalidateQueries({ queryKey: ['/api/v1/appointments', tenant] });
    },
    onError: error => {
      const status = error instanceof ApiClientError ? error.status : undefined;
      const uncertain = !(error instanceof CustomerCsrfError) && (status === undefined || status >= 500);
      if (uncertain || status === 401 || status === 403 || status === 404) setBlocked(true);
      const fields = error instanceof ApiClientError ? Object.values(error.problemDetails?.errors ?? {}).flat().join(' ') : '';
      setFeedback({ error: true, message: status === 409 ? 'This phone number already belongs to another customer. Enter a different number. Your changes have been kept.'
        : uncertain ? 'The update outcome is unknown. Close the contact editor and refresh the customer before saving again. Your draft has been kept.'
          : status === 403 ? 'Updates are not permitted. Inactive businesses have read-only access.'
            : status === 401 ? 'Your session has expired. Sign in again to save changes.'
              : status === 404 ? 'Customer not found. Close this dossier and reload the directory.' : fields || error.message || 'Unable to save changes.' });
    },
    onSettled: () => { locked.current = false; },
  });
  const disabled = blocked || query.isFetching || query.isError || mutation.isPending;
  const save = (changes: { notes: string | null } | ContactChanges) => {
    if (disabled || locked.current) return;
    locked.current = true; setFeedback(null); mutation.mutate(changes);
  };
  const refresh = async () => {
    if (locked.current || editing) return;
    const result = await query.refetch();
    if (result.isSuccess) { setBlocked(false); setFeedback(null); }
    if (profile.isError) void profile.refetch();
  };
  return <>
    <dialog ref={dialog} aria-labelledby="customer-dossier-title" aria-describedby="customer-dossier-description" onCancel={event => { event.preventDefault(); close(); }}
      className="fixed inset-y-0 right-0 left-auto m-0 h-dvh max-h-dvh w-full max-w-2xl overflow-y-auto border-l border-border bg-surface p-4 text-text-primary shadow-xl backdrop:bg-slate-900/50 sm:p-6">
      <header className="flex items-start justify-between gap-3 border-b border-border pb-4"><div className="min-w-0"><p className="text-xs text-text-secondary">Customers / Dossier</p><h2 id="customer-dossier-title" className="break-words text-xl font-semibold">{customer?.name ?? 'Customer profile'}</h2><p id="customer-dossier-description" className="mt-1 text-xs text-text-secondary">Contact information, appointment history and private owner notes.</p></div><Button variant="ghost" aria-label="Close customer profile" disabled={mutation.isPending} onClick={close}>Close</Button></header>
      {feedback && !editing && <p role={feedback.error ? 'alert' : 'status'} className="my-4 rounded-lg border border-border bg-surface-secondary p-3 text-sm">{feedback.message}</p>}
      {query.isPending ? <div role="status" aria-busy="true" className="space-y-4 py-6">Loading customer profile…{[1, 2, 3].map(i => <div key={i} className="h-24 animate-pulse rounded-lg bg-surface-secondary" />)}</div>
        : query.isError ? <div role="alert" className="py-6"><p>Unable to load customer profile.</p><Button variant="secondary" onClick={refresh}>Try again</Button></div>
          : customer && <div className="space-y-6 py-6">
            <section className="rounded-xl border border-border p-4" aria-label="Contact information"><div className="flex flex-wrap items-center justify-between gap-2"><h3 className="font-semibold">Contact information</h3><Button variant="secondary" disabled={disabled} onClick={() => { setFeedback(null); setEditing(true); }}>Edit contact</Button></div>
              <dl className="mt-3 space-y-3 break-words text-sm"><div><dt className="text-text-secondary">Full name</dt><dd>{customer.name}</dd></div><div><dt className="text-text-secondary">Phone</dt><dd><CustomerPhone customer={customer} /></dd></div><div><dt className="text-text-secondary">Email</dt><dd>{customer.email || 'No email provided'}</dd></div></dl>
            </section>
            <section aria-label="Customer summary" className="rounded-xl bg-primary-subtle p-4"><h3 className="text-sm font-semibold">Total visits</h3><p className="mt-1 text-3xl font-semibold">{customer.appointmentHistory.filter(item => item.status === 'Completed').length}</p><p className="mt-1 text-xs text-text-secondary">Completed appointments only.</p></section>
            <InternalNotesEditor value={notes} dirty={dirty} disabled={disabled || editing} pending={mutation.isPending} onChange={value => { setDraft({ value, baseline: draft?.baseline ?? customer.notes ?? '' }); setFeedback(null); }} onSave={() => save({ notes: notes || null })} />
            {draft && dirty && (customer.notes ?? '') !== draft.baseline && <p role="status" className="text-sm">Stored notes have changed since you started editing. Your draft has been kept; saving replaces the stored notes.</p>}
            {profile.data ? <AppointmentHistoryTimeline history={customer.appointmentHistory} profile={profile.data} /> : profile.isError ? <div role="alert"><p>Unable to load business timezone and currency for appointment history.</p><Button variant="secondary" onClick={() => profile.refetch()}>Retry history settings</Button></div> : <p role="status">Loading history settings…</p>}
            <Button variant="secondary" disabled={mutation.isPending || query.isFetching || editing} onClick={refresh}>Refresh customer</Button>
          </div>}
    </dialog>
    {editing && customer && <CustomerContactEditModal customer={customer} disabled={disabled} pending={mutation.isPending} error={feedback?.error ? feedback.message : null} onClose={() => { setEditing(false); setFeedback(null); }} onSave={save} />}
  </>;
}
