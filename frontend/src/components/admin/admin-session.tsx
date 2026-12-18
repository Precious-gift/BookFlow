'use client';

import { createContext, useContext } from 'react';
import type { AuthenticatedUser } from '@/lib/auth';

export const AdminIdentityContext = createContext<AuthenticatedUser | null>(null);
export function useAdminIdentity() {
  const user = useContext(AdminIdentityContext);
  if (!user) throw new Error('Admin session required');
  return user;
}
