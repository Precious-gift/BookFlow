import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import LoginPage from './page';
import * as auth from '@/lib/auth';
import { ApiClientError } from '@/lib/api-client';

const replaceMock = vi.fn();

vi.mock('next/navigation', () => ({
  useRouter: () => ({
    push: vi.fn(),
    replace: replaceMock,
    prefetch: vi.fn(),
    back: vi.fn(),
  }),
}));

function renderWithQueryClient(ui: React.ReactElement) {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false }, mutations: { retry: false } },
  });

  return render(<QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>);
}

const user = {
  id: 'user-id',
  email: 'user@example.com',
  role: 'Owner',
  businessId: 'business-id',
};

describe('LoginPage (AUTH-02 / T-11)', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
    replaceMock.mockReset();
  });

  it('redirects an already authenticated Owner to /portal', async () => {
    vi.spyOn(auth, 'useCurrentUser').mockReturnValue({
      data: user,
      error: null,
      isPending: false,
    } as ReturnType<typeof auth.useCurrentUser>);

    renderWithQueryClient(<LoginPage />);
    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith('/portal'));
  });

  it('redirects an already authenticated Admin to /admin', async () => {
    vi.spyOn(auth, 'useCurrentUser').mockReturnValue({
      data: { ...user, role: 'Admin', businessId: null },
      error: null,
      isPending: false,
    } as ReturnType<typeof auth.useCurrentUser>);

    renderWithQueryClient(<LoginPage />);
    await waitFor(() => expect(replaceMock).toHaveBeenCalledWith('/admin'));
  });

  it('does not perform role navigation when the current-user lookup fails', () => {
    const error = new ApiClientError(
      'Request failed',
      new Response(null, { status: 500 }),
      { title: 'Server error' }
    );
    vi.spyOn(auth, 'useCurrentUser').mockReturnValue({
      data: undefined,
      error,
      isPending: false,
    } as ReturnType<typeof auth.useCurrentUser>);

    renderWithQueryClient(<LoginPage />);

    expect(screen.getByRole('heading', { name: /sign in to your account/i })).toBeInTheDocument();
    expect(replaceMock).not.toHaveBeenCalled();
  });
});
