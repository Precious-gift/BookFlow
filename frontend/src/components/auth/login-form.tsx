'use client';

import React, { useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { apiClient, ApiClientError } from '@/lib/api-client';
import {
  CurrentUserLookupError,
  fetchCurrentUserWithQueryClient,
  roleDestination,
  type AuthenticatedUser,
} from '@/lib/auth';
import { loginSchema, type LoginFormValues } from '@/lib/validations/auth';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';

interface LoginError {
  title: string;
  detail: string;
}

export interface LoginFormProps {
  initialError?: string;
  className?: string;
}

function retryAfterMessage(response: Response | undefined) {
  const retryAfter = response?.headers.get('Retry-After')?.trim();
  if (!retryAfter) {
    return 'Too many login attempts have been made. Please wait before trying again.';
  }

  const seconds = Number(retryAfter);
  if (Number.isFinite(seconds) && seconds >= 0) {
    const unit = seconds === 1 ? 'second' : 'seconds';
    return `Too many login attempts have been made. Please try again in ${seconds} ${unit}.`;
  }

  const retryAt = Date.parse(retryAfter);
  if (Number.isFinite(retryAt)) {
    const remainingSeconds = Math.ceil((retryAt - Date.now()) / 1000);
    if (remainingSeconds > 0) {
      const unit = remainingSeconds === 1 ? 'second' : 'seconds';
      return `Too many login attempts have been made. Please try again in ${remainingSeconds} ${unit}.`;
    }
  }

  return 'Too many login attempts have been made. Please wait before trying again.';
}

function errorForLogin(error: unknown): LoginError {
  if (error instanceof CurrentUserLookupError) {
    return {
      title: 'Unable to verify your account',
      detail: 'We could not verify your account. Please try again.',
    };
  }

  if (error instanceof ApiClientError) {
    if (error.status === 401) {
      return { title: 'Authentication failed', detail: 'Invalid email or password.' };
    }

    if (error.status === 429) {
      return { title: 'Too many login attempts', detail: retryAfterMessage(error.response) };
    }
  }

  return {
    title: 'Unable to sign in',
    detail: 'We could not sign you in. Please try again.',
  };
}

export function LoginForm({ initialError, className = '' }: LoginFormProps) {
  const router = useRouter();
  const queryClient = useQueryClient();
  const [formData, setFormData] = useState<LoginFormValues>({ email: '', password: '' });
  const [errors, setErrors] = useState<Partial<Record<keyof LoginFormValues, string>>>({});
  const [serverError, setServerError] = useState<LoginError | null>(
    initialError ? { title: 'Unable to verify your account', detail: initialError } : null
  );
  const [showPassword, setShowPassword] = useState(false);

  const mutation = useMutation<AuthenticatedUser, unknown, LoginFormValues>({
    mutationFn: async (data) => {
      await apiClient<void>('/api/v1/auth/login', {
        method: 'POST',
        body: { email: data.email.trim(), password: data.password },
      });

      try {
        return await fetchCurrentUserWithQueryClient(queryClient);
      } catch (error) {
        throw new CurrentUserLookupError(error);
      }
    },
    onSuccess: (user) => {
      const destination = roleDestination(user.role);
      if (!destination) {
        setServerError({
          title: 'Unable to determine account access',
          detail: 'Your account role could not be verified. Please contact support.',
        });
        return;
      }

      router.replace(destination);
    },
    onError: (error) => {
      setServerError(errorForLogin(error));
    },
  });

  const handleChange = (field: keyof LoginFormValues, value: string) => {
    setFormData((current) => ({ ...current, [field]: value }));
    setErrors((current) => ({ ...current, [field]: undefined }));
    setServerError(null);
  };

  const handleSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setServerError(null);

    const result = loginSchema.safeParse(formData);
    if (!result.success) {
      const fieldErrors: Partial<Record<keyof LoginFormValues, string>> = {};
      for (const issue of result.error.issues) {
        const field = issue.path[0] as keyof LoginFormValues;
        if (!fieldErrors[field]) fieldErrors[field] = issue.message;
      }
      setErrors(fieldErrors);
      return;
    }

    setErrors({});
    mutation.mutate(result.data);
  };

  return (
    <div className={`w-full ${className}`}>
      <div className="rounded-xl bg-surface-container-lowest p-6 shadow-sm sm:p-8">
        <div className="flex flex-col items-center text-center">
          <div className="mb-3 flex h-10 items-center justify-center">
            <div className="flex h-9 w-9 items-center justify-center rounded-lg bg-primary text-sm font-bold text-white shadow-xs">
              B
            </div>
          </div>
          <div className="mb-4 inline-flex items-center gap-1.5 rounded-full bg-surface-container px-2.5 py-1 text-xs font-medium text-text-secondary">
            <span className="h-1.5 w-1.5 rounded-full bg-primary" aria-hidden="true" />
            Business Owner Portal
          </div>
          <h1 className="text-xl font-semibold tracking-tight text-text-primary">
            Sign in to your account
          </h1>
          <p className="mt-1 max-w-xs text-sm text-text-secondary">
            Enter your credentials to access your business appointment schedule.
          </p>
        </div>

        {serverError && (
          <div
            role="alert"
            aria-live="polite"
            className="mt-5 rounded-lg bg-status-cancelled-bg p-3 text-left text-sm text-status-cancelled-text"
          >
            <p className="font-semibold">{serverError.title}</p>
            <p className="mt-0.5">{serverError.detail}</p>
          </div>
        )}

        <form className="mt-6 space-y-4" noValidate onSubmit={handleSubmit}>
          <InputField
            id="login-email"
            label="Email"
            type="email"
            placeholder="owner@example.com"
            value={formData.email}
            onChange={(event) => handleChange('email', event.target.value)}
            error={errors.email}
            required
            disabled={mutation.isPending}
            autoComplete="email"
          />

          <div className="relative">
            <InputField
              id="login-password"
              label="Password"
              type={showPassword ? 'text' : 'password'}
              placeholder="Enter your password"
              value={formData.password}
              onChange={(event) => handleChange('password', event.target.value)}
              error={errors.password}
              required
              disabled={mutation.isPending}
              autoComplete="current-password"
              className="pr-12"
            />
            <button
              type="button"
              className="absolute right-1 top-6 flex min-h-10 min-w-10 items-center justify-center rounded-md text-text-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-primary"
              aria-label={showPassword ? 'Hide password' : 'Show password'}
              aria-pressed={showPassword}
              onClick={() => setShowPassword((current) => !current)}
              disabled={mutation.isPending}
            >
              {showPassword ? (
                <svg className="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
                  <path d="M3 3l18 18M10.6 10.6a2 2 0 102.8 2.8M9.9 4.2A10.9 10.9 0 0112 4c7 0 10 8 10 8a17.3 17.3 0 01-3.1 4.7M6.2 6.2C3.6 8 2 12 2 12s3 8 10 8a10.9 10.9 0 004.1-.8" />
                </svg>
              ) : (
                <svg className="h-5 w-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true">
                  <path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12z" />
                  <circle cx="12" cy="12" r="3" />
                </svg>
              )}
            </button>
          </div>

          <Button
            type="submit"
            variant="primary"
            fullWidth
            loading={mutation.isPending}
            disabled={mutation.isPending}
          >
            {mutation.isPending ? 'Signing In...' : 'Sign In'}
          </Button>
        </form>

        <p className="mt-6 text-center text-sm text-text-secondary">
          Don&apos;t have an account?{' '}
          <Link href="/register" className="font-semibold text-primary hover:text-primary-hover">
            Create one
          </Link>
        </p>
      </div>
    </div>
  );
}

export default LoginForm;
