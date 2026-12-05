'use client';

import React, { useState } from 'react';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useRouter } from 'next/navigation';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';
import {
  changeCurrentPassword,
  clearAuthenticatedClientState,
  useCurrentUser,
  useLogout,
  type AuthenticatedUser,
} from '@/lib/auth';
import { ApiClientError } from '@/lib/api-client';
import {
  changePasswordSchema,
  type ChangePasswordFormValues,
} from '@/lib/validations/auth';

const emptyPasswordForm: ChangePasswordFormValues = {
  currentPassword: '',
  newPassword: '',
  confirmPassword: '',
};

type PasswordFieldName = keyof ChangePasswordFormValues;
type FieldErrors = Partial<Record<PasswordFieldName, string>>;

function AlertBanner({
  title,
  children,
  tone = 'error',
}: {
  title?: string;
  children: React.ReactNode;
  tone?: 'error' | 'success';
}) {
  const classes =
    tone === 'success'
      ? 'border-emerald-200 bg-emerald-50 text-emerald-800'
      : 'border-status-cancelled-border bg-status-cancelled-bg text-status-cancelled-text';

  return (
    <div role={tone === 'error' ? 'alert' : 'status'} className={`rounded-lg border p-3 text-sm ${classes}`}>
      {title && <p className="font-semibold">{title}</p>}
      <p className={title ? 'mt-0.5' : undefined}>{children}</p>
    </div>
  );
}

function getApiFieldErrors(error: unknown): FieldErrors {
  if (!(error instanceof ApiClientError)) return {};

  const errors = error.problemDetails?.errors;
  if (!errors) return {};

  return Object.fromEntries(
    Object.entries(errors).map(([key, messages]) => [
      key.charAt(0).toLowerCase() + key.slice(1),
      messages[0] ?? 'Please check this field.',
    ])
  ) as FieldErrors;
}

function getApiErrorMessage(error: unknown, fallback: string) {
  if (!(error instanceof ApiClientError)) return fallback;

  if (error.status === 401) {
    return 'Your session is no longer valid. Please sign in again.';
  }

  if (error.status === 403) {
    return 'This action is not available for your account.';
  }

  return error.problemDetails?.detail || error.message || fallback;
}

function PasswordField({
  name,
  label,
  value,
  error,
  disabled,
  autoComplete,
  onChange,
  visible,
  onToggleVisibility,
}: {
  name: PasswordFieldName;
  label: string;
  value: string;
  error?: string;
  disabled: boolean;
  autoComplete: 'current-password' | 'new-password';
  onChange: (value: string) => void;
  visible: boolean;
  onToggleVisibility: () => void;
}) {
  const id = `account-${name}`;

  return (
    <div className="relative">
      <InputField
        id={id}
        label={label}
        type={visible ? 'text' : 'password'}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        error={error}
        required
        disabled={disabled}
        autoComplete={autoComplete}
        className="pr-12"
      />
      <button
        type="button"
        className="absolute right-1 top-6 flex min-h-10 min-w-10 items-center justify-center rounded-md text-text-secondary hover:text-text-primary focus:outline-none focus:ring-2 focus:ring-primary"
        aria-label={visible ? `Hide ${label.toLowerCase()}` : `Show ${label.toLowerCase()}`}
        aria-pressed={visible}
        onClick={onToggleVisibility}
        disabled={disabled}
      >
        {visible ? 'Hide' : 'Show'}
      </button>
    </div>
  );
}

function mapValidationErrors(issues: { path: PropertyKey[]; message: string }[]): FieldErrors {
  const errors: FieldErrors = {};
  for (const issue of issues) {
    const field = issue.path[0] as PasswordFieldName | undefined;
    if (field && !errors[field]) errors[field] = issue.message;
  }
  return errors;
}

export function AccountDetailsCard({ user }: { user?: AuthenticatedUser }) {
  const currentUser = useCurrentUser();
  const account = user ?? currentUser.data;

  if (!user && currentUser.isPending) {
    return (
      <section aria-label="Loading account details" className="animate-pulse rounded-xl bg-surface p-6 shadow-xs sm:p-8">
        <div className="h-5 w-48 rounded bg-surface-tertiary" />
        <div className="mt-2 h-4 w-80 max-w-full rounded bg-surface-secondary" />
        <div className="mt-6 h-20 rounded-xl bg-surface-secondary" />
      </section>
    );
  }

  if (!user && (currentUser.isError || !account)) {
    return (
      <section className="rounded-xl bg-surface p-6 shadow-xs sm:p-8">
        <AlertBanner title="Unable to load account details">
          {getApiErrorMessage(currentUser.error, 'We could not retrieve your account email.')}
        </AlertBanner>
        <Button className="mt-4" variant="secondary" onClick={() => currentUser.refetch()}>
          Try again
        </Button>
      </section>
    );
  }

  return (
    <section className="rounded-xl bg-surface p-6 shadow-xs sm:p-8">
      <div className="border-b border-border pb-4">
        <h2 className="text-base font-semibold text-text-primary">Account Information</h2>
        <p className="mt-1 text-xs text-text-secondary">
          The primary email address associated with your BookFlow business owner account.
        </p>
      </div>
      <div className="mt-5 rounded-xl bg-surface-secondary p-4 sm:p-5">
        <InputField
          id="account-email"
          label="Owner email address"
          type="email"
          value={account?.email ?? ''}
          readOnly
          aria-readonly="true"
          helperText="This read-only email is used to sign in to your Owner portal."
          className="cursor-not-allowed bg-surface-secondary"
        />
      </div>
    </section>
  );
}

export function PasswordChangeForm({ onPasswordChanged }: { onPasswordChanged?: () => void } = {}) {
  const [form, setForm] = useState<ChangePasswordFormValues>(emptyPasswordForm);
  const [errors, setErrors] = useState<FieldErrors>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [success, setSuccess] = useState(false);
  const [visible, setVisible] = useState<Record<PasswordFieldName, boolean>>({
    currentPassword: false,
    newPassword: false,
    confirmPassword: false,
  });

  const mutation = useMutation<void, ApiClientError, ChangePasswordFormValues>({
    mutationFn: (values) =>
      changeCurrentPassword({
        currentPassword: values.currentPassword,
        newPassword: values.newPassword,
      }),
    onSuccess: () => {
      setForm(emptyPasswordForm);
      setErrors({});
      setServerError(null);
      setVisible({ currentPassword: false, newPassword: false, confirmPassword: false });
      setSuccess(true);
      onPasswordChanged?.();
    },
    onError: (error) => {
      setErrors(getApiFieldErrors(error));
      setServerError(getApiErrorMessage(error, 'We could not change your password. Please try again.'));
      setSuccess(false);
    },
  });

  const handleChange = (field: PasswordFieldName, value: string) => {
    setForm((current) => ({ ...current, [field]: value }));
    setErrors((current) => ({ ...current, [field]: undefined }));
    setServerError(null);
    setSuccess(false);
  };

  const handleSubmit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (mutation.isPending) return;
    setServerError(null);
    setSuccess(false);

    const result = changePasswordSchema.safeParse(form);
    if (!result.success) {
      setErrors(mapValidationErrors(result.error.issues));
      return;
    }

    setErrors({});
    mutation.mutate(result.data);
  };

  return (
    <section className="rounded-xl bg-surface p-6 shadow-xs sm:p-8">
      <div className="border-b border-border pb-4">
        <h2 className="text-base font-semibold text-text-primary">Password &amp; Security</h2>
        <p className="mt-1 text-xs text-text-secondary">
          Update your password to help keep your BookFlow account secure.
        </p>
      </div>

      {serverError && (
        <div className="mt-5">
          <AlertBanner title="Password could not be changed">{serverError}</AlertBanner>
        </div>
      )}
      {success && (
        <div className="mt-5">
          <AlertBanner title="Password updated successfully" tone="success">
            Your password has been changed. Your current session has ended for security, so please sign in again.
          </AlertBanner>
        </div>
      )}

      <form className="mt-5 space-y-5" noValidate onSubmit={handleSubmit} aria-label="Change password">
        <PasswordField
          name="currentPassword"
          label="Current password"
          value={form.currentPassword}
          error={errors.currentPassword}
          disabled={mutation.isPending}
          autoComplete="current-password"
          onChange={(value) => handleChange('currentPassword', value)}
          visible={visible.currentPassword}
          onToggleVisibility={() => setVisible((current) => ({ ...current, currentPassword: !current.currentPassword }))}
        />
        <PasswordField
          name="newPassword"
          label="New password"
          value={form.newPassword}
          error={errors.newPassword}
          disabled={mutation.isPending}
          autoComplete="new-password"
          onChange={(value) => handleChange('newPassword', value)}
          visible={visible.newPassword}
          onToggleVisibility={() => setVisible((current) => ({ ...current, newPassword: !current.newPassword }))}
        />
        <PasswordField
          name="confirmPassword"
          label="Confirm new password"
          value={form.confirmPassword}
          error={errors.confirmPassword}
          disabled={mutation.isPending}
          autoComplete="new-password"
          onChange={(value) => handleChange('confirmPassword', value)}
          visible={visible.confirmPassword}
          onToggleVisibility={() => setVisible((current) => ({ ...current, confirmPassword: !current.confirmPassword }))}
        />

        <div className="rounded-lg bg-surface-secondary p-4 text-xs text-text-secondary">
          <p className="font-medium text-text-primary">Password requirements</p>
          <p className="mt-1">At least 6 characters with an uppercase letter, lowercase letter, digit, and special character.</p>
        </div>

        <div className="flex justify-end border-t border-border pt-5">
          <Button type="submit" loading={mutation.isPending} disabled={mutation.isPending}>
            {mutation.isPending ? 'Updating password…' : 'Update password'}
          </Button>
        </div>
      </form>
    </section>
  );
}

function SessionManagementCard({
  onLogout,
  isPending,
}: {
  onLogout: () => void;
  isPending: boolean;
}) {
  return (
    <section className="rounded-xl bg-surface p-6 shadow-xs sm:p-8">
      <div className="border-b border-border pb-4">
        <h2 className="text-base font-semibold text-text-primary">Session Management</h2>
        <p className="mt-1 text-xs text-text-secondary">Current authenticated access to this device and session state.</p>
      </div>
      <div className="mt-5 flex flex-col gap-4 rounded-xl bg-surface-secondary p-4 sm:flex-row sm:items-center sm:justify-between sm:p-5">
        <div className="flex min-w-0 items-start gap-3">
          <div className="flex h-11 w-11 shrink-0 items-center justify-center rounded-lg bg-surface text-primary shadow-xs" aria-hidden="true">
            <span className="text-lg">⌁</span>
          </div>
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <span className="text-sm font-semibold text-text-primary">Current session</span>
              <span className="inline-flex items-center gap-1.5 rounded-full bg-emerald-100 px-2 py-0.5 text-[11px] font-semibold text-emerald-700">
                <span className="h-1.5 w-1.5 rounded-full bg-emerald-500" aria-hidden="true" />
                Active now
              </span>
            </div>
            <p className="mt-1 text-xs text-text-secondary">This browser session is protected by an encrypted HTTP-only cookie.</p>
          </div>
        </div>
        <Button variant="destructive" onClick={onLogout} loading={isPending} disabled={isPending}>
          {isPending ? 'Logging out…' : 'Log out of account'}
        </Button>
      </div>
    </section>
  );
}

export function AccountSecurityScreen() {
  const router = useRouter();
  const queryClient = useQueryClient();
  const logout = useLogout();
  const [logoutError, setLogoutError] = useState<string | null>(null);

  const handleLogout = () => {
    if (logout.isPending) return;
    setLogoutError(null);
    logout.mutate(undefined, {
      onSuccess: () => router.replace('/login'),
      onError: (error) => {
        if (error.status === 401) {
          router.replace('/login');
          return;
        }
        setLogoutError(getApiErrorMessage(error, 'We could not log you out. Please try again.'));
      },
    });
  };

  const handlePasswordChanged = () => {
    void clearAuthenticatedClientState(queryClient).then(() => {
      router.replace('/login?passwordChanged=1');
    });
  };

  return (
    <div className="space-y-6">
      <div>
        <div className="mb-2 flex items-center gap-2 text-xs text-text-muted" aria-label="Breadcrumb">
          <span>Portal</span>
          <span aria-hidden="true">/</span>
          <span className="text-text-secondary">Account &amp; Security</span>
        </div>
        <h1 className="text-2xl font-bold tracking-tight text-text-primary">Account &amp; Security</h1>
        <p className="mt-1 text-sm text-text-secondary">Manage your owner account email, password, and current session.</p>
      </div>

      {logoutError && <AlertBanner title="Logout was not completed">{logoutError}</AlertBanner>}

      <AccountDetailsCard />
      <PasswordChangeForm onPasswordChanged={handlePasswordChanged} />
      <SessionManagementCard onLogout={handleLogout} isPending={logout.isPending} />
    </div>
  );
}

