'use client';

import { useEffect, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { Button } from '@/components/ui/button';
import { useLogout, type AuthenticatedUser } from '@/lib/auth';

export function AdminAccountDetailsCard({ user }: { user: AuthenticatedUser }) {
  return <section className="rounded-xl border border-border bg-surface p-5 sm:p-8">
    <h2 className="text-lg font-semibold">Account details</h2>
    <p className="mt-1 text-sm text-text-secondary">Your administrator account information.</p>
    <div className="mt-6 space-y-5">
      <div><label htmlFor="admin-email" className="block text-sm font-medium">Email address</label><input id="admin-email" type="email" readOnly value={user.email} className="mt-2 w-full rounded-lg border border-border bg-surface-secondary px-3 py-3 text-sm" /></div>
      <div><p className="text-sm font-medium">Role</p><p className="mt-2 text-sm">{user.role}</p></div>
      <div><p className="text-sm font-medium">Administrative privileges</p><p className="mt-2 text-sm text-text-secondary">Platform-wide administrative access, including business directory and aggregate platform metrics.</p></div>
    </div>
  </section>;
}

export function AdminLogoutSection() {
  const router = useRouter();
  const logout = useLogout();
  const [open, setOpen] = useState(false);
  const [error, setError] = useState(false);
  const submitting = useRef(false);
  const trigger = useRef<HTMLButtonElement>(null);
  const dialog = useRef<HTMLDivElement>(null);
  const cancel = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!open) return;
    cancel.current?.focus();
    function onKey(event: KeyboardEvent) {
      if (event.key === 'Escape' && !submitting.current) { setOpen(false); trigger.current?.focus(); }
      if (event.key === 'Tab') {
        const buttons = dialog.current?.querySelectorAll<HTMLButtonElement>('button:not(:disabled)');
        if (!buttons?.length) { event.preventDefault(); return; }
        const first = buttons[0], last = buttons[buttons.length - 1];
        if (event.shiftKey && document.activeElement === first) { event.preventDefault(); last.focus(); }
        else if (!event.shiftKey && document.activeElement === last) { event.preventDefault(); first.focus(); }
      }
    }
    document.addEventListener('keydown', onKey);
    return () => document.removeEventListener('keydown', onKey);
  }, [open]);
  function close() { if (!submitting.current) { setOpen(false); setError(false); trigger.current?.focus(); } }
  async function confirm() {
    if (submitting.current) return;
    submitting.current = true; setError(false);
    try { await logout.mutateAsync(); router.replace('/login'); }
    catch (err) { if (err && typeof err === 'object' && 'status' in err && err.status === 401) router.replace('/login'); else setError(true); }
    finally { submitting.current = false; }
  }
  return <section className="rounded-xl border border-border bg-surface p-5 sm:p-8">
    <h2 className="text-lg font-semibold">Session</h2><p className="mt-1 text-sm text-text-secondary">End your current administrator session on this browser.</p>
    <Button ref={trigger} variant="destructive" className="mt-5" onClick={() => { setError(false); setOpen(true); }}>Logout</Button>
    {open && <div className="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/60 p-4"><div ref={dialog} role="dialog" aria-modal="true" aria-labelledby="logout-title" aria-describedby="logout-description" className="w-full max-w-md rounded-xl bg-surface p-6 shadow-xl">
      <h2 id="logout-title" className="text-lg font-semibold">Log out?</h2><p id="logout-description" className="mt-2 text-sm text-text-secondary">Your current administrator session will end.</p>
      {error && <p role="alert" className="mt-4 text-sm text-status-cancelled-text">Logout was not completed. Please try again.</p>}
      <div className="mt-6 flex flex-col-reverse gap-3 sm:flex-row sm:justify-end"><Button ref={cancel} variant="secondary" disabled={logout.isPending} onClick={close}>Cancel</Button><Button variant="destructive" loading={logout.isPending} onClick={() => void confirm()}>{logout.isPending ? 'Logging out…' : 'Confirm logout'}</Button></div>
    </div></div>}
  </section>;
}
