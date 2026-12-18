'use client';

import React, { useEffect, useState, useSyncExternalStore } from 'react';
import { useRouter } from 'next/navigation';
import { LoginForm } from '@/components/auth/login-form';
import { roleDestination, useCurrentUser } from '@/lib/auth';
import { ApiClientError } from '@/lib/api-client';

const subscribe = () => () => {};
const adminDeniedSnapshot = () => new URLSearchParams(window.location.search).has('adminDenied');
const serverSnapshot = () => false;

export default function LoginPage() {
  const router = useRouter();
  const currentUser = useCurrentUser();
  const [passwordChanged, setPasswordChanged] = useState(false);
  const adminDenied = useSyncExternalStore(subscribe, adminDeniedSnapshot, serverSnapshot);

  useEffect(() => {
    if (typeof window === 'undefined') return;
    const params = new URLSearchParams(window.location.search);
    if (params.get('passwordChanged') === '1') {
      window.history.replaceState({}, '', '/login');
      const frame = window.requestAnimationFrame(() => setPasswordChanged(true));
      return () => window.cancelAnimationFrame(frame);
    }
  }, []);

  useEffect(() => {
    if (!currentUser.data || adminDenied || new URLSearchParams(window.location.search).has('adminDenied')) return;

    const destination = roleDestination(currentUser.data.role);
    if (destination) {
      router.replace(destination);
    }
  }, [currentUser.data, router, adminDenied]);

  if (!adminDenied && (currentUser.isPending || (currentUser.data && roleDestination(currentUser.data.role)))) {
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
      {passwordChanged && (
        <div role="status" className="mb-4 rounded-lg border border-emerald-200 bg-emerald-50 p-3 text-sm text-emerald-800">
          <p className="font-semibold">Password updated successfully</p>
          <p className="mt-0.5">Please sign in with your new password.</p>
        </div>
      )}
      <LoginForm
        initialError={
          failedLookup ? 'We could not verify your current session. Please sign in again.' : undefined
        }
      />
    </div>
  );
}
