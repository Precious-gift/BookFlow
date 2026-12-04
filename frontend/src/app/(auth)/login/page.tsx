'use client';

import React, { useEffect } from 'react';
import { useRouter } from 'next/navigation';
import { LoginForm } from '@/components/auth/login-form';
import { roleDestination, useCurrentUser } from '@/lib/auth';
import { ApiClientError } from '@/lib/api-client';

export default function LoginPage() {
  const router = useRouter();
  const currentUser = useCurrentUser();

  useEffect(() => {
    if (!currentUser.data) return;

    const destination = roleDestination(currentUser.data.role);
    if (destination) {
      router.replace(destination);
    }
  }, [currentUser.data, router]);

  if (currentUser.isPending || (currentUser.data && roleDestination(currentUser.data.role))) {
    return (
      <div className="flex min-h-64 w-full max-w-md items-center justify-center text-sm text-text-secondary" role="status">
        Checking your session...
      </div>
    );
  }

  if (currentUser.data && !roleDestination(currentUser.data.role)) {
    return (
      <div className="w-full max-w-md">
        <LoginForm initialError="Your account role could not be verified. Please contact support." />
      </div>
    );
  }

  const failedLookup = currentUser.error instanceof ApiClientError && currentUser.error.status !== 401;

  return (
    <div className="w-full max-w-md">
      <LoginForm
        initialError={
          failedLookup ? 'We could not verify your current session. Please sign in again.' : undefined
        }
      />
    </div>
  );
}
