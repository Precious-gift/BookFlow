import { Button } from '@/components/ui/button';
import { dateLabel, durationLabel, labelSlots, type PublicService, type Slot } from '@/lib/public-booking';
import type { CustomerInfo } from '@/lib/validations/customer-info';

export function BookingReviewStep({ service, price, date, slot, zone, customer, pending, blocked, onEdit, onConfirm }: {
  service: PublicService; price: string; date: string | null; slot: Slot | null; zone: string;
  customer: CustomerInfo; pending: boolean; blocked: boolean;
  onEdit: (step: 1 | 2 | 3) => void; onConfirm: () => void;
}) {
  const time = slot ? labelSlots([slot], zone)[0] : null;
  const offset = slot ? new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'shortOffset' }).formatToParts(new Date(slot.startTimeUtc)).find(part => part.type === 'timeZoneName')?.value : '';
  const timeText = time ? `${time.start} – ${time.end} · ${zone} (${offset})` : 'Select a time';
  return <div className="review">
    <p>Check your appointment details before confirming your booking.</p>
    <div className="review-grid"><div>
      <section className="panel review-section"><div className="review-heading"><h3>Appointment Details</h3><Button variant="ghost" disabled={pending} onClick={() => onEdit(1)}>Edit service</Button></div>
        <div className="review-service"><div><strong>{service.name}</strong><p>{durationLabel(service.durationMinutes)} total service duration</p></div><strong>{price}</strong></div>
        <div className="review-heading review-divider"><h3>Date &amp; time</h3><Button variant="ghost" disabled={pending} onClick={() => onEdit(2)}>Edit date &amp; time</Button></div>
        <div className="review-tiles"><div><small>Selected date</small><strong>{date ? dateLabel(date) : 'Select a date'}</strong></div><div><small>Appointment time</small><strong>{timeText}</strong></div></div>
      </section>
      <section className="panel review-section"><div className="review-heading"><h3>Customer information</h3><Button variant="ghost" disabled={pending} onClick={() => onEdit(3)}>Edit customer information</Button></div>
        <div className="review-tiles customer-tiles"><div><small>Full name</small><strong>{customer.fullName}</strong></div><div><small>Phone number</small><strong>{customer.phone}</strong></div>{customer.email && <div><small>Email address</small><strong>{customer.email}</strong></div>}</div></section>
      <section className="review-notice"><strong>Booking request and pending status</strong><p>When you confirm, your request will be submitted for the business to review. Availability can change until you book.</p></section>
      <div className="actionbar"><Button variant="secondary" disabled={pending} onClick={() => onEdit(3)}>Back to Customer Information</Button><Button disabled={pending || blocked || !slot || !date} onClick={onConfirm}>Confirm Booking</Button></div>
    </div><aside className="panel review-section"><h3>Appointment Summary</h3><dl className="review-summary"><dt>Service</dt><dd>{service.name}</dd><dt>Duration</dt><dd>{durationLabel(service.durationMinutes)}</dd><dt>Price</dt><dd>{price}</dd><dt>Date</dt><dd>{date ? dateLabel(date) : 'Not selected'}</dd><dt>Time</dt><dd>{timeText}</dd><dt>Status on submit</dt><dd>Pending</dd></dl></aside></div>
    {pending && <div className="booking-overlay" role="status" aria-live="polite"><div className="panel">Submitting your booking…</div></div>}
  </div>;
}
