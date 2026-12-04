import React from 'react';
import { describe, it, expect } from 'vitest';
import { render, screen } from '@testing-library/react';
import AuthLayout from './layout';

describe('AuthLayout', () => {
  it('renders BookFlow brand logo mark and back to home link', () => {
    render(
      <AuthLayout>
        <div data-testid="auth-child">Test Auth Content</div>
      </AuthLayout>
    );

    expect(screen.getByLabelText(/bookflow home/i)).toBeInTheDocument();
    expect(screen.getByRole('link', { name: /back to home/i })).toHaveAttribute('href', '/');
    expect(screen.getByTestId('auth-child')).toBeInTheDocument();
    expect(screen.getByText(/all rights reserved/i)).toBeInTheDocument();
  });
});

