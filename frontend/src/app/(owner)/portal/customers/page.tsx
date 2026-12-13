'use client';

import { useCurrentUser } from '@/lib/auth';
import { CustomerDirectory } from '@/components/customers/customer-directory';

export default function CustomersPage() {
  const user = useCurrentUser();
  if (user.isLoading) return <p role="status">Loading customers…</p>;
  if (user.isError || !user.data?.businessId) return <div role="alert"><p>Unable to load your business information.</p><button type="button" onClick={() => user.refetch()} className="min-h-11 underline">Try again</button></div>;
  return <CustomerDirectory key={user.data.businessId} tenant={user.data.businessId} />;
}
