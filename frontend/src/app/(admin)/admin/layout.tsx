'use client';

import { Suspense, useEffect, useRef, useState } from 'react';
import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { clearAuthenticatedClientState, fetchCurrentUser, useLogout } from '@/lib/auth';
import { ApiClientError } from '@/lib/api-client';
import { AdminIdentityContext } from '@/components/admin/admin-session';

export default function AdminPortalLayout({ children }: { children: React.ReactNode }) {
  return <Suspense fallback={<p role="status" className="p-6">Checking your session…</p>}><AdminPortalShell>{children}</AdminPortalShell></Suspense>;
}

function AdminPortalShell({ children }: { children: React.ReactNode }) {
  const router = useRouter();
  const pathname = usePathname();
  const cache = useQueryClient();
  const logout = useLogout();
  const [menuOpen, setMenuOpen] = useState(false);
  const menuButton = useRef<HTMLButtonElement>(null);
  const closeButton = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!menuOpen) return;
    closeButton.current?.focus();
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') { setMenuOpen(false); menuButton.current?.focus(); }
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [menuOpen]);
  const session = useQuery({ queryKey: ['admin-session'], queryFn: fetchCurrentUser, staleTime: 0, gcTime: 0, retry: false, refetchOnMount: 'always', refetchOnWindowFocus: true });
  const rejected = !session.isFetching && (session.isError || (session.data && session.data.role !== 'Admin'));
  useEffect(() => {
    if (rejected) void clearAuthenticatedClientState(cache).then(() => router.replace('/login?adminDenied=1'));
  }, [rejected, cache, router]);
  if (session.isFetching || !session.data || rejected || logout.isPending) return <p role="status" className="p-6">Checking your session…</p>;
  const user = session.data;
  async function signOut() {
    try { await logout.mutateAsync(); router.replace('/login'); }
    catch (error) { if (error instanceof ApiClientError && error.status === 401) router.replace('/login?adminDenied=1'); }
  }
  const links = [['Admin Dashboard', '/admin'], ['Businesses', '/admin/businesses'], ['Platform Usage', '/admin/usage'], ['Account & Security', '/admin/account']] as const;
  return <AdminIdentityContext.Provider value={user}>
    <div className="min-h-screen bg-background lg:flex">
      {menuOpen && <div className="fixed inset-0 z-40 bg-slate-900/60 lg:hidden" onClick={() => setMenuOpen(false)} aria-hidden="true" />}
      <aside className={`fixed inset-y-0 left-0 z-50 flex w-64 flex-col bg-slate-900 text-white transition-transform lg:visible lg:static lg:translate-x-0 ${menuOpen ? 'visible translate-x-0' : 'invisible -translate-x-full'}`}>
        <div className="flex h-16 items-center justify-between border-b border-slate-800 px-5"><div><strong>BookFlow</strong><p className="text-xs text-blue-400">Platform Admin</p></div><button ref={closeButton} className="min-h-11 min-w-11 lg:hidden" aria-label="Close admin menu" onClick={() => { setMenuOpen(false); menuButton.current?.focus(); }}>×</button></div>
        <nav aria-label="Platform administration" className="flex-1 space-y-1 p-3">{links.map(([label, href]) => <Link key={href} href={href} aria-current={pathname === href ? 'page' : undefined} onClick={() => setMenuOpen(false)} className={`flex min-h-11 items-center rounded-lg px-4 text-sm font-medium ${pathname === href ? 'bg-blue-600 text-white' : 'text-slate-300 hover:bg-slate-800'}`}>{label}</Link>)}</nav>
        <div className="border-t border-slate-800 p-4"><p className="truncate text-sm">{user.email}</p><button onClick={() => void signOut()} className="min-h-11 text-sm text-slate-300 underline">Sign out</button>{logout.isError && <p role="alert" className="text-sm">Unable to sign out. Try again.</p>}</div>
      </aside>
      <div className="min-w-0 flex-1"><header className="flex h-16 items-center gap-3 border-b border-border bg-surface px-4 sm:px-6"><button ref={menuButton} onClick={() => setMenuOpen(true)} aria-label="Open platform administration navigation" aria-expanded={menuOpen} className="min-h-11 min-w-11 rounded-lg border border-border lg:hidden">☰</button><span className="text-sm font-semibold">Platform Administration</span></header>
        <main className="mx-auto w-full max-w-[1440px] p-4 sm:p-6 lg:p-8">{children}</main></div>
    </div>
  </AdminIdentityContext.Provider>;
}
