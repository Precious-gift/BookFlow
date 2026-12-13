import { Button } from '@/components/ui/button';
import type { AppointmentStatus } from '@/components/ui/status-badge';

export function StatusActionMenu({ status, disabled, pending, onAction }: {
  status: AppointmentStatus; disabled: boolean; pending: boolean; onAction: (status: AppointmentStatus) => void;
}) {
  if (status === 'Completed' || status === 'Cancelled') return null;
  return <div aria-label="Appointment actions" className="flex flex-col gap-3 sm:flex-row sm:flex-wrap">
    <Button disabled={disabled} loading={pending} onClick={() => onAction(status === 'Pending' ? 'Confirmed' : 'Completed')}>
      {status === 'Pending' ? 'Confirm' : 'Mark Completed'}
    </Button>
    <Button variant="destructive" disabled={disabled} onClick={() => onAction('Cancelled')}>Cancel Appointment</Button>
  </div>;
}
