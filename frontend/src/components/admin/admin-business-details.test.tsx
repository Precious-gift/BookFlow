import React from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AdminIdentityContext } from './admin-session';
import { AdminBusinessDetails } from './admin-business-details';

const replace = vi.fn();
vi.mock('next/navigation', () => ({ useRouter: () => ({ replace }) }));
const admin = { id: 'admin', role: 'Admin', email: 'admin@example.com', businessId: null };
const business = { id: 'abc', name: 'Alpha', slug: 'alpha', isActive: true, timeZoneId: 'Africa/Lagos', owner: { id: 'owner', email: 'owner@example.com' }, metrics: { totalCustomers: 12, totalAppointments: 34 } };
const response = (data: unknown, status = 200, tag = '"exact-tag"') => new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json', ETag: tag } });
function setup() { const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); render(<QueryClientProvider client={client}><AdminIdentityContext.Provider value={admin}><AdminBusinessDetails id="abc" /></AdminIdentityContext.Provider></QueryClientProvider>); return client; }
afterEach(() => { cleanup(); vi.unstubAllGlobals(); replace.mockReset(); document.cookie = 'XSRF-TOKEN=; Max-Age=0'; });
describe('Admin business details', () => {
  it('renders profile, owner and usage', async () => { vi.stubGlobal('fetch', vi.fn(async () => response(business))); setup(); expect(await screen.findByText('owner@example.com')).toBeInTheDocument(); for (const text of ['Alpha', 'alpha', 'Africa/Lagos', 'owner', '12', '34', 'Active']) expect(screen.getAllByText(text).length).toBeGreaterThan(0); });
  it('deactivates with exact validator and CSRF, then reactivates and invalidates caches', async () => {
    document.cookie = 'XSRF-TOKEN=csrf-value'; let active = true;
    const fetchMock = vi.fn(async (url: string, options?: RequestInit) => { if (url.endsWith('/csrf')) return response({}); if (options?.method === 'PUT') { active = !active; return response({ ...business, isActive: active }, 200, '"next-tag"'); } return response(business); });
    vi.stubGlobal('fetch', fetchMock); const client = setup(); const invalidate = vi.spyOn(client, 'invalidateQueries');
    fireEvent.click(await screen.findByRole('button', { name: 'Deactivate Business' })); fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Deactivate Business' }));
    await screen.findByText('Business deactivated successfully.'); const call = fetchMock.mock.calls.find(([, o]) => o?.method === 'PUT')!;
    expect(call[0]).toBe('/api/v1/admin/businesses/abc/status'); expect(call[1]?.body).toBe('{"isActive":false}'); expect(new Headers(call[1]?.headers).get('If-Match')).toBe('"exact-tag"'); expect(new Headers(call[1]?.headers).get('X-XSRF-TOKEN')).toBe('csrf-value');
    expect(invalidate).toHaveBeenCalledWith({ queryKey: ['/api/v1/admin/businesses', 'admin'] }); expect(invalidate).toHaveBeenCalledWith({ queryKey: ['/api/v1/admin/metrics', 'admin'] });
    fireEvent.click(screen.getByRole('button', { name: 'Activate Business' })); fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Activate Business' })); await screen.findByText('Business activated successfully.');
    const puts = fetchMock.mock.calls.filter(([, o]) => o?.method === 'PUT'); expect(puts[1][1]?.body).toBe('{"isActive":true}'); expect(new Headers(puts[1][1]?.headers).get('If-Match')).toBe('"next-tag"');
  });
  it('cancels without mutation', async () => { const fetchMock = vi.fn(async () => response(business)); vi.stubGlobal('fetch', fetchMock); setup(); fireEvent.click(await screen.findByRole('button', { name: 'Deactivate Business' })); fireEvent.click(screen.getByRole('button', { name: 'Cancel' })); expect(fetchMock).toHaveBeenCalledTimes(1); });
  it('prevents duplicate submissions and requires refresh and renewed confirmation on 412', async () => {
    let resolve!: (response: Response) => void; let gets = 0;
    const fetchMock = vi.fn((url: string, options?: RequestInit) => { if (url.endsWith('/csrf')) return Promise.resolve(response({})); if (options?.method === 'PUT') return new Promise<Response>(r => { resolve = r; }); gets++; return Promise.resolve(response(business, 200, gets === 1 ? '"old"' : '"fresh"')); });
    vi.stubGlobal('fetch', fetchMock); setup(); fireEvent.click(await screen.findByRole('button', { name: 'Deactivate Business' })); const button = within(screen.getByRole('dialog')).getByRole('button', { name: 'Deactivate Business' }); fireEvent.click(button); fireEvent.click(button); await waitFor(() => expect(fetchMock.mock.calls.filter(([, o]) => o?.method === 'PUT')).toHaveLength(1)); resolve(response({}, 412));
    expect(await screen.findByText(/Business details changed/)).toBeInTheDocument(); expect(screen.getByRole('button', { name: 'Deactivate Business' })).toBeDisabled(); fireEvent.click(screen.getByRole('button', { name: 'Refresh details' })); await waitFor(() => expect(screen.getByRole('button', { name: 'Deactivate Business' })).toBeEnabled()); expect(fetchMock.mock.calls.filter(([, o]) => o?.method === 'PUT')).toHaveLength(1); fireEvent.click(screen.getByRole('button', { name: 'Deactivate Business' })); expect(screen.getByRole('dialog')).toBeInTheDocument();
  });
  it('shows loading, error and retry', async () => { let resolve!: (response: Response) => void; vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(r => { resolve = r; }))); setup(); expect(screen.getByLabelText('Loading business details')).toBeInTheDocument(); resolve(response({}, 500)); fireEvent.click(await screen.findByRole('button', { name: 'Try again' })); await waitFor(() => expect(screen.getByLabelText('Loading business details')).toBeInTheDocument()); resolve(response(business)); expect(await screen.findByRole('heading', { name: 'Alpha' })).toBeInTheDocument(); });
  it('shows not found', async () => { vi.stubGlobal('fetch', vi.fn(async () => response({}, 404))); setup(); expect(await screen.findByText('Business not found.')).toBeInTheDocument(); });
  it.each([401, 403])('redirects on %s', async status => { vi.stubGlobal('fetch', vi.fn(async () => response({}, status))); setup(); await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1')); });
});
