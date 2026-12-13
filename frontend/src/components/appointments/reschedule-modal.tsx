'use client';

import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiClientError } from '@/lib/api-client';
import { AppointmentCsrfError, appointmentDetailsKey, fetchAppointmentDetails, isAppointmentEtag, type VersionedAppointment } from '@/lib/appointments';
import { fetchRescheduleAvailability, rescheduleAppointment, rescheduleAvailabilityKey } from '@/lib/rescheduling';
import { businessToday, labelSlots, monthRange, slotKey, type Slot } from '@/lib/public-booking';
import type { BusinessProfile } from '@/lib/business-profile';
import { AvailabilityCalendar } from '@/components/public-booking/calendar';
import { TimeSlots } from '@/components/public-booking/time-slots';
import { Button } from '@/components/ui/button';
import './reschedule-modal.css';

export const canReschedule = (status: string) => status === 'Pending' || status === 'Confirmed';

export function RescheduleModal({ version, tenant, profile, onClose, onSuccess, onBlocked, returnFocus }: {
  version: VersionedAppointment; tenant: string; profile: BusinessProfile; onClose: () => void;
  onSuccess: (result: VersionedAppointment) => void; onBlocked: () => void; returnFocus: HTMLElement | null;
}) {
  const cache = useQueryClient();
  const [current, setCurrent] = useState(version);
  const today = businessToday(profile.timeZoneId, new Date())!;
  const [month, setMonth] = useState(today.slice(0, 7));
  const [date, setDate] = useState<string | null>(null);
  const [choice, setChoice] = useState<{ slot: Slot; revision: number } | null>(null);
  const [blocked, setBlocked] = useState(false);
  const [refreshing, setRefreshing] = useState(false);
  const [message, setMessage] = useState('');
  const dialog = useRef<HTMLDialogElement>(null);
  const locked = useRef(false);
  const alive = useRef(false);
  const id = current.data.id;
  const range = monthRange(month, today);
  const availability = useQuery({
    queryKey: [...rescheduleAvailabilityKey(tenant, id), range.startDate, range.endDate],
    queryFn: ({ signal }) => fetchRescheduleAvailability(id, range.startDate, range.endDate, signal),
    retry: false, staleTime: 0, refetchOnMount: 'always', refetchOnWindowFocus: true,
    enabled: canReschedule(current.data.status) && !blocked,
  });
  useEffect(() => {
    alive.current = true;
    const trigger = returnFocus;
    const element = dialog.current!;
    element.showModal();
    return () => { alive.current = false; element.close(); if (trigger?.isConnected) trigger.focus(); };
  }, [returnFocus]);
  const slots = availability.data?.days.find(day => day.date === date)?.slots ?? [];
  const selected = choice && !availability.isFetching && !availability.isError && choice.revision === availability.dataUpdatedAt &&
    slots.some(slot => slotKey(slot) === slotKey(choice.slot)) ? choice.slot : null;
  const permitted = canReschedule(current.data.status) && isAppointmentEtag(current.etag) && !blocked && !refreshing;
  const mutation = useMutation({ retry: false,
    mutationFn: (slot: Slot) => rescheduleAppointment(id, slot.startTimeUtc, current.etag!),
    onSuccess: async result => {
      if (alive.current && cache.getQueryState(appointmentDetailsKey(tenant, id))) onSuccess(result);
      await Promise.all([
        cache.invalidateQueries({ queryKey: ['/api/v1/appointments', tenant] }),
        cache.invalidateQueries({ queryKey: ['/api/v1/dashboard/metrics', tenant] }),
        cache.invalidateQueries({ queryKey: appointmentDetailsKey(tenant, id) }),
        cache.invalidateQueries({ queryKey: rescheduleAvailabilityKey(tenant) }),
        cache.invalidateQueries({ queryKey: ['public-booking', profile.slug, 'availability'] }),
      ]);
    },
    onError: async error => {
      if (!alive.current) return;
      setChoice(null);
      const status = error instanceof ApiClientError ? error.status : undefined;
      if (status === 409) {
        setMessage('That slot is no longer available. Choose another available time.');
        await availability.refetch();
      } else {
        const uncertain = !(error instanceof AppointmentCsrfError) && (status === undefined || status >= 500);
        if (status === 412 || uncertain || [400, 401, 403, 404, 428].includes(status ?? 0)) { setBlocked(true); onBlocked(); }
        setMessage(status === 412 ? 'This appointment has changed. Refresh appointment and availability before saving again.'
          : uncertain ? 'The update outcome is unknown. Refresh appointment and availability before saving again.'
          : status === 403 ? 'Rescheduling is not permitted. Inactive businesses have read-only access.'
          : error.message || 'Unable to reschedule. Please try again.');
      }
    },
    onSettled: () => { locked.current = false; },
  });
  const refresh = async () => {
    if (locked.current || refreshing) return;
    setRefreshing(true); setChoice(null); setBlocked(true);
    try {
      const fresh = await fetchAppointmentDetails(id, new AbortController().signal);
      if (!alive.current) return;
      setCurrent(fresh);
      if (cache.getQueryState(appointmentDetailsKey(tenant, id))) cache.setQueryData(appointmentDetailsKey(tenant, id), fresh);
      await cache.invalidateQueries({ queryKey: ['/api/v1/appointments', tenant] });
      if (!canReschedule(fresh.data.status)) { setMessage('This appointment can no longer be rescheduled.'); return; }
      await availability.refetch({ throwOnError: true });
      if (!alive.current) return;
      setBlocked(false); setMessage('');
    } catch { if (alive.current) setMessage('Unable to refresh. Please try again before saving.'); }
    finally { if (alive.current) setRefreshing(false); }
  };
  const busy = mutation.isPending || refreshing;
  const format = (utc: string) => new Intl.DateTimeFormat('en-US', { timeZone: profile.timeZoneId, dateStyle: 'medium', timeStyle: 'short' }).format(new Date(utc));
  return <dialog ref={dialog} aria-labelledby="reschedule-title" aria-describedby="reschedule-description" aria-modal="true"
    onCancel={event => { event.preventDefault(); if (!locked.current && !refreshing) onClose(); }}
    className="reschedule fixed inset-0 m-auto max-h-[94dvh] w-[calc(100%-2rem)] max-w-3xl overflow-y-auto rounded-xl border border-border bg-surface p-4 text-text-primary shadow-xl backdrop:bg-slate-900/50 sm:p-6">
    <header className="flex items-start justify-between gap-3"><h2 id="reschedule-title" className="text-lg font-semibold">Reschedule appointment</h2><Button variant="ghost" disabled={busy} onClick={onClose} autoFocus>Close</Button></header>
    <p id="reschedule-description" className="my-4 text-sm">Current: {format(current.data.startTimeUtc)} – {format(current.data.endTimeUtc)}<br />Historical duration: {current.data.serviceDurationSnapshot} minutes · {profile.timeZoneId}</p>
    {message && <p role="alert" className="my-3 rounded-lg border border-border p-3 text-sm">{message}</p>}
    {!canReschedule(current.data.status) ? <p role="status">Only Pending and Confirmed appointments can be rescheduled.</p> : <>
      {availability.isFetching && <p role="status">Loading available dates and times…</p>}
      {availability.isError && <div role="alert"><p>{availability.error instanceof ApiClientError && availability.error.status === 403 ? 'Rescheduling is not permitted. Inactive businesses have read-only access.' : 'Unable to load available times.'}</p><Button variant="secondary" disabled={busy || availability.isFetching} onClick={() => { setChoice(null); availability.refetch(); }}>Retry availability</Button></div>}
      {!availability.isFetching && !availability.isError && availability.data?.days.every(day => !day.slots.length) && <p role="status">No available dates this month. Try another month.</p>}
      <fieldset disabled={busy || blocked} className="min-w-0 border-0 p-0"><legend className="sr-only">Choose a new appointment time</legend><div className="picker">
        <AvailabilityCalendar month={month} today={today} zone={profile.timeZoneId} days={availability.isError || availability.isFetching ? undefined : availability.data?.days} selectedDate={date} loading={availability.isFetching}
          onMonth={value => { setMonth(value); setDate(null); setChoice(null); }} onDate={value => { setDate(value); setChoice(null); }} />
        <div>{date && !availability.isFetching && !availability.isError && !slots.length && <p role="status">No available times on this date.</p>}
        <TimeSlots date={date} labels={labelSlots(availability.isFetching || availability.isError ? [] : slots, profile.timeZoneId)} selected={selected} zone={profile.timeZoneId}
          onSelect={slot => setChoice({ slot, revision: availability.dataUpdatedAt })} /></div>
      </div></fieldset>
    </>}
    <footer className="mt-6 flex flex-col gap-3 border-t border-border pt-4 sm:flex-row sm:justify-end">
      <Button variant="secondary" disabled={busy} onClick={refresh}>Refresh appointment and availability</Button>
      <Button disabled={!permitted || !selected || availability.isFetching || availability.isError || busy} loading={mutation.isPending} onClick={() => {
        if (!permitted || !selected || locked.current || busy) return;
        locked.current = true; mutation.mutate(selected);
      }}>Save</Button>
    </footer>
  </dialog>;
}
