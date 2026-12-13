import { useEffect, useRef, useState, type FormEvent } from 'react';
import { Button } from '@/components/ui/button';
import { InputField } from '@/components/ui/input-field';
import { regions, countryName } from '@/components/public-booking/customer-info-form';
import { customerInfoSchema } from '@/lib/validations/customer-info';
import { z } from 'zod';
import type { ContactChanges, CustomerDossier } from '@/lib/customers';

export function CustomerContactEditModal({ customer, disabled, pending, error, onSave, onClose }: {
  customer: CustomerDossier; disabled: boolean; pending: boolean; error: string | null;
  onSave: (changes: ContactChanges) => void; onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const [baseline] = useState(customer);
  const [value, setValue] = useState({ fullName: customer.name, phone: customer.normalizedPhone, phoneRegion: '', email: customer.email ?? '' });
  const [validation, setValidation] = useState<Record<string, string>>({});
  const dirty = value.fullName !== baseline.name || value.phone !== baseline.normalizedPhone || value.email !== (baseline.email ?? '') || !!value.phoneRegion;
  const close = () => { if (!pending && (!dirty || window.confirm('Discard unsaved contact changes?'))) onClose(); };
  useEffect(() => {
    const trigger = document.activeElement as HTMLElement | null;
    const element = dialog.current!; element.showModal();
    return () => { element.close(); if (trigger?.isConnected) trigger.focus(); };
  }, []);
  useEffect(() => {
    const prevent = (event: BeforeUnloadEvent) => { if (dirty || pending) { event.preventDefault(); event.returnValue = ''; } };
    window.addEventListener('beforeunload', prevent);
    return () => window.removeEventListener('beforeunload', prevent);
  }, [dirty, pending]);
  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (disabled || pending || !dirty) return;
    // Reuse intake field rules, allowing an explicitly absent region for CRM.
    const schema = customerInfoSchema.extend({ phoneRegion: customerInfoSchema.shape.phoneRegion.or(z.literal('')) });
    const parsed = schema.safeParse(value);
    if (!parsed.success) {
      setValidation(Object.fromEntries(parsed.error.issues.map(issue => [String(issue.path[0]), issue.message]))); return;
    }
    setValidation({});
    onSave({ ...(value.fullName !== baseline.name ? { name: parsed.data.fullName } : {}),
      ...(value.email !== (baseline.email ?? '') ? { email: parsed.data.email || null } : {}),
      ...(value.phone !== baseline.normalizedPhone ? { phone: parsed.data.phone, ...(value.phoneRegion ? { phoneRegion: value.phoneRegion } : {}) } : {}) });
  };
  return <dialog ref={dialog} aria-labelledby="edit-contact-title" onCancel={event => { event.preventDefault(); close(); }}
    className="fixed inset-0 m-auto max-h-[90dvh] w-[calc(100%_-_2rem)] max-w-lg overflow-y-auto rounded-xl border border-border bg-surface p-4 text-text-primary shadow-xl backdrop:bg-slate-900/50 sm:p-6">
    <h2 id="edit-contact-title" className="text-lg font-semibold">Edit contact information</h2>
    <form onSubmit={submit} noValidate className="mt-4 space-y-4">
      {error && <p role="alert" className="rounded-lg border border-status-cancelled-border bg-status-cancelled-bg p-3 text-sm text-status-cancelled-text">{error}</p>}
      <InputField label="Full Name" required maxLength={100} value={value.fullName} error={validation.fullName} disabled={pending} onChange={event => setValue({ ...value, fullName: event.target.value })} />
      <InputField label="Phone Number" type="tel" required value={value.phone} error={validation.phone} disabled={pending} onChange={event => setValue({ ...value, phone: event.target.value })} />
      <label className="block text-sm">Country or region for phone number (optional)
        <select value={value.phoneRegion} disabled={pending} onChange={event => setValue({ ...value, phoneRegion: event.target.value })} className="mt-2 min-h-11 w-full rounded-lg border border-border bg-surface px-2">
          <option value="">No region selected</option>{regions.map(code => <option key={code} value={code}>{countryName(code)} ({code})</option>)}
        </select>
      </label>
      <p className="text-xs text-text-secondary">Choose a region only for a changed local number. No default is inferred. An unchanged phone keeps its stored identity.</p>
      <InputField label="Email" type="email" optional maxLength={256} value={value.email} error={validation.email} disabled={pending} onChange={event => setValue({ ...value, email: event.target.value })} helperText="Leave empty to clear the email address." />
      <div className="flex flex-wrap justify-end gap-3"><Button type="button" variant="secondary" disabled={pending} onClick={close}>Cancel</Button><Button type="submit" disabled={disabled || !dirty} loading={pending}>Save contact</Button></div>
    </form>
  </dialog>;
}
