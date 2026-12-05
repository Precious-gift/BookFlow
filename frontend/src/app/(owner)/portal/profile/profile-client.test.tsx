import React from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ApiClientError, apiClient } from '@/lib/api-client';
import { BusinessProfileEdit, BusinessProfileOverview } from './profile-client';

const pushMock = vi.fn();

vi.mock('next/navigation', () => ({
  useRouter: () => ({ push: pushMock, replace: vi.fn(), prefetch: vi.fn(), back: vi.fn() }),
  usePathname: () => '/portal/profile/edit',
}));

vi.mock('@/lib/api-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client');
  return { ...actual, apiClient: vi.fn() };
});

const apiClientMock = vi.mocked(apiClient);

const profile = {
  name: 'Urban Edge Barbershop',
  slug: 'urban-edge-barbershop',
  timeZoneId: 'Africa/Lagos',
  currencyCode: 'NGN',
  currencySymbol: '₦',
  bio: 'Precision grooming for modern clients.',
  logoUrl: null,
  category: 'Barbershop',
  address: '123 Example Street',
  phone: '+234 801 234 5678',
  email: 'contact@example.com',
};

function renderWithQuery(ui: React.ReactElement) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });
  return render(<QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>);
}

function responseWithStatus(status: number) {
  return new Response(null, { status });
}

function apiError(status: number, detail = 'Request failed', errors?: Record<string, string[]>) {
  return new ApiClientError(detail, responseWithStatus(status), { status, detail, errors });
}

describe('Business profile workflow (T-18)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiClientMock.mockResolvedValue(profile);
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText: vi.fn().mockResolvedValue(undefined) },
    });
  });

  it('renders the returned profile data on the overview', async () => {
    renderWithQuery(<BusinessProfileOverview />);

    expect(await screen.findByRole('heading', { name: 'Urban Edge Barbershop' })).toBeInTheDocument();
    expect(screen.getByText('Africa/Lagos')).toBeInTheDocument();
    expect(screen.getByText('₦ NGN')).toBeInTheDocument();
    expect(screen.getByText('Precision grooming for modern clients.')).toBeInTheDocument();
    expect(screen.getByText('Barbershop')).toBeInTheDocument();
    expect(screen.getByText('123 Example Street')).toBeInTheDocument();
    expect(screen.getByText('+234 801 234 5678')).toBeInTheDocument();
    expect(screen.getByText('contact@example.com')).toBeInTheDocument();
    expect(screen.queryByText(/not part of the current T-17/i)).not.toBeInTheDocument();
    expect(screen.queryByText('Apex Barber Studio')).not.toBeInTheDocument();
  });

  it('renders empty states for unset optional contact fields', async () => {
    apiClientMock.mockResolvedValue({ ...profile, category: null, address: null, phone: null, email: null });
    renderWithQuery(<BusinessProfileOverview />);

    expect(await screen.findByRole('heading', { name: 'Urban Edge Barbershop' })).toBeInTheDocument();
    expect(screen.getAllByText('Not provided')).toHaveLength(4);
  });

  it('shows a loading skeleton while the overview query is pending', () => {
    apiClientMock.mockReturnValue(new Promise(() => {}));
    renderWithQuery(<BusinessProfileOverview />);
    expect(screen.getByLabelText('Loading business profile')).toBeInTheDocument();
  });

  it('shows an error banner when the overview query fails', async () => {
    apiClientMock.mockRejectedValue(apiError(500, 'Profile service unavailable'));
    renderWithQuery(<BusinessProfileOverview />);
    expect(await screen.findByText('Unable to load your business profile.')).toBeInTheDocument();
    expect(screen.getByText('Profile service unavailable')).toBeInTheDocument();
  });

  it('rejects an invalid slug inline and does not submit', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    const slug = await screen.findByLabelText(/public url slug/i);
    fireEvent.change(slug, { target: { value: 'Invalid Slug' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    expect(await screen.findByText(/lowercase letters, digits, and single hyphens/i)).toBeInTheDocument();
    expect(apiClientMock).toHaveBeenCalledTimes(1);
  });

  it('enforces name and bio character limits', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    const name = await screen.findByLabelText(/public business name/i);
    fireEvent.change(name, { target: { value: 'n'.repeat(101) } });
    fireEvent.change(screen.getByLabelText(/public bio/i), { target: { value: 'b'.repeat(2001) } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    expect(await screen.findByText(/name must not exceed 100 characters/i)).toBeInTheDocument();
    expect(screen.getByText(/bio must not exceed 2,000 characters/i)).toBeInTheDocument();
    expect(apiClientMock).toHaveBeenCalledTimes(1);
  });

  it('populates the four contact fields from the API', async () => {
    renderWithQuery(<BusinessProfileEdit />);

    expect(await screen.findByLabelText(/^category$/i)).toHaveValue('Barbershop');
    expect(screen.getByLabelText(/^address$/i)).toHaveValue('123 Example Street');
    expect(screen.getByLabelText(/business phone/i)).toHaveValue('+234 801 234 5678');
    expect(screen.getByLabelText(/business contact email/i)).toHaveValue('contact@example.com');
  });

  it('validates contact field limits and formats before submission', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    fireEvent.change(await screen.findByLabelText(/^category$/i), { target: { value: 'c'.repeat(101) } });
    fireEvent.change(screen.getByLabelText(/^address$/i), { target: { value: 'a'.repeat(501) } });
    fireEvent.change(screen.getByLabelText(/business phone/i), { target: { value: '123' } });
    fireEvent.change(screen.getByLabelText(/business contact email/i), { target: { value: 'contact@example' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    expect(await screen.findByText(/category must not exceed 100 characters/i)).toBeInTheDocument();
    expect(screen.getByText(/address must not exceed 500 characters/i)).toBeInTheDocument();
    expect(screen.getByText(/valid international telephone number/i)).toBeInTheDocument();
    expect(screen.getByText(/valid business contact email address/i)).toBeInTheDocument();
    expect(apiClientMock).toHaveBeenCalledTimes(1);
  });

  it('submits the supported payload with currency code and symbol together', async () => {
    const updated = { ...profile, name: 'Updated Studio', currencySymbol: '$', currencyCode: 'USD' };
    apiClientMock.mockImplementation((path, options) =>
      path === '/api/v1/business-profile' && options?.method === 'PUT'
        ? Promise.resolve(updated)
        : Promise.resolve(profile)
    );
    renderWithQuery(<BusinessProfileEdit />);
    fireEvent.change(await screen.findByLabelText(/public business name/i), { target: { value: 'Updated Studio' } });
    fireEvent.change(screen.getByLabelText(/currency code/i), { target: { value: 'USD' } });
    fireEvent.change(screen.getByLabelText(/currency symbol/i), { target: { value: '$' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    await waitFor(() => expect(apiClientMock).toHaveBeenCalledTimes(2));
    expect(apiClientMock).toHaveBeenLastCalledWith('/api/v1/business-profile', expect.objectContaining({
      method: 'PUT',
      body: expect.objectContaining({ currencyCode: 'USD', currencySymbol: '$', name: 'Updated Studio' }),
    }));
    expect(await screen.findByText('Business profile saved successfully.')).toBeInTheDocument();
  });

  it('submits contact fields and sends explicit empty values when they are cleared', async () => {
    const updated = { ...profile, email: null, category: null, address: null, phone: null };
    apiClientMock.mockImplementation((path, options) =>
      path === '/api/v1/business-profile' && options?.method === 'PUT'
        ? Promise.resolve(updated)
        : Promise.resolve(profile)
    );
    renderWithQuery(<BusinessProfileEdit />);
    fireEvent.change(await screen.findByLabelText(/business contact email/i), { target: { value: '' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    await waitFor(() => expect(apiClientMock).toHaveBeenCalledTimes(2));
    expect(apiClientMock).toHaveBeenLastCalledWith('/api/v1/business-profile', expect.objectContaining({
      method: 'PUT',
      body: expect.objectContaining({
        category: 'Barbershop',
        address: '123 Example Street',
        phone: '+234 801 234 5678',
        email: '',
      }),
    }));
  });

  it('preserves contact edits when the server rejects the update', async () => {
    apiClientMock.mockImplementation((path, options) =>
      path === '/api/v1/business-profile' && options?.method === 'PUT'
        ? Promise.reject(apiError(400, 'Invalid business contact email.', { email: ['Email is invalid.'] }))
        : Promise.resolve(profile)
    );
    renderWithQuery(<BusinessProfileEdit />);
    const email = await screen.findByLabelText(/business contact email/i);
    fireEvent.change(email, { target: { value: 'changed@example.com' } });
    fireEvent.click(screen.getByRole('button', { name: 'Save Changes' }));

    expect(await screen.findByText('Email is invalid.')).toBeInTheDocument();
    expect(email).toHaveValue('changed@example.com');
  });

  it('handles a duplicate slug response with an understandable field error', async () => {
    apiClientMock.mockImplementation((path, options) =>
      path === '/api/v1/business-profile' && options?.method === 'PUT'
        ? Promise.reject(apiError(409, 'The requested slug is already in use.'))
        : Promise.resolve(profile)
    );
    renderWithQuery(<BusinessProfileEdit />);
    fireEvent.click(await screen.findByRole('button', { name: 'Save Changes' }));

    expect(await screen.findByText('That public slug is already in use.')).toBeInTheDocument();
    expect(screen.getByText(/choose a different slug/i)).toBeInTheDocument();
  });

  it('does not show a confirmation when discarding a clean form', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    fireEvent.click(await screen.findByRole('button', { name: 'Discard' }));
    expect(pushMock).toHaveBeenCalledWith('/portal/profile');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('requires confirmation for dirty discard and preserves edits when continuing', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    const slug = await screen.findByLabelText(/public url slug/i);
    fireEvent.change(slug, { target: { value: 'changed-slug' } });
    fireEvent.click(screen.getByRole('button', { name: 'Discard' }));

    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Continue editing' }));
    expect(screen.getByLabelText(/public url slug/i)).toHaveValue('changed-slug');
    expect(pushMock).not.toHaveBeenCalled();
  });

  it('tracks contact field edits as unsaved changes', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    const category = await screen.findByLabelText(/^category$/i);
    fireEvent.change(category, { target: { value: 'Wellness Consultant' } });
    fireEvent.click(screen.getByRole('button', { name: 'Discard' }));

    expect(await screen.findByRole('dialog')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: 'Continue editing' }));
    expect(category).toHaveValue('Wellness Consultant');
  });

  it('restores original values after confirming discard', async () => {
    renderWithQuery(<BusinessProfileEdit />);
    const slug = await screen.findByLabelText(/public url slug/i);
    fireEvent.change(slug, { target: { value: 'changed-slug' } });
    fireEvent.click(screen.getByRole('button', { name: 'Discard' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Discard changes' }));

    expect(pushMock).toHaveBeenCalledWith('/portal/profile');
    expect(screen.getByLabelText(/public url slug/i)).toHaveValue('urban-edge-barbershop');
  });

  it('copies the canonical public booking URL only after clipboard succeeds', async () => {
    renderWithQuery(<BusinessProfileOverview />);
    const copy = await screen.findByRole('button', { name: 'Copy' });
    fireEvent.click(copy);

    await waitFor(() => expect(navigator.clipboard.writeText).toHaveBeenCalledWith('http://localhost:3000/b/urban-edge-barbershop'));
    expect(await screen.findByText('Public booking link copied.')).toBeInTheDocument();
  });

  it('shows an error when clipboard access fails', async () => {
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText: vi.fn().mockRejectedValue(new Error('denied')) },
    });
    renderWithQuery(<BusinessProfileOverview />);
    fireEvent.click(await screen.findByRole('button', { name: 'Copy' }));
    expect(await screen.findByText(/could not copy the public link/i)).toBeInTheDocument();
  });

  it('uses the canonical public URL for preview', async () => {
    renderWithQuery(<BusinessProfileOverview />);
    const preview = await screen.findByRole('link', { name: 'Open public booking preview' });
    expect(preview).toHaveAttribute('href', 'http://localhost:3000/b/urban-edge-barbershop');
    expect(preview).toHaveAttribute('target', '_blank');
  });
});
