import type { BookingReceipt } from '@/lib/public-booking';
import { dateLabel, durationLabel } from '@/lib/public-booking';
import { formatServicePrice } from '@/lib/services';

export function BookingConfirmationStep({ receipt, zone, currencyCode, currencySymbol }: {
  receipt: BookingReceipt; zone: string; currencyCode: string; currencySymbol: string;
}) {
  const start = new Date(receipt.startTimeUtc);
  const end = new Date(receipt.endTimeUtc);
  const time = new Intl.DateTimeFormat('en-US', { hour: 'numeric', minute: '2-digit', timeZone: zone }).format(start);
  const endTime = new Intl.DateTimeFormat('en-US', { hour: 'numeric', minute: '2-digit', timeZone: zone }).format(end);
  const offset = new Intl.DateTimeFormat('en-US', { timeZone: zone, timeZoneName: 'short' }).formatToParts(start).find(part => part.type === 'timeZoneName')?.value;
  const durationMinutes = Math.round((end.getTime() - start.getTime()) / 60000);

  return <section className="confirmation" aria-labelledby="confirmation-title">
    <header className="panel confirmation-hero">
      <div className="confirmation-mark" aria-hidden="true">✓</div>
      <span className="confirmation-kicker">Booking request received</span>
      <h3 id="confirmation-title">Booking Request Received</h3>
      <p>Your booking request has been submitted to the business owner and is awaiting confirmation.</p>
      <div className="confirmation-reference"><small>Booking reference</small><strong>{receipt.referenceCode}</strong></div>
    </header>
    <section className="panel confirmation-status" aria-label="Booking status">
      <span className="pending-badge">Status: {receipt.status}</span>
      <p>Your appointment request is awaiting confirmation from the business owner.</p>
    </section>
    <section className="panel confirmation-summary">
      <div className="confirmation-section-heading"><h3>Appointment Summary</h3><span>Read only</span></div>
      <dl>
        <dt>Service</dt><dd>{receipt.serviceNameSnapshot}</dd>
        <dt>Duration</dt><dd>{durationLabel(durationMinutes)}</dd>
        <dt>Price</dt><dd>{formatServicePrice(receipt.servicePriceSnapshot, currencyCode, currencySymbol)}</dd>
        <dt>Date</dt><dd>{dateLabel(new Intl.DateTimeFormat('en-CA', { timeZone: zone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(start))}</dd>
        <dt>Time</dt><dd>{time} – {endTime} {offset ? `(${offset})` : ''}</dd>
        <dt>Time zone</dt><dd>{zone}</dd>
        <dt>Status</dt><dd>{receipt.status}</dd>
      </dl>
    </section>
  </section>;
}
