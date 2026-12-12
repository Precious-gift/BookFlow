import React from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { apiClient } from '@/lib/api-client';
import ServicesPage from '@/app/(owner)/portal/services/page';

vi.mock('next/navigation', () => ({
  usePathname: () => '/portal/services',
  useRouter: () => ({ replace: vi.fn(), push: vi.fn(), back: vi.fn() }),
}));

vi.mock('next/link', () => ({
  default: ({ children, ...props }: React.PropsWithChildren<Record<string, unknown>>) => <a {...props}>{children}</a>,
}));

vi.mock('@/lib/api-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client');
  return { ...actual, apiClient: vi.fn() };
});

const apiClientMock = vi.mocked(apiClient);
const profile = {
  name: 'Urban Edge Barbershop', slug: 'urban-edge-barbershop', timeZoneId: 'Africa/Lagos',
  currencyCode: 'NGN', currencySymbol: '₦', bio: null, logoUrl: null, category: null,
  address: null, phone: null, email: null,
};
const initialServices = [
  { id: 'a-service', name: 'Precision Cut', durationMinutes: 45, price: 30.5, isActive: true },
  { id: 'b-service', name: 'Seasonal Treatment', durationMinutes: 60, price: 50, isActive: false },
];

function renderPage() {
  const queryClient = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } });
  return { queryClient, ...render(<QueryClientProvider client={queryClient}><ServicesPage /></QueryClientProvider>) };
}

function setupApi() {
  apiClientMock.mockImplementation((path, options) => {
    if (path === '/api/v1/business-profile') return Promise.resolve(profile);
    if (path === '/api/v1/services' && !options?.method) return Promise.resolve(initialServices);
    if (options?.method === 'POST') return Promise.resolve({ id: 'new-service', name: 'New Service', durationMinutes: 30, price: 25, isActive: true });
    if (options?.method === 'PUT') {
      const body = JSON.parse(String(options.body));
      return Promise.resolve({ ...initialServices.find((service) => service.id === String(path).split('/').pop()), ...body, id: String(path).split('/').pop() });
    }
    return Promise.reject(new Error(`Unhandled request: ${path}`));
  });
}

describe('OWN-03 services catalog', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    setupApi();
  });

  it('renders active and inactive services with configured currency', async () => {
    renderPage();
    expect((await screen.findAllByText('Precision Cut')).length).toBeGreaterThan(0);
    expect(screen.getAllByText('Seasonal Treatment').length).toBeGreaterThan(0);
    expect(screen.getAllByText('₦30.50 NGN').length).toBeGreaterThan(0);
    expect(screen.getAllByRole('status', { name: 'Status: Active' }).length).toBeGreaterThan(0);
    expect(screen.getAllByRole('status', { name: 'Status: Inactive' }).length).toBeGreaterThan(0);
  });

  it('shows the loading skeleton while services are pending', () => {
    apiClientMock.mockImplementation((path) => path === '/api/v1/services' ? new Promise(() => {}) : Promise.resolve(profile));
    renderPage();
    expect(screen.getByLabelText('Loading services')).toBeInTheDocument();
  });

  it('shows the empty state and opens the create modal', async () => {
    apiClientMock.mockImplementation((path) => path === '/api/v1/services' ? Promise.resolve([]) : Promise.resolve(profile));
    renderPage();
    expect(await screen.findByText('No services yet')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /add your first service/i }));
    expect(screen.getByRole('dialog', { name: /add service/i })).toBeInTheDocument();
  });

  it('validates empty price and duration without sending a mutation', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: '+ Add Service' }));
    fireEvent.change(screen.getByLabelText(/service name/i), { target: { value: 'New Service' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create Service' }));
    expect(await screen.findByText('Duration in minutes is required.')).toBeInTheDocument();
    expect(screen.getByText('Price is required.')).toBeInTheDocument();
    expect(apiClientMock.mock.calls.filter(([path, options]) => path === '/api/v1/services' && options?.method === 'POST')).toHaveLength(0);
  });

  it('creates a service, closes the modal, and updates the cache', async () => {
    renderPage();
    fireEvent.click(await screen.findByRole('button', { name: '+ Add Service' }));
    fireEvent.change(screen.getByLabelText(/service name/i), { target: { value: 'New Service' } });
    fireEvent.change(screen.getByLabelText(/duration in minutes/i), { target: { value: '30' } });
    fireEvent.change(screen.getByLabelText(/^price/i), { target: { value: '25.00' } });
    fireEvent.click(screen.getByRole('button', { name: 'Create Service' }));
    await waitFor(() => expect(apiClientMock.mock.calls.some(([path, options]) => path === '/api/v1/services' && options?.method === 'POST')).toBe(true));
    expect(await screen.findByText('Service created successfully.')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('populates edit values and submits a full update', async () => {
    renderPage();
    fireEvent.click((await screen.findAllByRole('button', { name: 'Edit' }))[0]);
    expect(screen.getByLabelText(/service name/i)).toHaveValue('Precision Cut');
    expect(screen.getByLabelText(/duration in minutes/i)).toHaveValue('45');
    expect(screen.getByLabelText(/^price/i)).toHaveValue('30.50');
    fireEvent.change(screen.getByLabelText(/service name/i), { target: { value: 'Updated Cut' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));
    await waitFor(() => expect(apiClientMock.mock.calls.some(([path, options]) => String(path) === '/api/v1/services/a-service' && options?.method === 'PUT')).toBe(true));
    expect(await screen.findByText('Service updated successfully.')).toBeInTheDocument();
  });

  it('deactivates an active service through the confirmation flow and preserves its row', async () => {
    renderPage();
    const deactivate = (await screen.findAllByRole('button', { name: 'Deactivate' }))[0];
    fireEvent.click(deactivate);
    const dialog = await screen.findByRole('dialog', { name: /deactivate service/i });
    expect(dialog).toBeInTheDocument();
    fireEvent.click(within(dialog).getByRole('button', { name: 'Deactivate' }));
    await waitFor(() => expect(apiClientMock.mock.calls.some(([path, options]) => String(path) === '/api/v1/services/a-service' && options?.method === 'PUT')).toBe(true));
    expect(await screen.findByText('Precision Cut is now inactive.')).toBeInTheDocument();
    expect(screen.getAllByText('Precision Cut').length).toBeGreaterThan(0);
  });

  it('reactivates an inactive service through the same update contract', async () => {
    renderPage();
    fireEvent.click((await screen.findAllByRole('button', { name: 'Reactivate' }))[0]);
    const dialog = await screen.findByRole('dialog', { name: /reactivate service/i });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Reactivate' }));
    await waitFor(() => expect(apiClientMock.mock.calls.some(([path, options]) => String(path) === '/api/v1/services/b-service' && options?.method === 'PUT')).toBe(true));
    expect(await screen.findByText('Seasonal Treatment is now active.')).toBeInTheDocument();
  });

  it('keeps the lifecycle confirmation open and shows the API error when status update fails', async () => {
    apiClientMock.mockImplementation((path, options) => {
      if (path === '/api/v1/business-profile') return Promise.resolve(profile);
      if (path === '/api/v1/services' && !options?.method) return Promise.resolve(initialServices);
      if (options?.method === 'PUT') return Promise.reject(new Error('Business is inactive.'));
      return Promise.reject(new Error(`Unhandled request: ${path}`));
    });
    renderPage();
    fireEvent.click((await screen.findAllByRole('button', { name: 'Deactivate' }))[0]);
    const dialog = await screen.findByRole('dialog', { name: /deactivate service/i });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Deactivate' }));
    expect(await within(dialog).findByText('Business is inactive.')).toBeInTheDocument();
    expect(screen.getAllByRole('status', { name: 'Status: Active' }).length).toBeGreaterThan(0);
  });

  it('surfaces service query failures', async () => {
    apiClientMock.mockImplementation((path) => path === '/api/v1/services' ? Promise.reject(new Error('Catalog unavailable')) : Promise.resolve(profile));
    renderPage();
    expect(await screen.findByText('Unable to load your services.')).toBeInTheDocument();
    expect(screen.getByText('Catalog unavailable')).toBeInTheDocument();
  });
});
