import { useQuery } from '@tanstack/react-query';
import { ApiClientError } from '@/lib/api-client';
import { businessToday } from '@/lib/public-booking';
import { fetchRescheduleAvailability, rescheduleAvailabilityKey } from '@/lib/rescheduling';
import { Button } from '@/components/ui/button';

export function RescheduleAction({ id, tenant, zone, disabled, onClick }: {
  id: string; tenant: string; zone: string; disabled: boolean; onClick: () => void;
}) {
  const today = businessToday(zone, new Date())!;
  const eligibility = useQuery({
    queryKey: [...rescheduleAvailabilityKey(tenant, id), today, today],
    queryFn: ({ signal }) => fetchRescheduleAvailability(id, today, today, signal), retry: false,
    staleTime: 0, refetchOnMount: 'always',
  });
  if (eligibility.isPending) return <p role="status" className="text-sm">Checking rescheduling eligibility…</p>;
  if (eligibility.isError) return <div className="text-sm"><p>{eligibility.error instanceof ApiClientError && eligibility.error.status === 403
    ? 'Rescheduling is not permitted. Inactive businesses have read-only access.' : 'Unable to verify rescheduling eligibility.'}</p>
    <Button variant="secondary" disabled={eligibility.isFetching || disabled} onClick={() => eligibility.refetch()}>Check rescheduling eligibility</Button></div>;
  return <Button variant="secondary" disabled={disabled || eligibility.isFetching} onClick={onClick}>Reschedule</Button>;
}
