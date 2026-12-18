import React from 'react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import AdminLayout from '@/app/(admin)/admin/layout';
import BusinessesPage from '@/app/(admin)/admin/businesses/page';
import { AdminBusinessesTable } from './admin-businesses-directory';

const replace = vi.fn();
vi.mock('next/navigation', () => ({ useRouter: () => ({ replace }), usePathname: () => '/admin/businesses' }));
const admin = { id: 'admin', role: 'Admin', email: 'admin@example.com', businessId: null };
const items = [{ id: '1', name: 'Alpha', slug: 'alpha', isActive: true, ownerEmail: 'alpha@example.com' }, { id: '2', name: 'Beta', slug: 'beta', isActive: false, ownerEmail: 'beta@example.com' }];
const response = (data: unknown, status = 200) => new Response(JSON.stringify(data), { status, headers: { 'Content-Type': 'application/json', ETag: '"test"' } });
function setup() { const client = new QueryClient({ defaultOptions: { queries: { retry: false } } }); render(<QueryClientProvider client={client}><AdminLayout><BusinessesPage /></AdminLayout></QueryClientProvider>); return client; }
afterEach(() => { cleanup(); vi.unstubAllGlobals(); replace.mockReset(); });

describe('Admin businesses', () => {
  it('renders contracted owner emails and status pills in their corresponding table rows', () => {
    render(<AdminBusinessesTable items={items} />);
    const rows = screen.getAllByRole('row');
    expect(within(rows[1]).getByText('alpha@example.com')).toBeInTheDocument();
    expect(within(rows[1]).getByText('Active')).toBeInTheDocument();
    expect(within(rows[2]).getByText('beta@example.com')).toBeInTheDocument();
    expect(within(rows[2]).getByText('Inactive')).toBeInTheDocument();
    expect(within(rows[1]).getByRole('link', { name: 'View details' })).toHaveAttribute('href', '/admin/businesses/1');
  });
  it('debounces search, applies status immediately, combines filters and resets pages', async () => {
    const fetchMock = vi.fn(async (url: string) => url.includes('/auth/me') ? response(admin) : response({ items, totalCount: 101, page: 1, pageSize: 50 }));
    vi.stubGlobal('fetch', fetchMock); setup();
    await screen.findByRole('navigation', { name: 'Business pagination' });
    fireEvent.click(screen.getByRole('button', { name: 'Next' }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url.includes('page=2'))).toBe(true));
    fireEvent.change(screen.getByLabelText('Search by name or slug'), { target: { value: 'al' } });
    fireEvent.change(screen.getByLabelText('Search by name or slug'), { target: { value: ' alpha ' } });
    fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Inactive' } });
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url.includes('status=Inactive') && url.includes('page=1'))).toBe(true));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url.includes('searchTerm=alpha') && url.includes('status=Inactive') && url.includes('page=1'))).toBe(true));
    expect(fetchMock.mock.calls.some(([url]) => url.includes('searchTerm=al&'))).toBe(false);
    expect(screen.getAllByRole('link', { name: 'View details', hidden: true })[0]).toHaveAttribute('href', '/admin/businesses/1');
  });
  it('shows loading, error and retry, then an empty directory', async () => {
    let resolve!: (r: Response) => void;
    const fetchMock = vi.fn((url: string) => url.includes('/auth/me') ? Promise.resolve(response(admin)) : new Promise<Response>(r => { resolve = r; }));
    vi.stubGlobal('fetch', fetchMock); setup();
    await screen.findByLabelText('Loading businesses'); resolve(response({}, 500));
    fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(3));
    resolve(response({ items: [], totalCount: 0, page: 1, pageSize: 50 }));
    expect(await screen.findByText('No businesses yet')).toBeInTheDocument();
    fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Active' } });
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(4));
    resolve(response({ items: [], totalCount: 0, page: 1, pageSize: 50 }));
    expect(await screen.findByText('No matching businesses')).toBeInTheDocument();
  });
  it.each([['anonymous', null], ['Owner', { ...admin, role: 'Owner' }]])('gates the directory for %s', async (_, user) => {
    const fetchMock = vi.fn(async () => user ? response(user) : response({}, 401)); vi.stubGlobal('fetch', fetchMock); setup();
    await waitFor(() => expect(replace).toHaveBeenCalledWith('/login?adminDenied=1'));
    expect(fetchMock).toHaveBeenCalledTimes(1);
    expect(screen.queryByText('Businesses', { selector: 'h1' })).not.toBeInTheDocument();
  });
});
