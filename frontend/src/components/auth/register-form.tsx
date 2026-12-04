'use client';

import React, { useState } from 'react';
import { useRouter } from 'next/navigation';
import Link from 'next/link';
import { useMutation } from '@tanstack/react-query';
import { apiClient, ApiClientError } from '@/lib/api-client';
import { registerSchema, type RegisterFormValues } from '@/lib/validations/auth';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';

export interface RegisterFormProps {
  onSuccess?: () => void;
  className?: string;
}

export function RegisterForm({ onSuccess, className = '' }: RegisterFormProps) {
  const router = useRouter();

  const [formData, setFormData] = useState<RegisterFormValues>({
    businessName: '',
    email: '',
    password: '',
  });

  const [errors, setErrors] = useState<Partial<Record<keyof RegisterFormValues, string>>>({});
  const [serverError, setServerError] = useState<{ title: string; detail?: string } | null>(null);
  const [showPassword, setShowPassword] = useState(false);

  const mutation = useMutation({
    mutationFn: async (data: RegisterFormValues) => {
      return apiClient<void>('/api/v1/auth/register', {
        method: 'POST',
        body: {
          email: data.email.trim(),
          password: data.password,
          businessName: data.businessName.trim(),
        },
      });
    },
    onSuccess: () => {
      if (onSuccess) {
        onSuccess();
      } else {
        router.push('/login?registered=true');
      }
    },
    onError: (error: unknown) => {
      if (error instanceof ApiClientError) {
        const problem = error.problemDetails;
        if (error.status === 400 && problem?.errors) {
          const fieldErrors: Partial<Record<keyof RegisterFormValues, string>> = {};
          if (problem.errors.email && problem.errors.email.length > 0) {
            fieldErrors.email = problem.errors.email[0];
          }
          if (problem.errors.businessName && problem.errors.businessName.length > 0) {
            fieldErrors.businessName = problem.errors.businessName[0];
          }
          if (problem.errors.password && problem.errors.password.length > 0) {
            fieldErrors.password = problem.errors.password[0];
          }
          setErrors(fieldErrors);

          const bannerDetail =
            (problem.errors.email && problem.errors.email[0]) ||
            problem.detail ||
            'Please correct the highlighted errors and try again.';

          setServerError({
            title: problem.title || 'Unable to create account',
            detail: bannerDetail,
          });
          return;
        }

        if (error.status === 429) {
          setServerError({
            title: 'Too many requests',
            detail: 'You have exceeded the registration limit. Please try again later.',
          });
          return;
        }

        setServerError({
          title: problem?.title || 'Unable to create account',
          detail: problem?.detail || error.message || 'An unexpected error occurred.',
        });
      } else {
        setServerError({
          title: 'Unable to create account',
          detail: error instanceof Error ? error.message : 'An unexpected error occurred.',
        });
      }
    },
  });

  const handleChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const { name, value } = e.target;
    setFormData((prev) => ({
      ...prev,
      [name]: value,
    }));

    if (errors[name as keyof RegisterFormValues]) {
      setErrors((prev) => ({
        ...prev,
        [name]: undefined,
      }));
    }
  };

  const handleSubmit = (e: React.FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setServerError(null);

    const result = registerSchema.safeParse(formData);

    if (!result.success) {
      const fieldErrors: Partial<Record<keyof RegisterFormValues, string>> = {};
      for (const issue of result.error.issues) {
        const fieldName = issue.path[0] as keyof RegisterFormValues;
        if (!fieldErrors[fieldName]) {
          fieldErrors[fieldName] = issue.message;
        }
      }
      setErrors(fieldErrors);
      return;
    }

    setErrors({});
    mutation.mutate(result.data);
  };

  return (
    <div className={`w-full ${className}`}>
      {/* Dynamic RFC 7807 Error Alert Banner */}
      {serverError && (
        <div
          role="alert"
          aria-live="polite"
          data-testid="registration-error-banner"
          className="mb-6 w-full rounded-lg bg-status-cancelled-bg border border-status-cancelled-border p-4 flex items-start gap-3 shadow-xs transition-all text-status-cancelled-text"
        >
          <svg
            className="w-5 h-5 shrink-0 mt-0.5"
            viewBox="0 0 20 20"
            fill="currentColor"
            aria-hidden="true"
          >
            <path
              fillRule="evenodd"
              d="M18 10a8 8 0 11-16 0 8 8 0 0116 0zm-8-5a.75.75 0 01.75.75v4.5a.75.75 0 01-1.5 0v-4.5A.75.75 0 0110 5zm0 10a1 1 0 100-2 1 1 0 000 2z"
              clipRule="evenodd"
            />
          </svg>
          <div className="flex-1 min-w-0">
            <p className="text-sm font-semibold">{serverError.title}</p>
            {serverError.detail && (
              <p className="text-xs text-status-cancelled-text/90 mt-1">
                {serverError.detail}
              </p>
            )}
          </div>
          <button
            type="button"
            aria-label="Close message"
            onClick={() => setServerError(null)}
            className="text-status-cancelled-text/80 hover:text-status-cancelled-text p-1 transition-colors rounded focus:outline-none focus:ring-1 focus:ring-status-cancelled"
          >
            <svg className="w-4 h-4" viewBox="0 0 20 20" fill="currentColor" aria-hidden="true">
              <path d="M6.28 5.22a.75.75 0 00-1.06 1.06L8.94 10l-3.72 3.72a.75.75 0 101.06 1.06L10 11.06l3.72 3.72a.75.75 0 101.06-1.06L11.06 10l3.72-3.72a.75.75 0 00-1.06-1.06L10 8.94 6.28 5.22z" />
            </svg>
          </button>
        </div>
      )}

      {/* Main Registration Card */}
      <div className="w-full bg-surface rounded-xl p-6 sm:p-8 shadow-xs border border-border">
        {/* Header Branding & Identification */}
        <div className="flex flex-col items-center text-center mb-6">
          <div className="h-10 w-10 rounded-lg bg-primary text-white flex items-center justify-center font-bold text-lg shadow-xs select-none mb-3">
            <svg
              className="w-6 h-6 text-white"
              viewBox="0 0 24 24"
              fill="none"
              stroke="currentColor"
              strokeWidth="2.5"
              strokeLinecap="round"
              strokeLinejoin="round"
              aria-hidden="true"
            >
              <path d="M4 19.5v-15A2.5 2.5 0 0 1 6.5 2H20v20H6.5a2.5 2.5 0 0 1-2.5-2.5Z" />
              <path d="M6 6h10" />
              <path d="M6 10h10" />
              <path d="m9 16 2 2 4-4" />
            </svg>
          </div>
          <div className="inline-flex items-center gap-1.5 px-3 py-1 rounded-full bg-surface-secondary text-primary text-xs font-medium mb-2 border border-border">
            <span className="w-1.5 h-1.5 rounded-full bg-primary inline-block"></span>
            <span>Business Owner Portal</span>
          </div>
          <h1 className="text-2xl font-bold tracking-tight text-text-primary">
            Create your BookFlow account
          </h1>
          <p className="text-sm text-text-secondary mt-1.5 max-w-sm">
            Set up your business workspace and start managing appointments and customers.
          </p>
        </div>

        {/* Form: Strictly 3 inputs */}
        <form onSubmit={handleSubmit} noValidate className="flex flex-col gap-4">
          {/* Field 1: Business Name */}
          <InputField
            id="business_name"
            name="businessName"
            label="Business Name"
            placeholder="e.g., Vance Hair Studio, Apex Tutoring"
            helperText="This name will appear on your public booking page."
            value={formData.businessName}
            onChange={handleChange}
            error={errors.businessName}
            required
            disabled={mutation.isPending}
            autoComplete="organization"
          />

          {/* Field 2: Owner Email */}
          <InputField
            id="owner_email"
            name="email"
            type="email"
            label="Owner Email"
            placeholder="owner@example.com"
            value={formData.email}
            onChange={handleChange}
            error={errors.email}
            required
            disabled={mutation.isPending}
            autoComplete="email"
          />

          {/* Field 3: Password */}
          <div className="relative">
            <InputField
              id="account_password"
              name="password"
              type={showPassword ? 'text' : 'password'}
              label="Password"
              placeholder="••••••••••••"
              value={formData.password}
              onChange={handleChange}
              error={errors.password}
              required
              disabled={mutation.isPending}
              autoComplete="new-password"
            />
            <button
              type="button"
              aria-label={showPassword ? 'Hide password' : 'Show password'}
              onClick={() => setShowPassword((prev) => !prev)}
              disabled={mutation.isPending}
              className="absolute right-2.5 top-[34px] p-1 text-text-muted hover:text-text-primary focus:outline-none transition-colors rounded"
            >
              {showPassword ? (
                <svg className="w-5 h-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M17.94 17.94A10.07 10.07 0 0 1 12 20c-7 0-11-8-11-8a18.45 18.45 0 0 1 5.06-5.94M9.9 4.24A9.12 9.12 0 0 1 12 4c7 0 11 8 11 8a18.5 18.5 0 0 1-2.16 3.19m-6.72-1.07a3 3 0 1 1-4.24-4.24" />
                  <line x1="1" y1="1" x2="23" y2="23" />
                </svg>
              ) : (
                <svg className="w-5 h-5" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
                  <path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z" />
                  <circle cx="12" cy="12" r="3" />
                </svg>
              )}
            </button>
          </div>

          {/* Primary CTA Submit Button */}
          <div className="pt-2 flex flex-col gap-4">
            <Button
              type="submit"
              variant="primary"
              fullWidth
              loading={mutation.isPending}
              disabled={mutation.isPending}
              id="submit-cta"
            >
              {mutation.isPending ? 'Creating Account...' : 'Create Account'}
            </Button>

            {/* Direct Secondary Navigation Link */}
            <div className="text-center text-xs text-text-secondary">
              <span>Already have an account?</span>{' '}
              <Link
                href="/login"
                className="text-primary hover:text-primary-hover font-semibold transition-colors"
              >
                Sign In
              </Link>
            </div>
          </div>
        </form>
      </div>
    </div>
  );
}

export default RegisterForm;

