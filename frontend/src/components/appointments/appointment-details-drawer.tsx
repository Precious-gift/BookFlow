'use client';

import { useEffect, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { ApiClientError } from '@/lib/api-client';
import { AppointmentCsrfError, appointmentDetailsKey, fetchAppointmentDetails, isAppointmentEtag, updateAppointmentStatus } from '@/lib/appointments';
import type { BusinessProfile } from '@/lib/business-profile';
import { formatServicePrice } from '@/lib/services';
import { Button } from '@/components/ui/button';
import { StatusBadge, type AppointmentStatus } from '@/components/ui/status-badge';
import { RescheduleModal, canReschedule } from './reschedule-modal';
import { RescheduleAction } from './reschedule-action';
import { StatusActionMenu } from './status-action-menu';

export function AppointmentDetailsDrawer({ id, tenant, profile, onClose }: {
  id: string; tenant: string; profile: BusinessProfile; onClose: () => void;
}) {
  const cache = useQueryClient();
  const key = appointmentDetailsKey(tenant, id);
  const [rescheduleTrigger, setRescheduleTrigger] = useState<HTMLElement | null>(null);
  const drawer = useRef<HTMLDialogElement>(null);
  const confirmation = useRef<HTMLDialogElement>(null);
  const alive = useRef(false);
  const locked = useRef(false);
  const [rescheduling, setRescheduling] = useState(false);
  const [confirming, setConfirming] = useState(false);
  const [blocked, setBlocked] = useState(false);
  const [forbidden, setForbidden] = useState(false);
  const [feedback, setFeedback] = useState<{ message: string; error: boolean } | null>(null);
  const query = useQuery({ queryKey: key, queryFn: ({ signal }) => fetchAppointmentDetails(id, signal),
    retry: false, refetchOnMount: 'always', refetchOnWindowFocus: false, refetchOnReconnect: false });

  useEffect(() => {
    alive.current = true;
    const trigger = document.activeElement as HTMLElement | null;
    const previousOverflow = document.body.style.overflow;
    const element = drawer.current!;
    element.showModal();
    document.body.style.overflow = 'hidden';
    return () => {
      alive.current = false;
      element.close();
      document.body.style.overflow = previousOverflow;
      if (trigger?.isConnected) trigger.focus();
    };
  }, []);
  useEffect(() => {
    if (!confirming) return;
    const trigger = document.activeElement as HTMLElement | null;
    const element = confirmation.current!;
    element.showModal();
    return () => { element.close(); if (trigger?.isConnected) trigger.focus(); };
  }, [confirming]);

  const mutation = useMutation({
    retry: false,
    mutationFn: ({ status, etag }: { status: AppointmentStatus; etag: string }) => updateAppointmentStatus(id, status, etag),
    onSuccess: async result => {
      if (alive.current && cache.getQueryState(key)) {
        cache.setQueryData(key, result);
        setBlocked(!isAppointmentEtag(result.etag));
        setConfirming(false);
        setFeedback({ message: `Appointment ${result.data.status.toLowerCase()} successfully.`, error: false });
      }
      await Promise.all([cache.invalidateQueries({ queryKey: ['/api/v1/appointments', tenant] }), cache.invalidateQueries({ queryKey: ['/api/v1/dashboard/metrics', tenant] })]);
    },
    onError: error => {
      if (!alive.current) return;
      setConfirming(false);
      const status = error instanceof ApiClientError ? error.status : undefined;
      // A failed transport or server error may have followed a committed write.
      const uncertain = !(error instanceof AppointmentCsrfError) && (status === undefined || status >= 500);
      if (status === 412 || uncertain || status === 400 || status === 404 || status === 428) setBlocked(true);
      if (status === 403) setForbidden(true);
      setFeedback({ error: true, message: status === 412
        ? 'This appointment has changed. Refresh the appointment before trying another action.'
        : uncertain ? 'The update outcome is unknown. Refresh the appointment before trying another action.'
          : status === 403 ? 'Status changes are not permitted. Inactive businesses have read-only access.'
            : error.message || 'Unable to update the appointment. Please refresh and try again.' });
    },
    onSettled: () => { locked.current = false; },
  });
  const version = query.data;
  const appointment = version?.data;
  const disabled = blocked || forbidden || query.isFetching || query.isError || mutation.isPending || !isAppointmentEtag(version?.etag ?? null);
  const submit = (status: AppointmentStatus) => {
    if (disabled || locked.current || !version || !isAppointmentEtag(version.etag)) return;
    if (!((appointment?.status === 'Pending' && ['Confirmed', 'Cancelled'].includes(status)) ||
      (appointment?.status === 'Confirmed' && ['Completed', 'Cancelled'].includes(status)))) return;
    locked.current = true;
    mutation.mutate({ status, etag: version.etag });
  };
  const refresh = async () => {
    if (locked.current || query.isFetching) return;
    const result = await query.refetch();
    if (!alive.current) return;
    if (result.isSuccess) {
      setBlocked(false); setFeedback(null);
      await Promise.all([cache.invalidateQueries({ queryKey: ['/api/v1/appointments', tenant] }), cache.invalidateQueries({ queryKey: ['/api/v1/dashboard/metrics', tenant] })]);
    }
  };
  const formatTime = (value: string) => new Intl.DateTimeFormat('en-US', { timeZone: profile.timeZoneId, dateStyle: 'medium', timeStyle: 'short' }).format(new Date(value));
  return <>
    <dialog ref={drawer} aria-labelledby="appointment-details-title" aria-modal="true"
      onCancel={event => { event.preventDefault(); if (!locked.current) onClose(); }}
      className="fixed inset-y-0 right-0 left-auto m-0 h-dvh max-h-dvh w-full max-w-lg overflow-y-auto border-l border-border bg-surface p-6 text-text-primary shadow-xl backdrop:bg-slate-900/50">
      <header className="flex items-start justify-between gap-3 border-b border-border pb-4">
        <div><p className="text-xs text-text-secondary">Appointments</p><h2 id="appointment-details-title" className="text-lg font-semibold">Appointment details</h2></div>
        <Button variant="ghost" aria-label="Close appointment details" disabled={mutation.isPending} onClick={onClose}>Close</Button>
      </header>
      {feedback && <div role={feedback.error ? 'alert' : 'status'} className={`fixed right-5 bottom-5 z-10 flex max-w-[calc(100vw-2.5rem)] items-start gap-2 rounded-lg border p-3 text-sm shadow-lg sm:max-w-sm ${feedback.error ? 'border-status-cancelled-border bg-status-cancelled-bg text-status-cancelled-text' : 'border-status-completed-border bg-status-completed-bg text-status-completed-text'}`}><p>{feedback.message}</p><Button variant="ghost" aria-label="Dismiss notification" onClick={() => setFeedback(null)}>Dismiss</Button></div>}
      {query.isPending ? <p role="status" className="py-6">Loading appointment details…</p> : query.isError ? <div role="alert" className="py-6"><p>{query.error instanceof ApiClientError && query.error.status === 404 ? 'Appointment not found.' : 'Unable to load appointment details.'}</p><Button variant="secondary" disabled={query.isFetching} onClick={refresh}>Try again</Button></div> : appointment ? <div className="space-y-6 py-6">
        <div className="flex flex-wrap items-center justify-between gap-3"><span className="break-all text-sm">Reference: {appointment.referenceCode}</span><StatusBadge status={appointment.status} /></div>
        <section aria-label="Customer details"><h3 className="mb-3 font-semibold">Customer</h3><dl className="space-y-2 break-words text-sm">
          <div><dt className="text-text-secondary">Name</dt><dd>{appointment.customer.name}</dd></div>
          <div><dt className="text-text-secondary">Phone</dt><dd>{appointment.customer.normalizedPhone}{!appointment.customer.isPhoneValid && ' (not validated)'}</dd></div>
          <div><dt className="text-text-secondary">Email</dt><dd>{appointment.customer.email || 'Not provided'}</dd></div>
        </dl></section>
        <section aria-label="Historical service"><h3 className="mb-3 font-semibold">Booked service</h3><p className="break-words">{appointment.serviceNameSnapshot}</p><p className="mt-2 text-sm">{appointment.serviceDurationSnapshot} minutes · {formatServicePrice(appointment.servicePriceSnapshot, profile.currencyCode, profile.currencySymbol)}</p></section>
        <section aria-label="Appointment timing"><h3 className="mb-3 font-semibold">Date &amp; time</h3><dl className="space-y-2 text-sm"><div><dt className="text-text-secondary">Starts</dt><dd><time dateTime={appointment.startTimeUtc}>{formatTime(appointment.startTimeUtc)}</time></dd></div><div><dt className="text-text-secondary">Ends</dt><dd><time dateTime={appointment.endTimeUtc}>{formatTime(appointment.endTimeUtc)}</time></dd></div></dl><p className="mt-2 break-words text-xs text-text-secondary">{profile.timeZoneId}</p></section>
        <footer className="space-y-3 border-t border-border pt-4">
          {(blocked || !isAppointmentEtag(version?.etag ?? null)) && <p className="text-sm">Refresh the appointment to retrieve its latest status before making changes.</p>}
          {canReschedule(appointment.status) && <RescheduleAction id={id} tenant={tenant} zone={profile.timeZoneId} disabled={disabled} onClick={() => { setRescheduleTrigger(document.activeElement as HTMLElement); setRescheduling(true); }} />}
          <StatusActionMenu status={appointment.status} disabled={disabled} pending={mutation.isPending} onAction={status => status === 'Cancelled' ? setConfirming(true) : submit(status)} />
          <Button variant="secondary" disabled={query.isFetching || mutation.isPending} onClick={refresh}>{query.isFetching ? 'Refreshing…' : 'Refresh appointment'}</Button>
        </footer>
      </div> : null}
    </dialog>
    {rescheduling && version && <RescheduleModal returnFocus={rescheduleTrigger} version={version} tenant={tenant} profile={profile} onBlocked={() => setBlocked(true)} onClose={() => setRescheduling(false)} onSuccess={result => {
      cache.setQueryData(key, result); setBlocked(!isAppointmentEtag(result.etag)); setRescheduling(false);
      setFeedback({ message: 'Appointment rescheduled successfully.', error: false });
    }} />}
    {confirming && <dialog ref={confirmation} aria-labelledby="cancel-appointment-title" aria-describedby="cancel-appointment-description" aria-modal="true"
      onCancel={event => { event.preventDefault(); if (!locked.current) setConfirming(false); }}
      className="fixed inset-0 m-auto max-h-[90dvh] w-[calc(100%-2rem)] max-w-md overflow-y-auto rounded-xl border border-border bg-surface p-6 text-text-primary shadow-xl backdrop:bg-slate-900/50">
      <h2 id="cancel-appointment-title" className="text-lg font-semibold">Cancel appointment?</h2>
      <p id="cancel-appointment-description" className="my-4 text-sm text-text-secondary">Cancellation releases this appointment&apos;s reserved time slot, subject to current availability rules.</p>
      <div className="flex flex-col gap-3 sm:flex-row sm:justify-end"><Button autoFocus variant="secondary" disabled={mutation.isPending} onClick={() => setConfirming(false)}>Keep appointment</Button><Button variant="destructive" disabled={disabled} loading={mutation.isPending} onClick={() => submit('Cancelled')}>Yes, cancel appointment</Button></div>
    </dialog>}
  </>;
}
