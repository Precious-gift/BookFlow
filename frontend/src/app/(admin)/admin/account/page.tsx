'use client';

import { useAdminIdentity } from '@/components/admin/admin-session';
import { AdminAccountDetailsCard, AdminLogoutSection } from '@/components/admin/admin-account';

export default function AdminAccountPage() {
  const user = useAdminIdentity();
  return <div className="mx-auto max-w-3xl space-y-6"><div><h1 className="text-2xl font-bold">Account &amp; Security</h1><p className="mt-1 text-sm text-text-secondary">View your administrator account and manage your session.</p></div><AdminAccountDetailsCard user={user} /><AdminLogoutSection /></div>;
}
