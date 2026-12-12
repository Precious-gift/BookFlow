'use client';

import { useEffect, useMemo, useRef, useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import { BookingBrand, BookingProgress } from '@/components/public-booking/booking-brand';
import { AvailabilityCalendar } from '@/components/public-booking/calendar';
import { TimeSlots } from '@/components/public-booking/time-slots';
import { CustomerInfoForm } from '@/components/public-booking/customer-info-form';
import { api, ApiClientError } from '@/lib/api-client';
import { ensureCsrfToken } from '@/lib/csrf';
import { customerInfoSchema } from '@/lib/validations/customer-info';
import { localMinute } from '@/lib/availability-time';
import { BookingReviewStep } from '@/components/public-booking/booking-review-step';
import { BookingConfirmationStep } from '@/components/public-booking/booking-confirmation-step';
import { formatServicePrice } from '@/lib/services';
import { availabilityQuery, businessToday, catalogQuery, dateLabel, durationLabel, labelSlots,
  monthRange, profileQuery, slotKey, type BookingReceipt, type Slot } from '@/lib/public-booking';
import type { CustomerInfo } from '@/lib/validations/customer-info';
import './booking.css';

type BookingRequest = { serviceId: string; startTimeUtc: string; customerName: string; customerPhone: string; customerPhoneRegion?: string; customerEmail?: string };

type Selection = { serviceId: string | null; month: string | null; date: string | null; slot: Slot | null };
const emptySelection: Selection = { serviceId: null, month: null, date: null, slot: null };
const serviceLost = 'That service is no longer available. Please choose another service.';
const slotLost = 'Your selected time is no longer available. Please choose another time.';

function Feedback({ message, retry }: { message: string; retry?: () => void }) {
  return <div className="feedback" role={retry ? 'alert' : 'status'}>
    <p>{message}</p>{retry && <Button variant="secondary" onClick={retry}>Try again</Button>}
  </div>;
}

export default function BookingFlowClient({ slug }: { slug: string }) {
  return <BookingSession key={slug} slug={slug} />;
}

function BookingSession({ slug }: { slug: string }) {
  const client = useQueryClient();
  const profile = useQuery({ ...profileQuery(slug), enabled: !!slug });
  const business = profile.data;
  const catalog = useQuery({ ...catalogQuery(slug), enabled: !!business && profile.isSuccess });
  const [step, setStep] = useState<1 | 2 | 3 | 4 | 5>(1);
  const [selection, setSelection] = useState(emptySelection);
  const [customer, setCustomer] = useState<CustomerInfo>({ fullName: '', phone: '', phoneRegion: '', email: '' });
  const [notice, setNotice] = useState('');
  const [receipt, setReceipt] = useState<BookingReceipt | null>(null);
  const [uncertain, setUncertain] = useState(false);
  const [checkingResources, setCheckingResources] = useState(false);
  const [retryAt, setRetryAt] = useState(0);
  const submitting = useRef(false);
  const [now, setNow] = useState(() => new Date());
  const heading = useRef<HTMLHeadingElement>(null);
  const summary = useRef<HTMLDivElement>(null);
  const lastStep = useRef(step);
  const service = catalog.data?.find(item => item.id === selection.serviceId);
  const today = business && businessToday(business.timeZoneId, now);
  const month = today && (selection.month && selection.month >= today.slice(0, 7) ? selection.month : today.slice(0, 7));
  const range = month && today ? monthRange(month, today) : null;
  const picking = !!(step === 2 && profile.isSuccess && catalog.isSuccess && service && range);
  const availability = useQuery({ ...availabilityQuery(slug, service?.id ?? '', range?.startDate ?? '', range?.endDate ?? ''),
    enabled: picking });
  const sameZone = business?.timeZoneId === availability.data?.timeZoneId;
  const days = useMemo(() => availability.data?.days.map(day => ({
    ...day, slots: day.slots.filter(slot => Date.parse(slot.startTimeUtc) >= now.getTime()),
  })), [availability.data, now]);
  const day = days?.find(item => item.date === selection.date && item.slots.length);
  const validSlot = day?.slots.find(slot => selection.slot && slotKey(slot) === slotKey(selection.slot));
  const ready = picking && sameZone && availability.isSuccess && !availability.isFetching;
  const labels = ready && business && day ? labelSlots(day.slots, business.timeZoneId) : [];
  const interval = validSlot && labels.find(item => slotKey(item.slot) === slotKey(validSlot));
  const missingBusiness = [profile.error, catalog.error].some(error => error instanceof ApiClientError && error.status === 404);
  const mutation = useMutation({
    retry: false,
    mutationFn: async (request: BookingRequest) => {
      if (!await ensureCsrfToken()) throw new Error('csrf');
      return api.post<BookingReceipt>('/api/v1/public/b/' + encodeURIComponent(slug) + '/bookings', request);
    },
    onSuccess: result => { setReceipt(result); setStep(5); setNotice(''); },
    onError: error => {
      if (error instanceof ApiClientError && error.status === 409) {
        setSelection(current => ({ ...current, slot: null }));
        setNotice('That time is no longer available. Please choose another time.');
        setStep(2);
        void client.invalidateQueries({ queryKey: ['public-booking', slug, 'availability', selection.serviceId] });
      } else if (error instanceof ApiClientError && error.status === 400) {
        const errors = error.problemDetails?.errors;
        const fields = Object.keys(errors ?? {}).map(key => key.toLowerCase());
        setNotice(Object.values(errors ?? {}).flat().join(' ') || 'Please check your booking details and try again.');
        if (fields.some(key => key.includes('customer'))) setStep(3);
        else if (fields.some(key => key.includes('service'))) {
          setSelection(emptySelection); setStep(1); setCheckingResources(true);
          void client.invalidateQueries({ queryKey: catalogQuery(slug).queryKey }).then(() => setCheckingResources(false));
        }
        else if (fields.some(key => key.includes('starttime'))) { setSelection(current => ({ ...current, slot: null })); setStep(2); }
      } else if (error instanceof ApiClientError && error.status === 404) {
        setSelection(emptySelection); setStep(1); setNotice(serviceLost); setCheckingResources(true);
        void Promise.all([client.invalidateQueries({ queryKey: catalogQuery(slug).queryKey }),
          client.invalidateQueries({ queryKey: profileQuery(slug).queryKey })]).then(() => setCheckingResources(false));
      } else if (error instanceof ApiClientError && error.status === 429) {
        const header = error.response.headers.get('Retry-After');
        const seconds = header && /^\d+$/.test(header) ? Number(header) : 0;
        const until = seconds ? Date.now() + seconds * 1000 : header ? Date.parse(header) : 0;
        if (until > Date.now()) { setRetryAt(until); window.setTimeout(() => setRetryAt(0), Math.min(until - Date.now(), 2147483647)); }
        setNotice(until > Date.now() ? 'Too many requests. Please wait until ' + new Date(until).toLocaleTimeString() + ' before trying again.' : 'Too many requests. Please wait before trying again.');
      } else if (error instanceof Error && error.message === 'csrf') {
        setNotice('Unable to prepare a secure request. Please try again.');
      } else {
        setUncertain(true);
        setNotice('We could not confirm whether your booking was created. Please contact the business before making another booking.');
      }
    },
    onSettled: (result) => { if (!result) submitting.current = false; },
  });
  const confirm = () => {
    // This callback runs only on a user action; it must check the current time.
    // eslint-disable-next-line react-hooks/purity
    if (submitting.current || receipt || uncertain || retryAt > Date.now()) return;
    // eslint-disable-next-line react-hooks/purity
    if (!service || !selection.slot || !selection.date || !business || localMinute(selection.slot.startTimeUtc, business.timeZoneId).slice(0, 10) !== selection.date || Date.parse(selection.slot.startTimeUtc) <= Date.now() || !customerInfoSchema.safeParse(customer).success) {
      setNotice('Your booking details need to be checked before confirming.'); return;
    }
    submitting.current = true;
    mutation.mutate({ serviceId: service.id, startTimeUtc: selection.slot.startTimeUtc,
      customerName: customer.fullName, customerPhone: customer.phone,
      ...(customer.phoneRegion ? { customerPhoneRegion: customer.phoneRegion } : {}),
      ...(customer.email.trim() ? { customerEmail: customer.email.trim() } : {}) });
  };


  if (!receipt && selection.serviceId && (missingBusiness || (catalog.isSuccess && !service))) {
    setSelection(emptySelection);
    setStep(1);
    setNotice(serviceLost);
  }
  if (ready && selection.date && (!day || (selection.slot && !validSlot))) {
    setNotice(selection.slot ? slotLost : 'That date has no available times. Please choose another date.');
    setSelection({ ...selection, date: day?.date ?? null, slot: null });
  }

  useEffect(() => {
    if (lastStep.current !== step) heading.current?.focus();
    lastStep.current = step;
  }, [step]);

  // Refresh the civil date on return and as soon as a known start expires.
  // The midnight check uses the business clock across DST boundaries.
  useEffect(() => {
    if (!picking || !business || !today) return;
    const tick = () => setNow(new Date());
    const visible = () => { if (document.visibilityState === 'visible') tick(); };
    window.addEventListener('focus', tick);
    document.addEventListener('visibilitychange', visible);
    let low = now.getTime();
    let high = low + 36 * 3600000;
    while (high - low > 1000) {
      const mid = Math.floor((low + high) / 2);
      if (businessToday(business.timeZoneId, new Date(mid)) === today) low = mid;
      else high = mid;
    }
    const firstStart = days?.find(item => item.date === today)?.slots[0]?.startTimeUtc;
    const boundary = Math.min(high, firstStart ? Date.parse(firstStart) + 1 : high);
    const timer = window.setTimeout(tick, Math.max(1, boundary - Date.now()));
    return () => {
      clearTimeout(timer);
      window.removeEventListener('focus', tick);
      document.removeEventListener('visibilitychange', visible);
    };
  }, [picking, now, today, business, days]);

  useEffect(() => {
    const error = availability.error;
    if (!picking || !(error instanceof ApiClientError)) return;
    const inactive = error.status === 400 && !!error.problemDetails?.errors?.serviceId;
    if (!inactive && error.status !== 404) return;
    // A 404 can mean either resource disappeared. Recheck both public reads.
    let current = true;
    void client.invalidateQueries({ queryKey: catalogQuery(slug).queryKey }).then(() => {
      if (current && inactive) {
        setSelection(emptySelection);
        setNotice(serviceLost);
        setStep(1);
      }
    });
    if (error.status === 404) void client.invalidateQueries({ queryKey: profileQuery(slug).queryKey });
    return () => { current = false; };
  }, [availability.error, picking, client, slug]);

  const chooseDate = (date: string) => {
    setNow(new Date());
    if (selection.date === date) return;
    setNotice('');
    setSelection({ ...selection, date, slot: null });
  };
  const go = (next: 1 | 2 | 3 | 4) => { setNow(new Date()); setStep(next); setNotice(''); };
  const price = (value: number | string) => formatServicePrice(value, business!.currencyCode, business!.currencySymbol);

  if (missingBusiness || !slug) return <main className="booking shell"><h1>Booking page unavailable</h1>
    <p>This business is unavailable for online booking.</p></main>;
  if (profile.isError || !business) return <main className="booking shell"><h1>Book an appointment</h1>
    <Feedback message={profile.isError ? 'Unable to load this booking page.' : 'Loading business profile…'}
      retry={profile.isError ? () => void profile.refetch() : undefined} /></main>;

  return <div className="booking">
    <BookingBrand profile={business} />
    <main className="shell">
      {business.bio && <p className="bio">{business.bio}</p>}
      <BookingProgress step={step} />
      {notice && step !== 5 && <p role="status" className="feedback">{notice}</p>}
      {step !== 5 && <h2 ref={heading} tabIndex={-1}>{step === 1 ? 'Choose a Service' : step === 2 ? 'Choose a Date & Time' : step === 3 ? 'Your Information' : 'Review your booking'}</h2>}
      {checkingResources ? <Feedback message="Checking booking availability…" /> : catalog.isError ? <Feedback message="Unable to load services." retry={() => void catalog.refetch()} /> :
        !catalog.data ? <Feedback message="Loading services…" /> :
        step === 1 ? <>
          {catalog.data.length ? <fieldset className="service-list">
            <legend className="muted">Select the service you’d like to book.</legend>
            {catalog.data.map(item => <label className="service" key={item.id}>
              <input type="radio" name="service" value={item.id} checked={selection.serviceId === item.id}
                onChange={() => { setSelection({ ...emptySelection, serviceId: item.id }); setNotice(''); }} />
              <span><strong>{item.name}</strong><small>{durationLabel(item.durationMinutes)}</small></span>
              <b>{price(item.price)}</b>
            </label>)}
          </fieldset> : <Feedback message="No services are currently available for booking." />}
          <div className="actionbar"><div><small>Selected service</small><strong>{service?.name ?? 'Choose a service to continue'}</strong></div>
            <Button disabled={!service} onClick={() => go(2)}>Continue to Date &amp; Time <span aria-hidden="true">→</span></Button>
          </div>
        </> : service && step === 2 ? <>
          <div className="context"><div><small>Selected service</small><strong>{service.name}</strong>
            <p>{durationLabel(service.durationMinutes)} · {price(service.price)}</p></div>
            <Button variant="secondary" onClick={() => go(1)}>Change service</Button></div>
          {!today || !month || (availability.isSuccess && !sameZone) ?
            <Feedback message="The business timezone could not be verified. Appointment times are unavailable."
              retry={() => { void profile.refetch(); if (picking) void availability.refetch(); }} /> :
            <div className="picker">
              <AvailabilityCalendar month={month} today={today} zone={business.timeZoneId} days={ready ? days : undefined}
                loading={availability.isFetching} selectedDate={selection.date} onDate={chooseDate}
                onMonth={next => { setNow(new Date()); if (next !== month) { setSelection({ ...selection, month: next, date: null, slot: null }); setNotice(''); } }} />
              {availability.isError ? <Feedback message="Unable to load availability." retry={() => { setNow(new Date()); void availability.refetch(); }} /> :
                !ready ? <Feedback message="Checking available dates…" /> :
                !days?.some(item => item.slots.length) ? <Feedback message="No times are available this month. Choose another month." /> :
                <TimeSlots date={day?.date ?? null} labels={labels} selected={validSlot ?? null} zone={business.timeZoneId}
                  onSelect={slot => { setNow(new Date()); setNotice(''); setSelection({ ...selection, slot }); }} />}
            </div>}
          <div className="actionbar">
            <div ref={summary} tabIndex={-1} role="region" aria-label="Appointment summary">
              <small>Appointment summary</small><strong>{service.name}</strong>
              <p>{durationLabel(service.durationMinutes)} · {price(service.price)}</p>
              {day && ready && <p>{dateLabel(day.date)}{interval && ' · ' + interval.start + ' – ' + interval.end}</p>}
              {interval && <p>{business.timeZoneId} · Availability can change until you book.</p>}
            </div>
            <div className="actions"><Button variant="ghost" onClick={() => go(1)}>← Back to Service</Button>
              <Button disabled={!ready || !interval} onClick={() => {
                const instant = new Date();
                setNow(instant);
                if (validSlot && ready && Date.parse(validSlot.startTimeUtc) >= instant.getTime()) go(3);
              }}>Continue to Customer Information <span aria-hidden="true">→</span></Button></div>
          </div>
        </> : service && step === 3 ? <>
          <div className="context"><div><small>Selected appointment</small><strong>{service.name}</strong>
            <p>{durationLabel(service.durationMinutes)} · {price(service.price)}</p>
            {selection.date && <p>{dateLabel(selection.date)}</p>}
          </div><Button variant="secondary" onClick={() => go(2)}>Change date or time</Button></div>
          <CustomerInfoForm value={customer} onChange={setCustomer} onBack={() => go(2)} onSubmit={details => {
            setCustomer(details);
            // Prepared entirely in this slug-scoped session for T-32's future payload.
            // The raw phone and explicit region are preserved; no normalization occurs here.
            go(4);
          }} />
        </> : service && step === 4 ? <BookingReviewStep service={service} price={price(service.price)}
          date={selection.date} slot={selection.slot} zone={business.timeZoneId} customer={customer}
          pending={mutation.isPending} blocked={uncertain || retryAt > 0} onEdit={go} onConfirm={confirm} />
        : step === 5 && receipt ? <BookingConfirmationStep receipt={receipt} zone={business.timeZoneId}
          currencyCode={business.currencyCode} currencySymbol={business.currencySymbol} />
          : step === 5 ? <section className="panel" role="status"><h3>Confirmation unavailable</h3>
            <p>No booking confirmation is available in this session. Refreshing or reopening this page does not resubmit your booking.</p>
          </section> : null}
    </main>
  </div>;
}
