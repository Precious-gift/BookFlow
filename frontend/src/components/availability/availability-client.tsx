'use client';

import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import { AvailabilityCsrfError, availabilityKey, fetchAvailability, saveAvailability, type AvailabilitySnapshot, type AvailabilityUpdate } from '@/lib/availability';
import { ApiClientError } from '@/lib/api-client';
import { clearAuthenticatedClientState, currentUserQueryKey, useCurrentUser, type AuthenticatedUser } from '@/lib/auth';
import { useBusinessProfile } from '@/lib/business-profile';
import { validateAvailability, type ScheduleErrors } from '@/lib/validations/availability';
import { WorkingHoursGrid } from './working-hours-grid';
import { BlockedPeriodsManager } from './blocked-periods-manager';

function Loading() {
  return <div aria-label="Loading availability" aria-busy="true" className="space-y-3">
    {[0, 1, 2].map(n => <div key={n} className="h-24 animate-pulse rounded-xl border border-border bg-surface-secondary" />)}
  </div>;
}

function Failure({ message, retry }: { message: string; retry: () => void }) {
  return <div role="alert" className="space-y-2 rounded-lg border border-border bg-surface p-4 text-sm">
    <p>{message}</p><Button size="sm" variant="secondary" onClick={retry}>Try again</Button>
  </div>;
}

export function AvailabilityClient() {
  const user = useCurrentUser();
  return <div className="space-y-5">
    <header><h1 className="text-2xl font-semibold tracking-tight">Working Hours</h1>
      <p className="mt-1 text-sm text-text-secondary">Manage your weekly operating hours and the times your business is unavailable.</p></header>
    {user.isPending ? <Loading /> : user.error || user.data?.role !== 'Owner' || !user.data.businessId
      ? <div role="alert">An owner session is required. <a className="text-primary underline" href="/login">Sign in</a>
        <Button variant="ghost" onClick={() => user.refetch()}>Try again</Button></div>
      : <OwnerSchedule key={user.data.id} ownerId={user.data.id} />}
  </div>;
}

function OwnerSchedule({ ownerId }: { ownerId: string }) {
  const profile = useBusinessProfile();
  const query = useQuery({ queryKey: availabilityKey(ownerId), queryFn: ({ signal }) => fetchAvailability(signal), retry: false });
  const error = query.error || profile.error;
  if (error instanceof ApiClientError && error.status === 401) return <a href="/login" className="text-primary underline">Session expired. Sign in again.</a>;
  if (!profile.data || !query.data) {
    if (error) return <Failure message={error.message} retry={() => {
      if (!profile.data) void profile.refetch();
      if (!query.data) void query.refetch();
    }} />;
    return <Loading />;
  }
  const zone = profile.data.timeZoneId;
  try { if (!zone) throw new Error(); new Intl.DateTimeFormat('en', { timeZone: zone }); }
  catch { return <Failure message="The business profile needs a valid IANA timezone before editing availability." retry={() => void profile.refetch()} />; }
  return <>
    {profile.error && <Failure message="Could not refresh the business timezone." retry={() => void profile.refetch()} />}
    <Editor latest={query.data} ownerId={ownerId} zone={zone} fetchError={query.error?.message} />
  </>;
}

type Draft = { base: AvailabilitySnapshot; data: AvailabilityUpdate };
type Feedback = { message: string; recovery?: boolean };

function Editor({ latest, ownerId, zone, fetchError }: { latest: AvailabilitySnapshot; ownerId: string; zone: string; fetchError?: string }) {
  const cache = useQueryClient();
  const key = availabilityKey(ownerId);
  const [draft, setDraft] = useState<Draft | null>(null);
  const [editing, setEditing] = useState<number | null>(null);
  const [now, setNow] = useState(() => new Date().toISOString());
  const [feedback, setFeedback] = useState<Feedback | null>(null);
  const [serverErrors, setServerErrors] = useState<ScheduleErrors>({});
  const [success, setSuccess] = useState(false);
  const [busy, setBusy] = useState(false);
  const lock = useRef(false);
  const mutation = useMutation({ mutationFn: ({ base, data }: Draft) => saveAvailability(data, base.etag), retry: false });
  const base = draft?.base ?? latest;
  const data = draft?.data ?? latest.data;
  const dirty = !!draft && JSON.stringify(data) !== JSON.stringify(base.data);
  const pendingEdits = dirty || editing !== null;
  const errors = { ...validateAvailability(data, base.data, now), ...serverErrors };

  useEffect(() => {
    const timer = window.setInterval(() => setNow(new Date().toISOString()), 15_000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    if (!pendingEdits) return;
    function unload(event: BeforeUnloadEvent) { event.preventDefault(); event.returnValue = ''; }
    function leave(event: MouseEvent) {
      const anchor = (event.target as Element)?.closest?.('a[href]') as HTMLAnchorElement | null;
      if (!anchor || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey
          || anchor.target === '_blank' || anchor.origin !== location.origin || anchor.pathname === location.pathname) return;
      if (!window.confirm('Leave this page and discard your unsaved availability changes?')) {
        event.preventDefault(); event.stopPropagation();
      }
    }
    window.addEventListener('beforeunload', unload);
    document.addEventListener('click', leave, true);
    return () => { window.removeEventListener('beforeunload', unload); document.removeEventListener('click', leave, true); };
  }, [pendingEdits]);

  function change(updated: AvailabilityUpdate) {
    setDraft(JSON.stringify(updated) === JSON.stringify(base.data) && !feedback?.recovery ? null : { base, data: updated });
    setSuccess(false); setServerErrors({});
    if (!feedback?.recovery) setFeedback(null);
  }

  function reset() {
    setDraft(null); setEditing(null); setFeedback(null); setServerErrors({}); setSuccess(false);
  }

  async function reload() {
    if (lock.current || (pendingEdits && !window.confirm('Discard unsaved changes and reload the latest schedule?'))) return;
    lock.current = true; setBusy(true);
    try {
      await cache.cancelQueries({ queryKey: key, exact: true });
      await cache.fetchQuery({ queryKey: key, queryFn: ({ signal }) => fetchAvailability(signal), staleTime: 0, retry: false });
      reset();
    } catch {
      setFeedback(old => ({ recovery: true, message: (old?.message.split(' Reload failed.')[0] ?? 'Schedule requires review.') + ' Reload failed. Try reloading again.' }));
    } finally { lock.current = false; setBusy(false); }
  }

  async function save() {
    if (!dirty || !draft || lock.current || feedback?.recovery || fetchError) return;
    const atSave = new Date().toISOString();
    setNow(atSave);
    if (Object.keys(validateAvailability(data, base.data, atSave)).length) return;
    lock.current = true; setBusy(true); setSuccess(false);
    try {
      await cache.cancelQueries({ queryKey: key, exact: true });
      const saved = await mutation.mutateAsync(draft);
      await cache.cancelQueries({ queryKey: key, exact: true });
      if (cache.getQueryData<AuthenticatedUser>(currentUserQueryKey)?.id !== ownerId) return;
      cache.setQueryData(key, saved);
      reset(); setSuccess(true);
    } catch (error) {
      if (error instanceof AvailabilityCsrfError) {
        setFeedback({ message: error.message });
        return;
      }
      const api = error instanceof ApiClientError ? error : null;
      if (api?.status === 401) {
        await clearAuthenticatedClientState(cache);
        window.location.replace('/login');
        return;
      }
      const fields = Object.fromEntries(Object.entries(api?.problemDetails?.errors ?? {}).map(([p, messages]) =>
        [p.replace(/^\$\./, '').replace(/^[A-Z]/, c => c.toLowerCase()), messages.join(' ')]));
      setServerErrors(fields);
      if (api?.status === 412) setFeedback({ message: 'Your availability schedule has changed since you opened this page. Reload the latest schedule before saving again.', recovery: true });
      else if (api?.status === 403) setFeedback({ message: 'Changes are forbidden for this business. Review its activation status before saving.', recovery: true });
      else if (api?.status === 400) setFeedback({ message: api.message || 'Review the highlighted periods.' });
      else if (api?.status === 404 || api?.status === 428) setFeedback({ message: 'The schedule or its version is no longer valid. Reload the latest schedule.', recovery: true });
      else setFeedback({ message: 'The save could not be confirmed. Reload the latest schedule to check what was saved.', recovery: true });
    } finally { lock.current = false; setBusy(false); }
  }

  return <div className="space-y-5">
    <aside className="rounded-xl border border-blue-100 bg-primary-subtle p-4 text-sm">
      <strong>Business timezone</strong><span className="ml-2">{zone}</span>
      <p className="mt-1 text-text-secondary">Weekly hours and blocked periods are shown in this timezone.</p>
    </aside>
    {fetchError && <Failure message={fetchError} retry={() => void reload()} />}
    {draft && latest.etag !== base.etag && <p role="status" className="rounded-lg bg-amber-50 p-3 text-sm">A newer schedule is available. Your edits still use the version you opened.</p>}
    {feedback && <div role="alert" className="space-y-2 rounded-lg border border-status-cancelled-border bg-status-cancelled-bg p-4 text-sm">
      <p>{feedback.message}</p>
      {feedback.recovery && <Button variant="secondary" size="sm" disabled={busy} onClick={reload}>Reload Latest Schedule</Button>}
    </div>}
    {Object.entries(errors).filter(([p]) => !/^(workingPeriods|unavailablePeriods)\[\d+\](\.|$)/.test(p)).map(([p, msg]) =>
      <p key={p} role="alert" className="text-sm text-status-cancelled-text">{msg}</p>)}
    <fieldset disabled={busy} className="min-w-0 space-y-5">
      <WorkingHoursGrid rows={data.workingPeriods} errors={errors} onChange={workingPeriods => change({ ...data, workingPeriods })} />
      <BlockedPeriodsManager rows={data.unavailablePeriods} originals={base.data.unavailablePeriods} now={now} zone={zone}
        errors={errors} onChange={unavailablePeriods => change({ ...data, unavailablePeriods })} editing={editing}
        onEdit={index => {
          if (index !== null && !draft) setDraft({ base, data });
          if (index === null) setDraft(current => current && current.data === current.base.data ? null : current);
          setEditing(index);
        }} />
    </fieldset>
    <footer className="flex flex-wrap items-center justify-between gap-3 rounded-xl border border-border bg-surface p-4">
      <p role="status" className={`text-sm ${success ? 'text-emerald-700' : 'text-text-secondary'}`}>
        {success ? 'Availability settings saved successfully.' : dirty ? 'Unsaved changes' : 'All changes saved'}
      </p>
      <div className="flex flex-wrap gap-2">
        <Button variant="secondary" disabled={!dirty || busy || feedback?.recovery} onClick={() => { if (window.confirm('Discard unsaved changes?')) reset(); }}>Discard</Button>
        <Button disabled={!dirty || busy || Boolean(feedback?.recovery || fetchError) || Object.keys(errors).length > 0}
          loading={mutation.isPending} onClick={save}>{mutation.isPending ? 'Saving…' : 'Save Changes'}</Button>
      </div>
    </footer>
  </div>;
}
