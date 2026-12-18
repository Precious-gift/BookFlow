vi.mock('@/lib/csrf', async () => ({ ...(await vi.importActual<typeof import('@/lib/csrf')>('@/lib/csrf')), bootstrapCsrf: vi.fn().mockResolvedValue(true) }));
import React from 'react';
import { afterEach, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import AdminLayout from '@/app/(admin)/admin/layout';
import Account from './page';
const replace = vi.fn();
vi.mock('next/navigation', () => ({ useRouter: () => ({ replace }), usePathname: () => '/admin/account' }));
const admin = { id: 'a', email: 'admin@example.com', role: 'Admin', businessId: null };
function response(data: unknown, status = 200) { return new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json' } }); }
function setup() { const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } }); client.setQueryData(['protected'], 'secret'); render(<QueryClientProvider client={client}><AdminLayout><Account /></AdminLayout></QueryClientProvider>); return client; }
afterEach(() => { cleanup(); vi.unstubAllGlobals(); replace.mockReset(); document.cookie = 'XSRF-TOKEN=; Max-Age=0; path=/'; });
it('shows identity and cancellation does not post', async () => {
 const fetchMock = vi.fn(async () => response(admin)); vi.stubGlobal('fetch', fetchMock); setup();
 expect(await screen.findByDisplayValue(admin.email)).toHaveAttribute('readonly'); expect(screen.getByText('Admin', { selector: 'p' })).toBeInTheDocument();
 fireEvent.click(screen.getByRole('button', { name: 'Logout' })); const d = screen.getByRole('dialog'); expect(within(d).getByRole('button', { name: 'Cancel' })).toHaveFocus(); fireEvent.click(within(d).getByRole('button', { name: 'Cancel' })); expect(fetchMock).toHaveBeenCalledTimes(1); expect(screen.getByRole('button', { name: 'Logout' })).toHaveFocus();
});
it('posts with CSRF once, clears cache and redirects', async () => {
 document.cookie = 'XSRF-TOKEN=test-token; path=/'; let finish!: (r: Response) => void;
 const fetchMock = vi.fn((url: string, _options?: RequestInit) => (void _options, url.includes('/auth/me') ? Promise.resolve(response(admin)) : new Promise<Response>(resolve => { finish = resolve; }))); vi.stubGlobal('fetch', fetchMock); const client = setup();
 fireEvent.click(await screen.findByRole('button', { name: 'Logout' })); const button = screen.getByRole('button', { name: 'Confirm logout' }); fireEvent.click(button); fireEvent.click(button);
 await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2)); const [url, options] = fetchMock.mock.calls[1]; expect(url).toBe('/api/v1/auth/logout'); expect(options?.method).toBe('POST'); expect(new Headers(options?.headers).get('X-XSRF-TOKEN')).toBe('test-token'); finish(new Response(null, { status: 204 })); await waitFor(() => expect(replace).toHaveBeenCalledWith('/login')); expect(client.getQueryData(['protected'])).toBeUndefined();
});
it.each([500, 401])('handles logout HTTP %s', async status => { vi.stubGlobal('fetch', vi.fn(async (url: string) => url.includes('/auth/me') ? response(admin) : response({}, status))); const client = setup(); fireEvent.click(await screen.findByRole('button', { name: 'Logout' })); fireEvent.click(screen.getByRole('button', { name: 'Confirm logout' })); if (status === 401) { await waitFor(() => expect(replace).toHaveBeenCalledWith('/login')); expect(client.getQueryData(['protected'])).toBeUndefined(); } else { expect(await screen.findByRole('alert')).toHaveTextContent('not completed'); expect(replace).not.toHaveBeenCalled(); } });
it.each([null, { ...admin, role: 'Owner' }])('rejects non-admin identity', async user => { vi.stubGlobal('fetch', vi.fn(async () => user ? response(user) : response({}, 401))); setup(); await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1')); expect(screen.queryByText('Account details')).not.toBeInTheDocument(); });
