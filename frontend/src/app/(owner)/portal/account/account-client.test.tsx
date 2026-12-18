vi.mock('@/lib/csrf', async () => ({ ...(await vi.importActual<typeof import('@/lib/csrf')>('@/lib/csrf')), bootstrapCsrf: vi.fn().mockResolvedValue(true) }));
import React from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { ApiClientError, apiClient } from '@/lib/api-client';
import {
  AccountDetailsCard,
  AccountSecurityScreen,
  PasswordChangeForm,
} from './account-client';

const navigationMocks = vi.hoisted(() => ({ replace: vi.fn() }));

vi.mock('next/navigation', () => ({
  useRouter: () => ({ replace: navigationMocks.replace }),
  usePathname: () => '/portal/account',
}));

vi.mock('@/lib/api-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client');
  return { ...actual, apiClient: vi.fn() };
});

const apiClientMock = vi.mocked(apiClient);

function renderWithQuery(ui: React.ReactElement, queryClient?: QueryClient) {
  const client = queryClient ?? new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });

  return {
    queryClient: client,
    ...render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>),
  };
}

function apiError(status: number, detail = 'Request failed', errors?: Record<string, string[]>) {
  return new ApiClientError(detail, new Response(null, { status }), { status, detail, errors });
}

const account = {
  id: 'owner-1',
  email: 'owner@example.com',
  role: 'Owner',
  businessId: 'business-1',
};

describe('OWN-09 Account & Security screen', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    apiClientMock.mockImplementation((path) => {
      if (path === '/api/v1/auth/me') return Promise.resolve(account);
      return Promise.resolve(undefined);
    });
  });

  it('renders the authenticated account email as a read-only field', async () => {
    renderWithQuery(<AccountDetailsCard />);

    const email = await screen.findByLabelText(/owner email address/i);
    expect(email).toHaveValue('owner@example.com');
    expect(email).toHaveAttribute('readonly');
    expect(screen.queryByDisplayValue('contact@example.com')).not.toBeInTheDocument();
  });

  it('renders account loading and error states', async () => {
    apiClientMock.mockReturnValueOnce(new Promise(() => {}));
    renderWithQuery(<AccountDetailsCard />);
    expect(screen.getByLabelText('Loading account details')).toBeInTheDocument();

    apiClientMock.mockRejectedValueOnce(apiError(500, 'Account service unavailable.'));
    renderWithQuery(<AccountDetailsCard />);
    expect(await screen.findByText('Account service unavailable.')).toBeInTheDocument();
  });

  it('renders exactly the three password inputs', () => {
    renderWithQuery(<PasswordChangeForm />);

    expect(screen.getByLabelText(/^current password/i)).toHaveAttribute('type', 'password');
    expect(screen.getByLabelText(/^new password/i)).toHaveAttribute('type', 'password');
    expect(screen.getByLabelText(/^confirm new password/i)).toHaveAttribute('type', 'password');
  });

  it('shows an inline mismatch error without firing the password change API call', async () => {
    renderWithQuery(<PasswordChangeForm />);

    fireEvent.change(screen.getByLabelText(/^current password/i), { target: { value: 'OldPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^new password/i), { target: { value: 'NewPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^confirm new password/i), { target: { value: 'DifferentPassword123!' } });
    fireEvent.click(screen.getByRole('button', { name: /update password/i }));

    expect(await screen.findByText(/confirmation password do not match/i)).toBeInTheDocument();
    expect(apiClientMock).not.toHaveBeenCalledWith('/api/v1/auth/change-password', expect.anything());
  });

  it('enforces the backend password policy before submission', async () => {
    renderWithQuery(<PasswordChangeForm />);

    fireEvent.change(screen.getByLabelText(/^current password/i), { target: { value: 'OldPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^new password/i), { target: { value: 'weakpass' } });
    fireEvent.change(screen.getByLabelText(/^confirm new password/i), { target: { value: 'weakpass' } });
    fireEvent.click(screen.getByRole('button', { name: /update password/i }));

    expect(screen.getByText('Password must contain at least one uppercase letter.')).toBeInTheDocument();
    expect(apiClientMock).not.toHaveBeenCalledWith('/api/v1/auth/change-password', expect.anything());
  });

  it('submits only the backend password fields without trimming credentials', async () => {
    renderWithQuery(<PasswordChangeForm />);

    const currentPassword = ' OldPassword123!';
    const newPassword = ' NewPassword123!';
    fireEvent.change(screen.getByLabelText(/^current password/i), { target: { value: currentPassword } });
    fireEvent.change(screen.getByLabelText(/^new password/i), { target: { value: newPassword } });
    fireEvent.change(screen.getByLabelText(/^confirm new password/i), { target: { value: newPassword } });
    fireEvent.click(screen.getByRole('button', { name: /update password/i }));

    await waitFor(() => expect(apiClientMock).toHaveBeenCalledWith('/api/v1/auth/change-password', {
      method: 'POST',
      body: { currentPassword, newPassword },
    }));
  });

  it('shows the API error for an invalid current password and no success state', async () => {
    apiClientMock.mockImplementation((path) => {
      if (path === '/api/v1/auth/change-password') {
        return Promise.reject(apiError(400, 'Current password is incorrect.', {
          currentPassword: ['Current password is incorrect.'],
        }));
      }
      return Promise.resolve(account);
    });
    renderWithQuery(<PasswordChangeForm />);

    fireEvent.change(screen.getByLabelText(/^current password/i), { target: { value: 'WrongPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^new password/i), { target: { value: 'NewPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^confirm new password/i), { target: { value: 'NewPassword123!' } });
    fireEvent.click(screen.getByRole('button', { name: /update password/i }));

    await waitFor(() => expect(apiClientMock).toHaveBeenCalledWith('/api/v1/auth/change-password', expect.anything()));
    expect(within(await screen.findByRole('alert')).getByText('Current password is incorrect.')).toBeInTheDocument();
    expect(screen.queryByText(/password updated successfully/i)).not.toBeInTheDocument();
  });

  it('clears all password fields and shows success after the API confirms the change', async () => {
    renderWithQuery(<PasswordChangeForm />);

    fireEvent.change(screen.getByLabelText(/^current password/i), { target: { value: 'OldPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^new password/i), { target: { value: 'NewPassword123!' } });
    fireEvent.change(screen.getByLabelText(/^confirm new password/i), { target: { value: 'NewPassword123!' } });
    fireEvent.click(screen.getByRole('button', { name: /update password/i }));

    expect(await screen.findByText(/password updated successfully/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^current password/i)).toHaveValue('');
    expect(screen.getByLabelText(/^new password/i)).toHaveValue('');
    expect(screen.getByLabelText(/^confirm new password/i)).toHaveValue('');
  });

  it('toggles password visibility without changing the submitted value', () => {
    renderWithQuery(<PasswordChangeForm />);
    const current = screen.getByLabelText(/^current password/i);
    fireEvent.click(screen.getByRole('button', { name: /show current password/i }));
    expect(current).toHaveAttribute('type', 'text');
    fireEvent.click(screen.getByRole('button', { name: /hide current password/i }));
    expect(current).toHaveAttribute('type', 'password');
  });

  it('logs out through the API, clears the shared cache, and replaces the route', async () => {
    const { queryClient } = renderWithQuery(<AccountSecurityScreen />);
    queryClient.setQueryData(['/api/v1/business-profile'], { email: 'contact@example.com' });
    queryClient.setQueryData(['tenant-secret'], { owner: 'owner@example.com' });

    expect(await screen.findByDisplayValue('owner@example.com')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /log out of account/i }));

    await waitFor(() => expect(apiClientMock).toHaveBeenCalledWith('/api/v1/auth/logout', { method: 'POST' }));
    await waitFor(() => expect(navigationMocks.replace).toHaveBeenCalledWith('/login'));
    expect(queryClient.getQueryData(['/api/v1/business-profile'])).toBeUndefined();
    expect(queryClient.getQueryData(['tenant-secret'])).toBeUndefined();
  });

  it('does not report logout success when the server rejects the request', async () => {
    apiClientMock.mockImplementation((path) => {
      if (path === '/api/v1/auth/logout') return Promise.reject(apiError(500, 'Logout service unavailable.'));
      return Promise.resolve(account);
    });
    renderWithQuery(<AccountSecurityScreen />);

    expect(await screen.findByDisplayValue('owner@example.com')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /log out of account/i }));

    expect(await screen.findByText('Logout service unavailable.')).toBeInTheDocument();
    expect(navigationMocks.replace).not.toHaveBeenCalledWith('/login');
  });

  it('clears cached tenant data when logout reports an already-invalid session', async () => {
    apiClientMock.mockImplementation((path) => {
      if (path === '/api/v1/auth/logout') return Promise.reject(apiError(401, 'Authentication is required.'));
      return Promise.resolve(account);
    });
    const { queryClient } = renderWithQuery(<AccountSecurityScreen />);
    queryClient.setQueryData(['/api/v1/business-profile'], { businessName: 'Private tenant data' });

    expect(await screen.findByDisplayValue('owner@example.com')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('button', { name: /log out of account/i }));

    await waitFor(() => expect(navigationMocks.replace).toHaveBeenCalledWith('/login'));
    expect(queryClient.getQueryData(['/api/v1/business-profile'])).toBeUndefined();
  });
});
