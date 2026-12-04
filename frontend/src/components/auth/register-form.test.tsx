import React from 'react';
import { describe, it, expect, vi, beforeEach } from 'vitest';
import { render, screen, fireEvent, waitFor } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { RegisterForm } from './register-form';
import { apiClient, ApiClientError } from '@/lib/api-client';

const pushMock = vi.fn();

vi.mock('next/navigation', () => ({
  useRouter: () => ({
    push: pushMock,
    replace: vi.fn(),
    prefetch: vi.fn(),
    back: vi.fn(),
  }),
}));

vi.mock('@/lib/api-client', async () => {
  const actual = await vi.importActual<typeof import('@/lib/api-client')>('@/lib/api-client');
  return {
    ...actual,
    apiClient: vi.fn(),
  };
});

function renderWithQueryClient(ui: React.ReactElement) {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  });

  return render(
    <QueryClientProvider client={queryClient}>{ui}</QueryClientProvider>
  );
}

describe('RegisterForm Component (AUTH-01 / T-10)', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('renders registration form with strictly 3 inputs and submit button', () => {
    renderWithQueryClient(<RegisterForm />);

    expect(
      screen.getByRole('heading', { level: 1, name: /create your bookflow account/i })
    ).toBeInTheDocument();
    expect(screen.getByText(/business owner portal/i)).toBeInTheDocument();

    // Field 1: Business Name
    expect(screen.getByLabelText(/business name/i)).toBeInTheDocument();
    // Field 2: Owner Email
    expect(screen.getByLabelText(/owner email/i)).toBeInTheDocument();
    // Field 3: Password
    expect(screen.getByLabelText(/^password/i, { selector: 'input' })).toBeInTheDocument();

    // CTA
    expect(screen.getByRole('button', { name: /create account/i })).toBeInTheDocument();

    // Link to Sign In
    expect(screen.getByRole('link', { name: /sign in/i })).toHaveAttribute('href', '/login');
  });

  it('asserts that invalid email format displays inline error and prevents API call', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Tutoring' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'invalid-email-address' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'SecurePass123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(await screen.findByText(/invalid email format/i)).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation errors for missing fields', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(await screen.findByText(/business name is required/i)).toBeInTheDocument();
    expect(screen.getByText(/email is required/i)).toBeInTheDocument();
    expect(screen.getByText(/password is required/i)).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation errors for fields exceeding maximum bounds', async () => {
    renderWithQueryClient(<RegisterForm />);

    const oversizedBusinessName = 'A'.repeat(101);
    const oversizedEmail = `${'a'.repeat(250)}@example.com`; // > 256 chars

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: oversizedBusinessName },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: oversizedEmail },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'ValidPass1!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/business name must not exceed 100 characters/i)
    ).toBeInTheDocument();
    expect(
      screen.getByText(/email must not exceed 256 characters/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation error for password shorter than 6 characters', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Valid Business' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'valid@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Pas1!' }, // length 5, but contains upper, lower, digit, special
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/password must be at least 6 characters/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation error for password missing uppercase letter', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Valid Business' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'valid@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'lowercase1!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/password must contain at least one uppercase letter/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation error for password missing lowercase letter', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Valid Business' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'valid@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'UPPERCASE1!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/password must contain at least one lowercase letter/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation error for password missing digit', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Valid Business' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'valid@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/password must contain at least one digit/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('displays inline validation error for password missing special character', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Valid Business' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'valid@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    expect(
      await screen.findByText(/password must contain at least one special character/i)
    ).toBeInTheDocument();
    expect(apiClient).not.toHaveBeenCalled();
  });

  it('toggles password visibility between password and text', () => {
    renderWithQueryClient(<RegisterForm />);

    const passwordInput = screen.getByLabelText(/^password/i, { selector: 'input' });
    expect(passwordInput).toHaveAttribute('type', 'password');

    const toggleBtn = screen.getByRole('button', { name: /show password/i });
    fireEvent.click(toggleBtn);

    expect(passwordInput).toHaveAttribute('type', 'text');
    expect(screen.getByRole('button', { name: /hide password/i })).toBeInTheDocument();

    fireEvent.click(screen.getByRole('button', { name: /hide password/i }));
    expect(passwordInput).toHaveAttribute('type', 'password');
  });

  it('submitting form enters loading state and disables submit button', async () => {
    let resolveApi: (value: void) => void = () => {};
    const apiPromise = new Promise<void>((resolve) => {
      resolveApi = resolve;
    });

    vi.mocked(apiClient).mockReturnValue(apiPromise as Promise<unknown>);

    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'owner@apexsalon.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123!' },
    });

    const submitBtn = screen.getByRole('button', { name: /create account/i });
    fireEvent.click(submitBtn);

    await waitFor(() => {
      expect(submitBtn).toBeDisabled();
      expect(submitBtn).toHaveAttribute('aria-busy', 'true');
      expect(screen.getByText(/creating account\.\.\./i)).toBeInTheDocument();
    });

    resolveApi();
  });

  it('duplicate email error from backend displays clear RFC 7807 error banner', async () => {
    const errorResponse = new Response(
      JSON.stringify({
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: {
          email: ['An account with this email address already exists.'],
        },
      }),
      {
        status: 400,
        headers: { 'Content-Type': 'application/problem+json' },
      }
    );

    const problemError = new ApiClientError(
      'One or more validation errors occurred.',
      errorResponse,
      {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: {
          email: ['An account with this email address already exists.'],
        },
      }
    );

    vi.mocked(apiClient).mockRejectedValue(problemError);

    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'duplicate@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    const banner = await screen.findByTestId('registration-error-banner');
    expect(banner).toBeInTheDocument();
    expect(banner).toHaveTextContent(/one or more validation errors occurred/i);
    expect(banner).toHaveTextContent(/an account with this email address already exists/i);

    // Also assert error is populated in both banner and inline field error
    const duplicateErrors = screen.getAllByText('An account with this email address already exists.');
    expect(duplicateErrors.length).toBe(2);
  });

  it('allows dismissing the RFC 7807 error banner', async () => {
    const errorResponse = new Response(
      JSON.stringify({
        title: 'Unable to create account',
        detail: 'An unexpected error occurred.',
        status: 400,
      }),
      { status: 400, headers: { 'Content-Type': 'application/problem+json' } }
    );
    const problemError = new ApiClientError('Unable to create account', errorResponse, {
      title: 'Unable to create account',
      detail: 'An unexpected error occurred.',
      status: 400,
    });

    vi.mocked(apiClient).mockRejectedValue(problemError);

    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'owner@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    const banner = await screen.findByTestId('registration-error-banner');
    expect(banner).toBeInTheDocument();

    const closeBtn = screen.getByRole('button', { name: /close message/i });
    fireEvent.click(closeBtn);

    expect(screen.queryByTestId('registration-error-banner')).not.toBeInTheDocument();
  });

  it('handles 429 rate limit exceeded error', async () => {
    const errorResponse = new Response('', { status: 429 });
    const rateLimitError = new ApiClientError('Too Many Requests', errorResponse);

    vi.mocked(apiClient).mockRejectedValue(rateLimitError);

    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'owner@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    const banner = await screen.findByTestId('registration-error-banner');
    expect(banner).toHaveTextContent(/too many requests/i);
    expect(banner).toHaveTextContent(/exceeded the registration limit/i);
  });

  it('successful registration calls router.push to /login?registered=true', async () => {
    vi.mocked(apiClient).mockResolvedValue(undefined);

    renderWithQueryClient(<RegisterForm />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'newowner@apexsalon.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'SecurePassword123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    await waitFor(() => {
      expect(apiClient).toHaveBeenCalledWith('/api/v1/auth/register', {
        method: 'POST',
        body: {
          businessName: 'Apex Salon',
          email: 'newowner@apexsalon.com',
          password: 'SecurePassword123!',
        },
      });
      expect(pushMock).toHaveBeenCalledWith('/login?registered=true');
    });
  });

  it('invokes custom onSuccess callback if provided', async () => {
    vi.mocked(apiClient).mockResolvedValue(undefined);
    const customSuccessMock = vi.fn();

    renderWithQueryClient(<RegisterForm onSuccess={customSuccessMock} />);

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'Apex Salon' },
    });
    fireEvent.change(screen.getByLabelText(/owner email/i), {
      target: { value: 'owner@example.com' },
    });
    fireEvent.change(screen.getByLabelText(/^password/i, { selector: 'input' }), {
      target: { value: 'Password123!' },
    });

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));

    await waitFor(() => {
      expect(customSuccessMock).toHaveBeenCalled();
    });
  });

  it('clears field errors as user types in the input', async () => {
    renderWithQueryClient(<RegisterForm />);

    fireEvent.click(screen.getByRole('button', { name: /create account/i }));
    expect(await screen.findByText(/business name is required/i)).toBeInTheDocument();

    fireEvent.change(screen.getByLabelText(/business name/i), {
      target: { value: 'My Business' },
    });

    expect(screen.queryByText(/business name is required/i)).not.toBeInTheDocument();
  });
});
