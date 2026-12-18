vi.mock('@/lib/csrf', async () => ({ ...(await vi.importActual<typeof import('@/lib/csrf')>('@/lib/csrf')), bootstrapCsrf: vi.fn().mockResolvedValue(true) }));
import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { LoginForm } from './login-form';
import { apiClient, ApiClientError } from '@/lib/api-client';

const replaceMock = vi.fn();

vi.mock('next/navigation', () => ({
  useRouter: () => ({
    push: vi.fn(),
    replace: replaceMock,
    prefetch: vi.fn(),
    back: vi.fn(),
  }),
}));

vi.mock('@/lib/api-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client');
  return { ...actual, apiClient: vi.fn() };
});

const apiClientMock = vi.mocked(apiClient);

function renderWithQueryClient(ui: React.ReactElement) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });

  return render(<QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>);
}

function responseWithStatus(status: number, headers?: HeadersInit) {
  return new Response(null, { status, headers });
}

function apiError(status: number, headers?: HeadersInit) {
  return new ApiClientError(
    `Request failed with status ${status}`,
    responseWithStatus(status, headers),
    { title: status === 401 ? 'Unauthorized' : 'Request failed' }
  );
}

const owner = {
  id: 'owner-id',
  email: 'owner@example.com',
  role: 'Owner',
  businessId: 'business-id',
};

const admin = {
  id: 'admin-id',
  email: 'admin@example.com',
  role: 'Admin',
  businessId: null,
};

describe('LoginForm (AUTH-02 / T-11)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('renders exactly two inputs', () => {
    renderWithQueryClient(<LoginForm />);

    expect(screen.getByRole('heading', { name: /sign in to your account/i })).toBeInTheDocument();
    expect(screen.getAllByRole('textbox')).toHaveLength(1);
    expect(screen.getByLabelText(/^password/i, { selector: 'input' })).toBeInTheDocument();
    expect(document.querySelectorAll('input')).toHaveLength(2);
  });

  it('shows required-field validation and does not call the API', async () => {
    renderWithQueryClient(<LoginForm />);

    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    expect(await screen.findByText(/email is required/i)).toBeInTheDocument();
    expect(screen.getByText(/password is required/i)).toBeInTheDocument();
    expect(apiClientMock).not.toHaveBeenCalled();
  });

  it('rejects an invalid email format', async () => {
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'not-an-email' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    expect(await screen.findByText(/invalid email format/i)).toBeInTheDocument();
    expect(apiClientMock).not.toHaveBeenCalled();
  });

  it('toggles password visibility', () => {
    renderWithQueryClient(<LoginForm />);
    const password = screen.getByLabelText(/^password/i, { selector: 'input' });
    const toggle = screen.getByRole('button', { name: /show password/i });

    expect(password).toHaveAttribute('type', 'password');
    fireEvent.click(toggle);
    expect(password).toHaveAttribute('type', 'text');
    expect(screen.getByRole('button', { name: /hide password/i })).toBeInTheDocument();
  });

  it('submits valid credentials, retrieves /me, and routes an Owner to /portal', async () => {
    apiClientMock.mockImplementation((path) =>
      path === '/api/v1/auth/login' ? Promise.resolve(undefined) : Promise.resolve(owner)
    );
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'owner@example.com' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith('/portal'));
    expect(apiClientMock).toHaveBeenNthCalledWith(1, '/api/v1/auth/login', expect.any(Object));
    expect(apiClientMock).toHaveBeenNthCalledWith(2, '/api/v1/auth/me');
  });

  it('retrieves /me and routes an Admin to /admin', async () => {
    apiClientMock.mockImplementation((path) =>
      path === '/api/v1/auth/login' ? Promise.resolve(undefined) : Promise.resolve(admin)
    );
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'admin@example.com' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith('/admin'));
  });

  it('displays the required invalid-credentials banner for a 401 response', async () => {
    apiClientMock.mockRejectedValue(apiError(401));
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'owner@example.com' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'wrong-password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    expect(await screen.findByText('Invalid email or password.')).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });

  it('displays a rate-limit warning using Retry-After when login is rate limited', async () => {
    apiClientMock.mockRejectedValue(apiError(429, { 'Retry-After': '30' }));
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'owner@example.com' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    expect(await screen.findByText(/try again in 30 seconds/i)).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });

  it('does not navigate when the post-login /me request fails', async () => {
    apiClientMock
      .mockResolvedValueOnce(undefined)
      .mockRejectedValueOnce(apiError(500));
    renderWithQueryClient(<LoginForm />);

    fireEvent.change(screen.getByLabelText(/^email/i), { target: { value: 'owner@example.com' } });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'password' },
    });
    fireEvent.click(screen.getByRole('button', { name: /^sign in$/i }));

    expect(await screen.findByText(/could not verify your account/i)).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });
});
