'use client';

/* eslint-disable @next/next/no-img-element */

import React, { useEffect, useMemo, useState } from 'react';
import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useQueryClient } from '@tanstack/react-query';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';
import { Modal } from '@/components/ui/modal';
import {
  businessProfileSchema,
  formValuesToRequest,
  getApiFieldErrors,
  getInitials,
  getPublicBookingUrl,
  profileToFormValues,
  useBusinessProfile,
  useUpdateBusinessProfile,
  type BusinessProfileFormValues,
} from '@/lib/business-profile';
import { ApiClientError } from '@/lib/api-client';

function AlertBanner({ children, tone = 'error' }: { children: React.ReactNode; tone?: 'error' | 'info' }) {
  const classes = tone === 'info'
    ? 'bg-primary-subtle border-primary/20 text-primary'
    : 'bg-status-cancelled-bg border-status-cancelled-border text-status-cancelled-text';

  return (
    <div role={tone === 'error' ? 'alert' : 'status'} className={`rounded-lg border p-3 text-sm ${classes}`}>
      {children}
    </div>
  );
}

function Toast({ message, tone = 'success' }: { message: string; tone?: 'success' | 'error' }) {
  return (
    <div
      role="status"
      aria-live="polite"
      className={`fixed bottom-5 right-5 z-50 rounded-lg border px-4 py-3 text-sm font-medium shadow-lg ${
        tone === 'success'
          ? 'border-emerald-200 bg-emerald-50 text-emerald-800'
          : 'border-status-cancelled-border bg-status-cancelled-bg text-status-cancelled-text'
      }`}
    >
      {message}
    </div>
  );
}

function PageHeader({ edit = false }: { edit?: boolean }) {
  return (
    <div className="mb-6 flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
      <div>
        <div className="mb-2 flex items-center gap-2 text-xs text-text-muted">
          <Link href="/portal" className="hover:text-text-primary">Portal</Link>
          <span aria-hidden="true">›</span>
          <Link href="/portal/profile" className="hover:text-text-primary">Business Profile</Link>
          {edit && <><span aria-hidden="true">›</span><span className="font-medium text-text-primary">Edit Profile</span></>}
        </div>
        <h1 className="text-2xl font-bold tracking-tight text-text-primary sm:text-3xl">
          {edit ? 'Edit Business Profile' : 'Business Profile'}
        </h1>
        <p className="mt-1 text-sm text-text-secondary">
          {edit
            ? 'Update the information customers see about your business.'
            : 'Manage the information customers see about your business.'}
        </p>
      </div>
      {edit ? (
        <Link href="/portal/profile" className="inline-flex min-h-[44px] items-center justify-center rounded-lg border border-border bg-surface px-4 py-2 text-sm font-medium text-text-secondary hover:bg-surface-secondary">
          ← Back to Business Profile
        </Link>
      ) : (
        <div className="flex flex-wrap gap-3">
          <Link href="/portal/profile/edit" className="inline-flex min-h-[44px] items-center justify-center rounded-lg bg-primary px-4 py-2 text-sm font-semibold text-white shadow-xs hover:bg-primary-hover">
            Edit Profile
          </Link>
        </div>
      )}
    </div>
  );
}

function ProfileSkeleton() {
  return (
    <div aria-busy="true" aria-label="Loading business profile" className="animate-pulse space-y-6">
      <div className="h-24 rounded-xl bg-surface-tertiary" />
      <div className="grid gap-6 lg:grid-cols-[minmax(0,1.6fr)_minmax(280px,1fr)]">
        <div className="h-80 rounded-xl bg-surface-tertiary" />
        <div className="space-y-6"><div className="h-40 rounded-xl bg-surface-tertiary" /><div className="h-48 rounded-xl bg-surface-tertiary" /></div>
      </div>
    </div>
  );
}

function InfoTile({ label, value, wide = false }: { label: string; value: string; wide?: boolean }) {
  return (
    <div className={`${wide ? 'sm:col-span-2' : ''} rounded-lg bg-primary-subtle p-4`}>
      <p className="text-[11px] font-semibold uppercase tracking-wide text-text-secondary">{label}</p>
      <p className="mt-1 break-words text-sm font-semibold text-text-primary">{value || 'Not provided'}</p>
    </div>
  );
}

export function BusinessProfileOverview() {
  const { data: profile, isPending, isError, error, refetch } = useBusinessProfile();
  const [toast, setToast] = useState<{ message: string; tone: 'success' | 'error' } | null>(null);
  const publicUrl = profile ? getPublicBookingUrl(profile.slug) : null;

  if (isPending) return <><PageHeader /><ProfileSkeleton /></>;

  if (isError || !profile) {
    return (
      <>
        <PageHeader />
        <AlertBanner>
          <p className="font-semibold">Unable to load your business profile.</p>
          <p className="mt-1 text-xs">{error?.message || 'Please try again.'}</p>
          <button type="button" onClick={() => refetch()} className="mt-3 font-semibold underline">Try again</button>
        </AlertBanner>
      </>
    );
  }

  const copyLink = async () => {
    if (!publicUrl) {
      setToast({ message: 'The public link is unavailable until a valid app origin is configured.', tone: 'error' });
      return;
    }

    try {
      if (!navigator.clipboard?.writeText) throw new Error('Clipboard access is unavailable.');
      await navigator.clipboard.writeText(publicUrl);
      setToast({ message: 'Public booking link copied.', tone: 'success' });
    } catch {
      setToast({ message: 'Could not copy the public link. Check clipboard permissions and try again.', tone: 'error' });
    }
  };

  return (
    <div className="space-y-6">
      <PageHeader />

      <section className="rounded-xl border border-border bg-surface p-6 shadow-xs sm:p-8">
        <div className="flex flex-col gap-5 sm:flex-row sm:items-center">
          <div className="flex h-20 w-20 shrink-0 items-center justify-center overflow-hidden rounded-xl bg-slate-800 text-2xl font-bold text-white">
            {profile.logoUrl ? <img src={profile.logoUrl} alt={`${profile.name} logo`} className="h-full w-full object-cover" /> : getInitials(profile.name)}
          </div>
          <div className="min-w-0">
            <div className="flex flex-wrap items-center gap-2">
              <h2 className="text-xl font-bold text-text-primary">{profile.name}</h2>
              <span className="rounded-full bg-emerald-100 px-2.5 py-1 text-xs font-semibold text-emerald-700">Active profile</span>
            </div>
            <p className="mt-2 text-sm text-text-secondary">/{profile.slug}</p>
          </div>
        </div>
      </section>

      <div className="grid gap-6 lg:grid-cols-[minmax(0,1.6fr)_minmax(280px,1fr)]">
        <section className="rounded-xl border border-border bg-surface p-6 shadow-xs sm:p-7">
          <h2 className="text-base font-semibold text-text-primary">Business Information</h2>
          <p className="mt-1 text-xs text-text-secondary">Identity and settings returned by the business profile API.</p>
          <div className="mt-6 grid gap-4 sm:grid-cols-2">
            <InfoTile label="Public business name" value={profile.name} />
            <InfoTile label="Public URL slug" value={profile.slug} />
            <InfoTile label="Time zone" value={profile.timeZoneId} />
            <InfoTile label="Currency" value={`${profile.currencySymbol} ${profile.currencyCode}`} />
            <InfoTile label="Category" value={profile.category ?? ''} />
            <InfoTile label="Business phone" value={profile.phone ?? ''} />
            <InfoTile label="Business contact email" value={profile.email ?? ''} />
            <InfoTile label="Address" value={profile.address ?? ''} wide />
          </div>
        </section>

        <div className="space-y-6">
          <section className="rounded-xl border border-border bg-surface p-6 shadow-xs">
            <div className="flex items-center justify-between gap-3">
              <h2 className="text-base font-semibold text-text-primary">About the Business</h2>
              <span className="text-xs text-text-muted">Public bio</span>
            </div>
            <p className="mt-4 whitespace-pre-wrap text-sm leading-6 text-text-secondary">{profile.bio || 'No public bio has been added yet.'}</p>
          </section>

          <section className="rounded-xl border border-border bg-surface p-6 shadow-xs">
            <div className="flex items-center justify-between gap-3">
              <h2 className="text-base font-semibold text-text-primary">Public Booking Link</h2>
              <span className="rounded-full bg-emerald-100 px-2.5 py-1 text-xs font-semibold text-emerald-700">Live</span>
            </div>
            <p className="mt-2 text-xs text-text-secondary">Share this link with customers to accept appointments.</p>
            <div className="mt-4 flex items-center gap-2 rounded-lg border border-border bg-primary-subtle p-2">
              <span className="min-w-0 flex-1 truncate px-2 text-xs font-semibold text-primary" title={publicUrl ?? undefined}>
                {publicUrl ?? 'Public link unavailable'}
              </span>
              <button type="button" onClick={copyLink} disabled={!publicUrl} className="min-h-[40px] rounded-md bg-surface px-3 text-xs font-semibold text-primary shadow-xs hover:bg-surface-secondary disabled:cursor-not-allowed disabled:opacity-50">Copy</button>
              {publicUrl && <a href={publicUrl} target="_blank" rel="noreferrer" aria-label="Open public booking preview" className="inline-flex min-h-[40px] min-w-[40px] items-center justify-center rounded-md bg-surface text-primary shadow-xs hover:bg-surface-secondary">↗</a>}
            </div>
          </section>
        </div>
      </div>
      {toast && <Toast message={toast.message} tone={toast.tone} />}
    </div>
  );
}

function formValuesEqual(left: BusinessProfileFormValues | null, right: BusinessProfileFormValues | null) {
  return JSON.stringify(left) === JSON.stringify(right);
}

export function BusinessProfileEdit() {
  const router = useRouter();
  const pathname = usePathname();
  const queryClient = useQueryClient();
  const { data: profile, isPending, isError, error, refetch } = useBusinessProfile();
  const mutation = useUpdateBusinessProfile(queryClient);
  const [form, setForm] = useState<BusinessProfileFormValues | null>(null);
  const [original, setOriginal] = useState<BusinessProfileFormValues | null>(null);
  const [errors, setErrors] = useState<Record<string, string>>({});
  const [serverError, setServerError] = useState<string | null>(null);
  const [toast, setToast] = useState<{ message: string; tone: 'success' | 'error' } | null>(null);
  const [confirmOpen, setConfirmOpen] = useState(false);
  const [pendingPath, setPendingPath] = useState<string | null>(null);

  /* The profile query is asynchronous; this effect intentionally hydrates local form state once data arrives. */
  /* eslint-disable react-hooks/set-state-in-effect */
  useEffect(() => {
    if (profile && !form) {
      const values = profileToFormValues(profile);
      setForm(values);
      setOriginal(values);
    }
  }, [profile, form]);
  /* eslint-enable react-hooks/set-state-in-effect */

  const isDirty = useMemo(() => Boolean(form && original && !formValuesEqual(form, original)), [form, original]);

  useEffect(() => {
    const beforeUnload = (event: BeforeUnloadEvent) => {
      if (!isDirty) return;
      event.preventDefault();
      event.returnValue = '';
    };
    window.addEventListener('beforeunload', beforeUnload);
    return () => window.removeEventListener('beforeunload', beforeUnload);
  }, [isDirty]);

  useEffect(() => {
    const interceptNavigation = (event: MouseEvent) => {
      if (!isDirty || event.defaultPrevented || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
      const target = event.target as HTMLElement | null;
      const anchor = target?.closest('a');
      if (!anchor || anchor.target === '_blank') return;
      const href = anchor.getAttribute('href');
      if (!href || href === pathname || href.startsWith('#') || href.startsWith('http')) return;
      event.preventDefault();
      setPendingPath(href);
      setConfirmOpen(true);
    };
    document.addEventListener('click', interceptNavigation, true);
    return () => document.removeEventListener('click', interceptNavigation, true);
  }, [isDirty, pathname]);

  if (isError || !profile) {
    return (
      <>
        <PageHeader edit />
        <AlertBanner>
          <p className="font-semibold">Unable to load your business profile.</p>
          <p className="mt-1 text-xs">{error?.message || 'Please try again.'}</p>
          <button type="button" onClick={() => refetch()} className="mt-3 font-semibold underline">Try again</button>
        </AlertBanner>
      </>
    );
  }

  if (isPending || !form) return <><PageHeader edit /><ProfileSkeleton /></>;

  const change = (field: keyof BusinessProfileFormValues, value: string) => {
    setForm((current) => {
      const base = current ?? original;
      return base ? { ...base, [field]: value } : current;
    });
    setErrors((current) => {
      const next = { ...current };
      delete next[field];
      return next;
    });
    setServerError(null);
  };

  const handleDiscard = () => {
    if (!isDirty) {
      router.push('/portal/profile');
      return;
    }
    setPendingPath('/portal/profile');
    setConfirmOpen(true);
  };

  const confirmDiscard = () => {
    if (original) setForm(original);
    setErrors({});
    setServerError(null);
    setConfirmOpen(false);
    const destination = pendingPath;
    setPendingPath(null);
    if (destination) router.push(destination);
  };

  const submit = (event: React.FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setServerError(null);
    const result = businessProfileSchema.safeParse(form);
    if (!result.success) {
      const fieldErrors: Record<string, string> = {};
      for (const issue of result.error.issues) {
        const field = String(issue.path[0] ?? 'form');
        if (!fieldErrors[field]) fieldErrors[field] = issue.message;
      }
      setErrors(fieldErrors);
      return;
    }

    setErrors({});
    mutation.mutate(formValuesToRequest(result.data), {
      onSuccess: (saved) => {
        const savedValues = profileToFormValues(saved);
        setForm(savedValues);
        setOriginal(savedValues);
        setToast({ message: 'Business profile saved successfully.', tone: 'success' });
      },
      onError: (mutationError) => {
        const fieldErrors = getApiFieldErrors(mutationError);
        setErrors(fieldErrors);
        if (mutationError instanceof ApiClientError && mutationError.status === 409) {
          setErrors((current) => ({ ...current, slug: 'That public slug is already in use.' }));
          setServerError('That public slug is already in use. Choose a different slug and try again.');
        } else {
          setServerError(mutationError.message || 'Unable to save the business profile.');
        }
      },
    });
  };

  return (
    <div className="space-y-6">
      <PageHeader edit />
      {serverError && <AlertBanner>{serverError}</AlertBanner>}
      <form onSubmit={submit} noValidate className="space-y-6">
        <section className="rounded-xl border border-border bg-surface p-6 shadow-xs sm:p-8">
          <div className="border-b border-border pb-4"><h2 className="text-base font-semibold text-text-primary">Business Identity</h2><p className="mt-1 text-xs text-text-secondary">Core name, public identity, and visual branding.</p></div>
          <div className="mt-5 grid gap-5 sm:grid-cols-2">
            <InputField id="profile-name" label="Public business name" maxLength={100} value={form.name} onChange={(event) => change('name', event.target.value)} error={errors.name} required disabled={mutation.isPending} />
            <InputField id="profile-slug" label="Public URL slug" maxLength={100} helperText="Lowercase letters, digits, and single hyphens only." value={form.slug} onChange={(event) => change('slug', event.target.value)} error={errors.slug} required disabled={mutation.isPending} />
            <InputField id="profile-logo-url" label="Logo URL" maxLength={2048} helperText="Optional absolute HTTP or HTTPS URL." value={form.logoUrl} onChange={(event) => change('logoUrl', event.target.value)} error={errors.logoUrl} optional disabled={mutation.isPending} />
            <InputField id="profile-time-zone" label="Time zone" helperText="Use an IANA identifier, for example Africa/Lagos." value={form.timeZoneId} onChange={(event) => change('timeZoneId', event.target.value)} error={errors.timeZoneId} required disabled={mutation.isPending} />
          </div>
        </section>

        <section className="rounded-xl border border-border bg-surface p-6 shadow-xs sm:p-8">
          <div className="border-b border-border pb-4"><h2 className="text-base font-semibold text-text-primary">Currency & Public Details</h2><p className="mt-1 text-xs text-text-secondary">Currency code and symbol are saved atomically with the profile.</p></div>
          <div className="mt-5 grid gap-5 sm:grid-cols-2">
            <InputField id="profile-currency-code" label="Currency code" placeholder="NGN" value={form.currencyCode} onChange={(event) => change('currencyCode', event.target.value)} error={errors.currencyCode} required disabled={mutation.isPending} />
            <InputField id="profile-currency-symbol" label="Currency symbol" placeholder="₦" value={form.currencySymbol} onChange={(event) => change('currencySymbol', event.target.value)} error={errors.currencySymbol} required disabled={mutation.isPending} />
          </div>
          <div className="mt-5">
            <label htmlFor="profile-bio" className="text-xs font-medium text-text-secondary">Public bio <span className="text-text-muted">({form.bio.length}/2,000)</span></label>
            <textarea id="profile-bio" value={form.bio} onChange={(event) => change('bio', event.target.value)} disabled={mutation.isPending} maxLength={2000} rows={6} className={`mt-1.5 min-h-32 w-full resize-y rounded-lg border bg-surface px-3 py-2 text-sm text-text-primary outline-none transition focus:border-border-focus focus:ring-2 focus:ring-primary/15 ${errors.bio ? 'border-status-cancelled-border' : 'border-border'}`} aria-invalid={errors.bio ? 'true' : undefined} />
            {errors.bio && <p className="mt-1.5 text-xs text-status-cancelled-text">{errors.bio}</p>}
          </div>
        </section>

        <section className="rounded-xl border border-border bg-surface p-6 shadow-xs sm:p-8">
          <div className="border-b border-border pb-4"><h2 className="text-base font-semibold text-text-primary">Customer-facing contact details</h2><p className="mt-1 text-xs text-text-secondary">Optional information customers can use to understand and contact your business.</p></div>
          <div className="mt-5 grid gap-5 sm:grid-cols-2">
            <InputField id="profile-category" label="Category" maxLength={100} placeholder="Barbershop" value={form.category} onChange={(event) => change('category', event.target.value)} error={errors.category} optional disabled={mutation.isPending} />
            <InputField id="profile-phone" label="Business phone" maxLength={32} placeholder="+234 801 234 5678" helperText="Use an international number with 7–15 digits." value={form.phone} onChange={(event) => change('phone', event.target.value)} error={errors.phone} optional disabled={mutation.isPending} />
            <InputField id="profile-email" label="Business contact email" maxLength={256} placeholder="contact@example.com" helperText="This is public business information, separate from your login email." value={form.email} onChange={(event) => change('email', event.target.value)} error={errors.email} optional disabled={mutation.isPending} />
            <InputField id="profile-address" label="Address" maxLength={500} placeholder="123 Example Street" value={form.address} onChange={(event) => change('address', event.target.value)} error={errors.address} optional disabled={mutation.isPending} />
          </div>
        </section>

        <div className="flex flex-col-reverse gap-3 rounded-xl border border-border bg-surface p-4 shadow-xs sm:flex-row sm:items-center sm:justify-end sm:p-5">
          <Button type="button" variant="secondary" onClick={handleDiscard} disabled={mutation.isPending}>Discard</Button>
          <Button type="submit" variant="primary" loading={mutation.isPending} disabled={mutation.isPending}>{mutation.isPending ? 'Saving…' : 'Save Changes'}</Button>
        </div>
      </form>

      <Modal isOpen={confirmOpen} onClose={() => setConfirmOpen(false)} title="Discard unsaved changes?" description="Your edits will be lost if you leave this page." footer={<><Button variant="secondary" onClick={() => setConfirmOpen(false)}>Continue editing</Button><Button variant="destructive" onClick={confirmDiscard}>Discard changes</Button></>}>
        <p>Continue editing to keep your changes, or discard them and return to the profile.</p>
      </Modal>
      {toast && <Toast message={toast.message} tone={toast.tone} />}
    </div>
  );
}
